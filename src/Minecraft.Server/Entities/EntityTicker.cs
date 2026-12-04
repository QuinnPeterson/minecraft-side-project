using LetsCreateNetworkGame.Server;
using Lidgren.Network;
using Minecraft.Server.Worlds;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Net;

namespace Minecraft.Server.Entities;

/// <summary>
/// Advances every server entity once per tick: gravity, ground settling,
/// falling-block placement, death drops, item pickup, mob stacking pushes
/// and the player collision boxes. Also drives the spawn timer and portal
/// checks that used to live beside it in the network loop.
/// </summary>
internal sealed class EntityTicker
{
    private readonly object _playersSync;
    private readonly List<PlayerConnection> _players;
    private readonly object _entitiesSync;
    private readonly List<ServerEntity> _entities;
    private readonly Func<byte, ServerWorldState> _getWorld;
    private readonly Func<NetServer> _getNetServer;
    private readonly Action<float> _tickPortals;
    private readonly MobSpawner _mobSpawner;
    private readonly Action<Minecraft.Shared.Entities.EntityType, float, float, float, int, byte> _spawnEntity;
    private readonly Action<byte, NetOutgoingMessage> _broadcastToWorld;
    private readonly Func<BlockChange, NetOutgoingMessage> _createBlockUpdate;
    private readonly string _defaultGroupId;

    /// <summary>Seconds until the next passive-mob spawn attempt.</summary>
    private float _spawnTimer = 5f;

    public EntityTicker(
        object playersSync,
        List<PlayerConnection> players,
        object entitiesSync,
        List<ServerEntity> entities,
        Func<byte, ServerWorldState> getWorld,
        Func<NetServer> getNetServer,
        Action<float> tickPortals,
        MobSpawner mobSpawner,
        Action<Minecraft.Shared.Entities.EntityType, float, float, float, int, byte> spawnEntity,
        Action<byte, NetOutgoingMessage> broadcastToWorld,
        Func<BlockChange, NetOutgoingMessage> createBlockUpdate,
        string defaultGroupId)
    {
        _playersSync = playersSync;
        _players = players;
        _entitiesSync = entitiesSync;
        _entities = entities;
        _getWorld = getWorld;
        _getNetServer = getNetServer;
        _tickPortals = tickPortals;
        _mobSpawner = mobSpawner;
        _spawnEntity = spawnEntity;
        _broadcastToWorld = broadcastToWorld;
        _createBlockUpdate = createBlockUpdate;
        _defaultGroupId = defaultGroupId;
    }

    public void Tick()
    {
        const float dt = 1f / 20f;
        const float gravity = 28f;

        _spawnTimer -= dt;
        if (_spawnTimer <= 0)
        {
            _spawnTimer = 5f;
            _mobSpawner.TrySpawnMobs();
        }

        _tickPortals(dt);

        List<ServerEntity> snapshot;
        lock (_entitiesSync) { snapshot = _entities.ToList(); }

        var toRemove = new List<int>();

        foreach (var e in snapshot)
        {
            if (e.HurtTimer > 0) e.HurtTimer -= dt;

            // The previous look-before-move / wander / swim AI made mobs jitter,
            // so entities now just fall and settle (items keep their drop drift).
            if (e.Type == Minecraft.Shared.Entities.EntityType.Item)
            {
                e.Vx *= 0.9f;
                e.Vz *= 0.9f;
            }

            var entityGravity = e.Type == Minecraft.Shared.Entities.EntityType.FallingBlock ? 4f : gravity;
            var terminalVy = e.Type == Minecraft.Shared.Entities.EntityType.FallingBlock ? -4f : -20f;
            e.Vy -= entityGravity * dt;
            if (e.Vy < terminalVy) e.Vy = terminalVy;

            e.X += e.Vx * dt;
            e.Y += e.Vy * dt;
            e.Z += e.Vz * dt;

            ResolvePlayerCollisions(e);

            var entityWorld = _getWorld(e.World);
            int gbx = (int)MathF.Floor(e.X);
            int gby = (int)MathF.Floor(e.Y - 0.5f);
            int gbz = (int)MathF.Floor(e.Z);

            if (gby >= 0 && gby < entityWorld.World.SizeY && gbx >= 0 && gbx < entityWorld.World.SizeX && gbz >= 0 && gbz < entityWorld.World.SizeZ)
            {
                BlockId ground;
                lock (entityWorld.Sync) { ground = entityWorld.World.GetBlock(gbx, gby, gbz); }

                if (ground != BlockId.Air && !BlockRegistry.IsWater(ground) && !BlockRegistry.IsLava(ground))
                {
                    e.Y = gby + 1.5f;
                    e.Vy = 0;

                    if (e.Type == Minecraft.Shared.Entities.EntityType.FallingBlock)
                    {
                        var placeY = gby + 1;
                        var placed = false;

                        lock (entityWorld.Sync)
                        {
                            if (entityWorld.World.InBounds(gbx, placeY, gbz))
                            {
                                var target = entityWorld.World.GetBlock(gbx, placeY, gbz);
                                if (target == BlockId.Air || BlockRegistry.IsReplaceable(target))
                                {
                                    placed = entityWorld.World.SetBlock(gbx, placeY, gbz, (BlockId)e.Data);
                                }
                            }
                        }

                        if (placed)
                        {
                            _broadcastToWorld(e.World, _createBlockUpdate(new BlockChange(gbx, placeY, gbz, (BlockId)e.Data, e.World)));
                        }
                        else
                        {
                            _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, e.Data, e.World);
                        }

                        toRemove.Add(e.Id);
                        _broadcastToWorld(e.World, WorldProtocol.CreateEntityRemove(_getNetServer(), _defaultGroupId, e.Id));
                        continue;
                    }
                }
            }

            if (e.Type == Minecraft.Shared.Entities.EntityType.FallingBlock && e.Y < -20)
            {
                toRemove.Add(e.Id);
                _broadcastToWorld(e.World, WorldProtocol.CreateEntityRemove(_getNetServer(), _defaultGroupId, e.Id));
                continue;
            }

            if (e.Health <= 0)
            {
                if (e.Type == Minecraft.Shared.Entities.EntityType.Pig)
                {
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -10, e.World);
                }
                else if (e.Type == Minecraft.Shared.Entities.EntityType.Sheep)
                {
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -11, e.World);
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -11, e.World);
                }
                else if (e.Type == Minecraft.Shared.Entities.EntityType.Cow)
                {
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -12, e.World);
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -13, e.World);
                }
                else if (e.Type == Minecraft.Shared.Entities.EntityType.Ghast)
                {
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -14, e.World);
                }
                else if (e.Type == Minecraft.Shared.Entities.EntityType.Pigman)
                {
                    _spawnEntity(Minecraft.Shared.Entities.EntityType.Item, e.X, e.Y, e.Z, -15, e.World);
                }

                toRemove.Add(e.Id);
                _broadcastToWorld(e.World, WorldProtocol.CreateEntityRemove(_getNetServer(), _defaultGroupId, e.Id));
                continue;
            }

            _broadcastToWorld(
                e.World,
                WorldProtocol.CreateEntityUpdate(_getNetServer(), _defaultGroupId, e.Id, e.X, e.Y, e.Z, e.Yaw));

            if (e.Type == Minecraft.Shared.Entities.EntityType.Item)
            {
                bool picked = false;
                lock (_playersSync)
                {
                    foreach (var p in _players)
                    {
                        if (p.World != e.World)
                        {
                            continue;
                        }

                        var pos = p.Player.Position;
                        var dx = pos.XPosition - e.X;
                        var dy = pos.YPosition - e.Y;
                        var dz = pos.ZPosition - e.Z;
                        if (dx * dx + dy * dy + dz * dz < 4f)
                        {
                            picked = true;
                            break;
                        }
                    }
                }

                if (picked)
                {
                    lock (_entitiesSync) { _entities.RemoveAll(x => x.Id == e.Id); }
                    _broadcastToWorld(e.World, WorldProtocol.CreateEntityRemove(_getNetServer(), _defaultGroupId, e.Id));
                }
            }
        }

        // Keep mobs from stacking on top of one another.
        lock (_entitiesSync)
        {
            for (var i = 0; i < snapshot.Count; i++)
            {
                for (var j = i + 1; j < snapshot.Count; j++)
                {
                    var a = snapshot[i];
                    var b = snapshot[j];

                    if (a.Type == Minecraft.Shared.Entities.EntityType.Item ||
                        b.Type == Minecraft.Shared.Entities.EntityType.Item ||
                        a.Type == Minecraft.Shared.Entities.EntityType.FallingBlock ||
                        b.Type == Minecraft.Shared.Entities.EntityType.FallingBlock ||
                        a.World != b.World)
                    {
                        continue;
                    }

                    var dx = a.X - b.X;
                    var dz = a.Z - b.Z;
                    var distanceSquared = dx * dx + dz * dz;

                    if (distanceSquared >= 0.64f || distanceSquared < 0.000001f)
                    {
                        continue;
                    }

                    var distance = MathF.Sqrt(distanceSquared);
                    var push = (0.8f - distance) * 0.5f;
                    var nx = dx / distance;
                    var nz = dz / distance;

                    a.X += nx * push;
                    a.Z += nz * push;
                    b.X -= nx * push;
                    b.Z -= nz * push;
                }
            }
        }

        if (toRemove.Count > 0)
        {
            lock (_entitiesSync)
            {
                _entities.RemoveAll(x => toRemove.Contains(x.Id));
            }
        }
    }

    /// <summary>
    /// Pushes entities out of player collision boxes. Player movement is
    /// client-authoritative; Game1 resolves entities on the client as well.
    /// </summary>
    private void ResolvePlayerCollisions(ServerEntity entity)
    {
        if (entity.Type == Minecraft.Shared.Entities.EntityType.Item ||
            entity.Type == Minecraft.Shared.Entities.EntityType.FallingBlock)
        {
            return;
        }

        const float entityHalf = 0.4f;
        const float playerHalf = 0.3f;
        const float entityHeight = 1f;
        const float playerHeight = 1.8f;

        lock (_playersSync)
        {
            foreach (var player in _players)
            {
                if (player.World != entity.World)
                {
                    continue;
                }

                var pos = player.Player.Position;

                if (entity.Y + entityHeight <= pos.YPosition ||
                    entity.Y >= pos.YPosition + playerHeight)
                {
                    continue;
                }

                var dx = entity.X - pos.XPosition;
                var dz = entity.Z - pos.ZPosition;
                var overlapX = entityHalf + playerHalf - MathF.Abs(dx);
                var overlapZ = entityHalf + playerHalf - MathF.Abs(dz);

                if (overlapX <= 0f || overlapZ <= 0f)
                {
                    continue;
                }

                if (overlapX < overlapZ)
                {
                    entity.X += (dx >= 0f ? 1f : -1f) * overlapX;
                    entity.Vx = 0f;
                }
                else
                {
                    entity.Z += (dz >= 0f ? 1f : -1f) * overlapZ;
                    entity.Vz = 0f;
                }
            }
        }
    }
}
