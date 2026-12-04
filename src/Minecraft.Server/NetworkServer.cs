//------------------------------------------------------
// Adapted from LetsCreateNetworkGame.Server.Server
// Copyright - (c) - 2014 - Mille Boström
//------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using LetsCreateNetworkGame.OpenGL.Library;
using Lidgren.Network;
using LetsCreateNetworkGame.Server.Packets;
using Minecraft.Server.Entities;
using Minecraft.Server.Worlds;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Entities;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;

namespace LetsCreateNetworkGame.Server;

/// <summary>
/// Upstream-style Lidgren server with packet handlers, but no WinForms, rooms,
/// enemies, AI, or Direction. The console owns the process lifetime.
/// </summary>
internal sealed class NetworkServer
{
    private const int SocketBufferSize = 4 * 1024 * 1024;

    private readonly Dictionary<byte, ServerWorldState> _worlds = new();

    private ServerWorldState GetWorld(byte id) => _worlds[id];
    private readonly object _playersSync = new();
    private readonly List<PlayerConnection> _players = new();
    private readonly object _entitiesSync = new();
    private readonly List<ServerEntity> _entities = new();
    private int _nextEntityId = 1;
    private readonly EntityTicker _entityTicker;
    private float _timeOfDay = 12f;
    private readonly ConcurrentDictionary<NetConnection, ConcurrentQueue<NetOutgoingMessage>> _pending = new();
    private readonly ConcurrentDictionary<NetConnection, Queue<ChunkRequest>> _chunkStreams = new();
    private readonly Action<string> _log;

    private NetServer _netServer = null!;

    private const string DefaultGroupId = "world";

    public NetworkServer(
        TerrainGenerationResult overworld,
        TerrainGenerationResult nether,
        Action<string> log)
    {
        _log = log;
        AddWorld((byte)Dimension.Overworld, overworld);
        AddWorld((byte)Dimension.Nether, nether);

        // The tick services share the server's player and entity state; the
        // ticker drives them in the original order (spawn, portals, physics).
        var portalService = new PortalService(
            _playersSync,
            _players,
            GetWorld,
            QueueWorld,
            () => Broadcast(CreatePlayerListMessage(DefaultGroupId)),
            BroadcastBlockChange,
            _log);

        var mobSpawner = new MobSpawner(
            _playersSync,
            _players,
            _entitiesSync,
            _entities,
            GetWorld,
            SpawnEntity);

        _entityTicker = new EntityTicker(
            _playersSync,
            _players,
            _entitiesSync,
            _entities,
            GetWorld,
            () => _netServer,
            portalService.Tick,
            mobSpawner,
            SpawnEntity,
            (world, message) => BroadcastToWorld(world, message),
            change => CreateBlockUpdateMessage(DefaultGroupId, change),
            DefaultGroupId);

        // Mob spawning is deferred to Run() after the NetServer is created.
    }

    private void AddWorld(byte id, TerrainGenerationResult generated)
    {
        var state = new ServerWorldState
        {
            Id = id,
            World = generated.World,
            Seed = generated.Seed,
            SpawnX = generated.SpawnX,
            SpawnY = generated.SpawnY,
            SpawnZ = generated.SpawnZ,
        };

        var worldId = id;
        state.Simulation = new BlockUpdateService(
            state.World,
            state.Sync,
            change => BroadcastBlockChange(worldId, change),
            _log,
            (type, x, y, z, data, _) => SpawnEntity(type, x, y, z, data, worldId),
            ultraWarm: worldId == (byte)Dimension.Nether);

        _worlds[id] = state;
    }

    public NetServer NetServer => _netServer;

    /// <summary>Current in-game hour (0..24), authoritative on the server.</summary>
    public float TimeOfDay => _timeOfDay;

    /// <summary>Sets the time of day and tells every client to update its sky.</summary>
    public void SetTimeOfDay(float hours)
    {
        _timeOfDay = Math.Clamp(hours, 0f, 24f);
        _log($"Time set to {_timeOfDay:0.0}:00 ({(_timeOfDay >= 6f && _timeOfDay < 18f ? "day" : "night")}).");

        // The console loop starts before the network thread in some launches;
        // late joiners still receive the current time on connect.
        if (_netServer is null)
        {
            return;
        }

        Broadcast(WorldProtocol.CreateTimeUpdate(_netServer, DefaultGroupId, _timeOfDay));
    }

    public IReadOnlyList<PlayerConnection> GetPlayers()
    {
        lock (_playersSync)
        {
            return _players.ToList();
        }
    }

    public void Run(CancellationToken cancellationToken)
    {
        var config = new NetPeerConfiguration("networkGame")
        {
            Port = 14241,
            MaximumConnections = 16,
            ReceiveBufferSize = SocketBufferSize,
            SendBufferSize = SocketBufferSize,
        };
        config.EnableMessageType(NetIncomingMessageType.ConnectionApproval);

        _netServer = new NetServer(config);
        _netServer.Start();
        _log("Listening on UDP 14241 (Lidgren app 'networkGame').");

        // Spawn initial passive mobs now that the NetServer exists.
        var overworld = GetWorld((byte)Dimension.Overworld);
        var rng = new Random(overworld.Seed);
        for (var i = 0; i < 8; i++)
        {
            var mx = overworld.SpawnX + rng.Next(-20, 21);
            var mz = overworld.SpawnZ + rng.Next(-20, 21);
            var my = overworld.SpawnY + 1f;
            var type = rng.Next(2) == 0
                ? Minecraft.Shared.Entities.EntityType.Pig
                : Minecraft.Shared.Entities.EntityType.Sheep;
            SpawnEntity(type, mx + 0.5f, my, mz + 0.5f, 0);
        }

        var stopwatch = Stopwatch.StartNew();
        var nextTick = TickRate.Interval;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                ProcessIncoming();
                StreamChunks();
                _entityTicker.Tick();

                // Keep the authoritative clock moving so `time` and late
                // joiners reflect the current hour (ten real minutes per day).
                _timeOfDay += (float)TickRate.Interval.TotalSeconds / 600f;
                if (_timeOfDay >= 24f)
                {
                    _timeOfDay -= 24f;
                }

                nextTick += TickRate.Interval;
                var remaining = nextTick - stopwatch.Elapsed;

                if (remaining > TimeSpan.Zero)
                {
                    Thread.Sleep(remaining);
                }
                else
                {
                    nextTick = stopwatch.Elapsed + TickRate.Interval;
                }
            }
        }
        catch (NetException exception)
        {
            _log($"Network error: {exception.Message}");
        }
        finally
        {
            foreach (var state in _worlds.Values)
            {
                state.Simulation.Dispose();
            }

            if (_netServer.Status == NetPeerStatus.Running)
            {
                _netServer.Shutdown(new NetReason("Server stopped"), "Server stopped");
            }
        }
    }

    private void ProcessIncoming()
    {
        while (_netServer.ReadMessage(out var message))
        {
            try
            {
                switch (message.MessageType)
                {
                    case NetIncomingMessageType.ConnectionApproval:
                        HandleApproval(message);
                        break;

                    case NetIncomingMessageType.Data:
                        HandleData(message);
                        break;

                    case NetIncomingMessageType.StatusChanged:
                        HandleStatusChanged(message);
                        break;

                    case NetIncomingMessageType.WarningMessage:
                    case NetIncomingMessageType.ErrorMessage:
                        _log($"[network] {message.ReadString()}");
                        break;
                }
            }
            catch (NetException exception)
            {
                _log($"[network] Bad packet: {exception.Message}");
            }
            finally
            {
                _netServer.Recycle(message);
            }
        }
    }

    private void HandleApproval(NetIncomingMessage message)
    {
        var groupId = message.ReadString();

        if ((PacketType)message.ReadByte() != PacketType.Login)
        {
            message.SenderConnection.Deny("Expected a login packet.");
            return;
        }

        var username = message.ReadString();

        if (!IsValidUsername(username))
        {
            message.SenderConnection.Deny("Username must be 1-16 letters, numbers, '_' or '-'.");
            return;
        }

        lock (_playersSync)
        {
            if (_players.Any(p => string.Equals(p.Player.Username, username, StringComparison.OrdinalIgnoreCase)))
            {
                message.SenderConnection.Deny($"Username '{username}' is already in use.");
                return;
            }

            var overworld = GetWorld((byte)Dimension.Overworld);
            var random = new Random();
            var player = new Player(
                username,
                new Position(
                    overworld.SpawnX + 0.5f + random.Next(-6, 7),
                    overworld.SpawnY,
                    overworld.SpawnZ + 0.5f + random.Next(-6, 7)));

            _players.Add(new PlayerConnection(player, message.SenderConnection, groupId));

            message.SenderConnection.Approve();
            _log($"Player '{username}' logged in from {message.SenderConnection.RemoteEndPoint}.");

            QueueMessage(message.SenderConnection, CreatePlayerListMessage(groupId));
            QueueWorld(message.SenderConnection, groupId, (byte)Dimension.Overworld, player);
            Broadcast(CreatePlayerListMessage(groupId));
        }
    }

    /// <summary>
    /// Sends the world description, its entities and a spawn-first chunk stream
    /// to one connection. Called at login and whenever a player uses a portal.
    /// </summary>
    private void QueueWorld(NetConnection connection, string groupId, byte dimension, Player player, Position? joinPosition = null)
    {
        var state = GetWorld(dimension);
        var spawn = joinPosition ?? new Position(
            state.SpawnX + 0.5f,
            state.SpawnY,
            state.SpawnZ + 0.5f,
            player.Position.Yaw,
            player.Position.Pitch);

        player.World = dimension;
        player.Position = new Position(spawn.XPosition, spawn.YPosition, spawn.ZPosition, spawn.Yaw, spawn.Pitch);

        void SendOrQueue(NetOutgoingMessage message)
        {
            if (connection.Status == NetConnectionStatus.Connected)
            {
                _netServer.SendMessage(message, connection, NetDeliveryMethod.ReliableOrdered, 0);
            }
            else
            {
                QueueMessage(connection, message);
            }
        }

        SendOrQueue(CreateWorldInfoMessage(
            groupId,
            dimension,
            (int)MathF.Floor(spawn.XPosition),
            (int)MathF.Floor(spawn.YPosition),
            (int)MathF.Floor(spawn.ZPosition)));

        lock (_entitiesSync)
        {
            foreach (var e in _entities)
            {
                if (e.World != dimension)
                {
                    continue;
                }

                SendOrQueue(WorldProtocol.CreateEntitySpawn(_netServer, groupId, e.Id, e.Type, e.X, e.Y, e.Z, e.Data));
            }
        }

        var spawnChunkX = state.SpawnX / WorldProtocol.ChunkSize;
        var spawnChunkZ = state.SpawnZ / WorldProtocol.ChunkSize;
        var requests = new List<ChunkRequest>();

        for (var chunkX = 0; chunkX < state.World.SizeX / WorldProtocol.ChunkSize; chunkX++)
        {
            for (var chunkZ = 0; chunkZ < state.World.SizeZ / WorldProtocol.ChunkSize; chunkZ++)
            {
                requests.Add(new ChunkRequest(groupId, chunkX, chunkZ, dimension));
            }
        }

        // Send the chunks around the spawn first so players stand on ground
        // before the rest of the world finishes streaming in.
        requests.Sort((a, b) =>
        {
            var da = (a.ChunkX - spawnChunkX) * (a.ChunkX - spawnChunkX) +
                     (a.ChunkZ - spawnChunkZ) * (a.ChunkZ - spawnChunkZ);
            var db = (b.ChunkX - spawnChunkX) * (b.ChunkX - spawnChunkX) +
                     (b.ChunkZ - spawnChunkZ) * (b.ChunkZ - spawnChunkZ);
            return da.CompareTo(db);
        });

        _chunkStreams[connection] = new Queue<ChunkRequest>(requests);
    }

    private void StreamChunks()
    {
        const int chunksPerTick = 6;
        List<NetConnection>? finished = null;

        foreach (var pair in _chunkStreams)
        {
            if (pair.Key.Status != NetConnectionStatus.Connected)
            {
                continue;
            }

            var queue = pair.Value;

            for (var i = 0; i < chunksPerTick && queue.Count > 0; i++)
            {
                var request = queue.Dequeue();
                var message = CreateChunkSnapshotMessage(
                    request.GroupId, request.ChunkX, request.ChunkZ, request.World);

                _netServer.SendMessage(
                    message,
                    pair.Key,
                    NetDeliveryMethod.ReliableOrdered,
                    0);
            }

            if (queue.Count == 0)
            {
                finished ??= new List<NetConnection>();
                finished.Add(pair.Key);
            }
        }

        if (finished is null)
        {
            return;
        }

        foreach (var connection in finished)
        {
            _chunkStreams.TryRemove(connection, out _);
        }
    }

    private void HandleData(NetIncomingMessage message)
    {
        var packetType = (PacketType)message.ReadByte();
        var groupId = message.ReadString();

        if (packetType == PacketType.EntityPickup)
        {
            var entityId = message.ReadInt32();
            HandleEntityPickup(entityId);
            return;
        }

        if (packetType == PacketType.EntityHit)
        {
            var entityId = message.ReadInt32();
            HandleEntityHit(entityId);
            return;
        }

        PacketFactory.GetPacket(packetType).Run(this, message, groupId);
    }

    private void HandleEntityPickup(int entityId)
    {
        byte world = 0;
        var removed = false;

        lock (_entitiesSync)
        {
            var entity = _entities.FirstOrDefault(e => e.Id == entityId);
            if (entity is not null)
            {
                world = entity.World;
                removed = _entities.Remove(entity);
            }
        }

        if (removed)
        {
            BroadcastToWorld(world, WorldProtocol.CreateEntityRemove(_netServer, DefaultGroupId, entityId));
        }
    }

    private void HandleEntityHit(int entityId)
    {
        ServerEntity? entity;
        byte world = 0;

        lock (_entitiesSync)
        {
            entity = _entities.FirstOrDefault(e => e.Id == entityId);
            if (entity == null) return;
            entity.Health -= 4;
            entity.HurtTimer = 0.5f;
            world = entity.World;
        }

        BroadcastToWorld(world, WorldProtocol.CreateEntityHit(_netServer, DefaultGroupId, entityId));
    }

    private void HandleStatusChanged(NetIncomingMessage message)
    {
        var status = (NetConnectionStatus)message.ReadByte();
        var reason = message.ReadString();
        var connection = message.SenderConnection;

        if (status == NetConnectionStatus.Connected)
        {
            if (_pending.TryRemove(connection, out var queued))
            {
                while (queued.TryDequeue(out var packet))
                {
                    _netServer.SendMessage(packet, connection, NetDeliveryMethod.ReliableOrdered, 0);
                }
            }

            // Give late joiners the current time so their sky matches everyone else's.
            var timeMessage = WorldProtocol.CreateTimeUpdate(_netServer, DefaultGroupId, _timeOfDay);
            _netServer.SendMessage(timeMessage, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }

        if (status != NetConnectionStatus.Disconnected)
        {
            return;
        }

        _pending.TryRemove(connection, out _);
        _chunkStreams.TryRemove(connection, out _);

        string username;
        string groupId;
        lock (_playersSync)
        {
            var player = _players.FirstOrDefault(p => p.Connection == connection);
            username = player?.Player.Username ?? string.Empty;
            groupId = player?.GroupId ?? string.Empty;

            if (player is not null)
            {
                _players.Remove(player);
            }
        }

        if (!string.IsNullOrEmpty(username))
        {
            _log($"Player '{username}' disconnected ({reason}).");
            Broadcast(CreatePlayerListMessage(groupId));
        }
    }

    public void QueueMessage(NetConnection connection, NetOutgoingMessage message)
    {
        var queue = _pending.GetOrAdd(connection, _ => new ConcurrentQueue<NetOutgoingMessage>());
        queue.Enqueue(message);
    }

    public void Broadcast(
        NetOutgoingMessage message,
        NetDeliveryMethod deliveryMethod = NetDeliveryMethod.ReliableOrdered)
    {
        var connections = GetPlayers().Select(p => p.Connection).ToList();

        if (connections.Count > 0)
        {
            _netServer.SendMessage(message, connections, deliveryMethod, 0);
        }
    }

    /// <summary>Sends a world-specific packet only to players in that world.</summary>
    public void BroadcastToWorld(
        byte world,
        NetOutgoingMessage message,
        NetDeliveryMethod deliveryMethod = NetDeliveryMethod.ReliableOrdered)
    {
        var connections = GetPlayers()
            .Where(p => p.World == world)
            .Select(p => p.Connection)
            .ToList();

        if (connections.Count > 0)
        {
            _netServer.SendMessage(message, connections, deliveryMethod, 0);
        }
    }

    public PlayerConnection? FindPlayer(string username)
    {
        lock (_playersSync)
        {
            return _players.FirstOrDefault(p =>
                string.Equals(p.Player.Username, username, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void UpdatePlayerPosition(PlayerConnection player, Position position)
    {
        player.Player.Position = position;
    }

    public NetOutgoingMessage CreatePlayerListMessage(string groupId)
    {
        var players = GetPlayers().Select(p => p.Player).ToList();
        var message = _netServer.CreateMessage();

        message.Write((byte)PacketType.AllPlayers);
        message.Write(groupId);
        PlayerProtocol.WritePlayerList(message, false, players);
        return message;
    }

    public NetOutgoingMessage CreatePlayerPositionMessage(string groupId, Player player)
    {
        var message = _netServer.CreateMessage();

        message.Write((byte)PacketType.PlayerPosition);
        message.Write(groupId);
        PlayerProtocol.WritePlayer(message, player);
        return message;
    }

    public NetOutgoingMessage CreateWorldInfoMessage(string groupId, byte dimension = 0, int? spawnX = null, int? spawnY = null, int? spawnZ = null)
    {
        var state = GetWorld(dimension);

        return WorldProtocol.CreateWorldInfo(
            _netServer,
            groupId,
            new WorldInfo(
                state.World.SizeX,
                state.World.SizeY,
                state.World.SizeZ,
                state.Seed,
                spawnX ?? state.SpawnX,
                spawnY ?? state.SpawnY,
                spawnZ ?? state.SpawnZ,
                dimension));
    }

    public NetOutgoingMessage CreateChunkSnapshotMessage(
        string groupId,
        int chunkX,
        int chunkZ,
        byte dimension = 0)
    {
        var state = GetWorld(dimension);

        lock (state.Sync)
        {
            return WorldProtocol.CreateChunkSnapshot(
                _netServer,
                groupId,
                state.World,
                chunkX,
                chunkZ,
                dimension);
        }
    }

    public NetOutgoingMessage CreateBlockUpdateMessage(string groupId, BlockChange change)
    {
        return WorldProtocol.CreateBlockUpdate(
            _netServer,
            groupId,
            change.X,
            change.Y,
            change.Z,
            change.Block,
            change.World);
    }

    public bool SetBlock(string groupId, BlockChange change, NetConnection? connection = null)
    {
        byte dimension = 0;

        if (connection is not null)
        {
            lock (_playersSync)
            {
                var player = _players.FirstOrDefault(p => p.Connection == connection);
                if (player is not null)
                {
                    dimension = player.World;
                }
            }
        }

        change = change with { World = dimension };
        var state = GetWorld(dimension);

        if (!state.World.InBounds(change.X, change.Y, change.Z))
        {
            return false;
        }

        if (!BlockRegistry.TryGet(change.Block, out _))
        {
            return false;
        }

        // Spawn a dropped item when a block is broken (set to air).
        if (change.Block == BlockId.Air)
        {
            BlockId oldBlock;

            lock (state.Sync)
            {
                oldBlock = state.World.GetBlock(change.X, change.Y, change.Z);
            }

            if (oldBlock != BlockId.Air && !BlockRegistry.IsWater(oldBlock) && !BlockRegistry.IsLava(oldBlock))
            {
                SpawnEntity(
                    Minecraft.Shared.Entities.EntityType.Item,
                    change.X + 0.5f,
                    change.Y + 0.5f,
                    change.Z + 0.5f,
                    (int)oldBlock,
                    dimension);
            }
        }

        return state.Simulation.Enqueue(change);
    }

    private void SpawnEntity(
        Minecraft.Shared.Entities.EntityType type,
        float x,
        float y,
        float z,
        int data,
        byte world = 0)
    {
        int id;
        lock (_entitiesSync)
        {
            id = _nextEntityId++;
            _entities.Add(new ServerEntity(id, type, x, y, z, data) { World = world });
        }

        BroadcastToWorld(
            world,
            WorldProtocol.CreateEntitySpawn(_netServer, DefaultGroupId, id, type, x, y, z, data));
    }

    private void BroadcastBlockChange(byte world, BlockChange change)
    {
        if (_netServer is null || _netServer.Status != NetPeerStatus.Running)
        {
            return;
        }

        BroadcastToWorld(world, CreateBlockUpdateMessage(DefaultGroupId, change with { World = world }));
    }

    public BlockId GetBlock(int x, int y, int z, byte world = 0)
    {
        var state = GetWorld(world);
        lock (state.Sync)
        {
            return state.World.GetBlock(x, y, z);
        }
    }

    public IReadOnlyDictionary<BlockId, int> CountBlocks(byte world = 0)
    {
        var state = GetWorld(world);
        lock (state.Sync)
        {
            return state.World.CountBlocks();
        }
    }

    public void Kick(string username)
    {
        var player = FindPlayer(username);

        if (player is null)
        {
            return;
        }

        var message = _netServer.CreateMessage();
        message.Write((byte)PacketType.Kick);
        message.Write(player.GroupId);
        message.Write(player.Player.Username);
        Broadcast(message);
        player.Connection.Disconnect("You were kicked from the server.");
    }

    private readonly record struct ChunkRequest(string GroupId, int ChunkX, int ChunkZ, byte World = 0);

    private static bool IsValidUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 16)
        {
            return false;
        }

        return username.All(c => char.IsLetterOrDigit(c) || c is '_' or '-');
    }
}
