using LetsCreateNetworkGame.Server;
using Minecraft.Server.Worlds;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Worlds;

namespace Minecraft.Server.Entities;

/// <summary>
/// Periodic passive-mob spawning: every few seconds the tick thread asks
/// this class to top up each dimension's mob cap near its players.
/// </summary>
internal sealed class MobSpawner
{
    private readonly object _playersSync;
    private readonly List<PlayerConnection> _players;
    private readonly object _entitiesSync;
    private readonly List<ServerEntity> _entities;
    private readonly Func<byte, ServerWorldState> _getWorld;
    private readonly Action<Minecraft.Shared.Entities.EntityType, float, float, float, int, byte> _spawnEntity;

    public MobSpawner(
        object playersSync,
        List<PlayerConnection> players,
        object entitiesSync,
        List<ServerEntity> entities,
        Func<byte, ServerWorldState> getWorld,
        Action<Minecraft.Shared.Entities.EntityType, float, float, float, int, byte> spawnEntity)
    {
        _playersSync = playersSync;
        _players = players;
        _entitiesSync = entitiesSync;
        _entities = entities;
        _getWorld = getWorld;
        _spawnEntity = spawnEntity;
    }

    /// <summary>Attempts one spawn cycle in both dimensions.</summary>
    public void TrySpawnMobs()
    {
        TrySpawnOverworldMobs();
        TrySpawnNetherMobs();
    }

    private void TrySpawnOverworldMobs()
    {
        const byte worldId = (byte)Dimension.Overworld;
        var state = _getWorld(worldId);
        int mobCount;
        lock (_entitiesSync)
        {
            mobCount = _entities.Count(e => e.World == worldId &&
                (e.Type == Minecraft.Shared.Entities.EntityType.Pig ||
                 e.Type == Minecraft.Shared.Entities.EntityType.Sheep ||
                 e.Type == Minecraft.Shared.Entities.EntityType.Cow));
        }

        if (mobCount >= 20) return;

        List<PlayerConnection> players;
        lock (_playersSync) { players = _players.Where(p => p.World == worldId).ToList(); }
        if (players.Count == 0) return;

        var rng = new Random();

        foreach (var p in players)
        {
            var pos = p.Player.Position;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var x = (int)(pos.XPosition + rng.Next(-24, 25));
                var z = (int)(pos.ZPosition + rng.Next(-24, 25));

                if (x < 1 || z < 1 || x >= state.World.SizeX - 1 || z >= state.World.SizeZ - 1) continue;

                var y = (int)pos.YPosition;
                if (y < 1 || y >= state.World.SizeY - 1) y = state.SpawnY;

                for (var yy = y; yy > 1; yy--)
                {
                    BlockId below;
                    lock (state.Sync) { below = state.World.GetBlock(x, yy - 1, z); }
                    if (below == BlockId.Grass || below == BlockId.Dirt || below == BlockId.Sand)
                    {
                        y = yy;
                        break;
                    }

                    if (below == BlockId.Air) continue;
                    break;
                }

                BlockId ground, space;
                lock (state.Sync)
                {
                    ground = state.World.GetBlock(x, y - 1, z);
                    space = state.World.GetBlock(x, y, z);
                }

                if (ground != BlockId.Grass && ground != BlockId.Dirt) continue;
                if (space != BlockId.Air) continue;

                var roll = rng.Next(3);
                var type = roll == 0
                    ? Minecraft.Shared.Entities.EntityType.Pig
                    : roll == 1
                        ? Minecraft.Shared.Entities.EntityType.Sheep
                        : Minecraft.Shared.Entities.EntityType.Cow;

                _spawnEntity(type, x + 0.5f, y + 0.5f, z + 0.5f, 0, worldId);
                mobCount++;
                if (mobCount >= 20) return;
                break;
            }
        }
    }

    private void TrySpawnNetherMobs()
    {
        const byte worldId = (byte)Dimension.Nether;
        var state = _getWorld(worldId);
        int mobCount;
        lock (_entitiesSync)
        {
            mobCount = _entities.Count(e => e.World == worldId &&
                (e.Type == Minecraft.Shared.Entities.EntityType.Ghast ||
                 e.Type == Minecraft.Shared.Entities.EntityType.Pigman));
        }

        if (mobCount >= 10) return;

        List<PlayerConnection> players;
        lock (_playersSync) { players = _players.Where(p => p.World == worldId).ToList(); }
        if (players.Count == 0) return;

        var rng = new Random();

        foreach (var p in players)
        {
            var pos = p.Player.Position;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var x = (int)(pos.XPosition + rng.Next(-24, 25));
                var z = (int)(pos.ZPosition + rng.Next(-24, 25));
                var y = Math.Clamp((int)(pos.YPosition + rng.Next(-8, 9)), 5, state.World.SizeY - 6);

                if (x < 1 || z < 1 || x >= state.World.SizeX - 1 || z >= state.World.SizeZ - 1) continue;

                var type = rng.Next(3) == 0
                    ? Minecraft.Shared.Entities.EntityType.Ghast
                    : Minecraft.Shared.Entities.EntityType.Pigman;

                bool canSpawn;
                lock (state.Sync)
                {
                    if (type == Minecraft.Shared.Entities.EntityType.Ghast)
                    {
                        canSpawn = state.World.GetBlock(x, y, z) == BlockId.Air &&
                                   state.World.GetBlock(x, y + 1, z) == BlockId.Air &&
                                   state.World.GetBlock(x, y + 2, z) == BlockId.Air &&
                                   state.World.GetBlock(x, y + 3, z) == BlockId.Air;
                    }
                    else
                    {
                        var ground = state.World.GetBlock(x, y - 1, z);
                        canSpawn = (ground == BlockId.Netherrack || ground == BlockId.SoulSand) &&
                                   state.World.GetBlock(x, y, z) == BlockId.Air &&
                                   state.World.GetBlock(x, y + 1, z) == BlockId.Air;
                    }
                }

                if (!canSpawn) continue;

                _spawnEntity(type, x + 0.5f, y + 0.5f, z + 0.5f, 0, worldId);
                mobCount++;
                if (mobCount >= 10) return;
                break;
            }
        }
    }
}
