using LetsCreateNetworkGame.OpenGL.Library;
using LetsCreateNetworkGame.Server;
using Lidgren.Network;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;

namespace Minecraft.Server.Worlds;

/// <summary>
/// Teleports players between dimensions through nether portals and creates
/// a destination portal when none exists near the scaled arrival point.
/// Runs on the server tick thread; the world lock is taken by the helpers
/// that read or write blocks.
/// </summary>
internal sealed class PortalService
{
    private readonly object _playersSync;
    private readonly List<PlayerConnection> _players;
    private readonly Func<byte, ServerWorldState> _getWorld;
    private readonly Action<NetConnection, string, byte, Player, Position?> _queueWorld;
    private readonly Action _broadcastPlayerList;
    private readonly Action<byte, BlockChange> _broadcastBlockChange;
    private readonly Action<string> _log;

    public PortalService(
        object playersSync,
        List<PlayerConnection> players,
        Func<byte, ServerWorldState> getWorld,
        Action<NetConnection, string, byte, Player, Position?> queueWorld,
        Action broadcastPlayerList,
        Action<byte, BlockChange> broadcastBlockChange,
        Action<string> log)
    {
        _playersSync = playersSync;
        _players = players;
        _getWorld = getWorld;
        _queueWorld = queueWorld;
        _broadcastPlayerList = broadcastPlayerList;
        _broadcastBlockChange = broadcastBlockChange;
        _log = log;
    }

    /// <summary>Runs portal entry checks for every player once per tick.</summary>
    public void Tick(float dt)
    {
        List<PlayerConnection> players;
        lock (_playersSync) { players = _players.ToList(); }

        foreach (var player in players)
        {
            player.PortalCooldown = Math.Max(0, player.PortalCooldown - dt);
            if (player.PortalCooldown > 0)
            {
                continue;
            }

            var state = _getWorld(player.World);
            var pos = player.Player.Position;
            var bx = (int)MathF.Floor(pos.XPosition);
            var by = (int)MathF.Floor(pos.YPosition);
            var bz = (int)MathF.Floor(pos.ZPosition);

            bool inPortal;
            lock (state.Sync)
            {
                inPortal = state.World.InBounds(bx, by, bz) &&
                           state.World.GetBlock(bx, by, bz) == BlockId.NetherPortal;
            }

            if (!inPortal)
            {
                continue;
            }

            var destination = player.World == (byte)Dimension.Overworld ? (byte)Dimension.Nether : (byte)Dimension.Overworld;
            var destinationState = _getWorld(destination);

            var targetX = destination == (byte)Dimension.Nether
                ? (int)MathF.Floor(pos.XPosition / 8f)
                : (int)MathF.Floor(pos.XPosition * 8f);
            var targetY = by;
            var targetZ = destination == (byte)Dimension.Nether
                ? (int)MathF.Floor(pos.ZPosition / 8f)
                : (int)MathF.Floor(pos.ZPosition * 8f);

            targetX = Math.Clamp(targetX, 1, destinationState.World.SizeX - 3);
            targetZ = Math.Clamp(targetZ, 1, destinationState.World.SizeZ - 3);
            targetY = Math.Clamp(targetY, 1, destinationState.World.SizeY - 6);

            var portal = FindOrCreatePortal(destinationState, destination, targetX, targetY, targetZ);
            var joinPosition = FindPortalExit(destinationState, portal.X, portal.Y, portal.Z, player.Player.Position.Yaw, player.Player.Position.Pitch);

            player.World = destination;
            player.Player.World = destination;
            player.PortalCooldown = 4f;
            _queueWorld(player.Connection, player.GroupId, destination, player.Player, joinPosition);
            _broadcastPlayerList();

            var destName = destination == (byte)Dimension.Nether ? "the Nether" : "the Overworld";
            _log($"{player.Player.Username} entered {destName}.");
        }
    }

    private (int X, int Y, int Z) FindOrCreatePortal(ServerWorldState state, byte worldId, int targetX, int targetY, int targetZ)
    {
        var existing = FindNearestPortal(state, targetX, targetY, targetZ, 128);
        if (existing is not null)
        {
            return existing.Value;
        }

        return CreatePortalNear(state, worldId, targetX, targetY, targetZ);
    }

    private static (int X, int Y, int Z)? FindNearestPortal(ServerWorldState state, int targetX, int targetY, int targetZ, int radius)
    {
        lock (state.Sync)
        {
            var world = state.World;
            var minX = Math.Max(0, targetX - radius);
            var maxX = Math.Min(world.SizeX - 1, targetX + radius);
            var minZ = Math.Max(0, targetZ - radius);
            var maxZ = Math.Min(world.SizeZ - 1, targetZ + radius);
            var minY = Math.Max(0, targetY - radius);
            var maxY = Math.Min(world.SizeY - 1, targetY + radius);

            (int X, int Y, int Z)? best = null;
            var bestDist = long.MaxValue;

            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    for (var y = minY; y <= maxY; y++)
                    {
                        if (world.GetBlock(x, y, z) != BlockId.NetherPortal)
                        {
                            continue;
                        }

                        var dx = (long)x - targetX;
                        var dy = (long)y - targetY;
                        var dz = (long)z - targetZ;
                        var dist = dx * dx + dy * dy + dz * dz;
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            best = (x, y, z);
                        }
                    }
                }
            }

            return best;
        }
    }

    private (int X, int Y, int Z) CreatePortalNear(ServerWorldState state, byte worldId, int targetX, int targetY, int targetZ)
    {
        List<BlockChange> changes;
        int px, py, pz;

        lock (state.Sync)
        {
            var world = state.World;
            (px, py, pz) = FindPortalPlacement(world, targetX, targetY, targetZ);
            changes = new List<BlockChange>();
            BuildPortal(world, px, py, pz, alongX: true, changes);
        }

        foreach (var change in changes)
        {
            _broadcastBlockChange(worldId, change);
        }

        _log($"Created portal in dimension {worldId} at {px},{py},{pz}.");
        return (px + 1, py + 1, pz);
    }

    private static (int X, int Y, int Z) FindPortalPlacement(World world, int targetX, int targetY, int targetZ)
    {
        var baseX = Math.Clamp(targetX - 1, 1, world.SizeX - 4);
        var baseZ = Math.Clamp(targetZ, 1, world.SizeZ - 2);
        var preferredY = Math.Clamp(targetY - 1, 1, world.SizeY - 6);

        for (var offset = 0; offset < world.SizeY; offset++)
        {
            var up = preferredY + offset;
            if (up >= 1 && up < world.SizeY - 5 && CanPlacePortal(world, baseX, up, baseZ))
            {
                return (baseX, up, baseZ);
            }

            var down = preferredY - offset;
            if (down >= 1 && down < world.SizeY - 5 && CanPlacePortal(world, baseX, down, baseZ))
            {
                return (baseX, down, baseZ);
            }
        }

        return (baseX, preferredY, baseZ);
    }

    private static bool CanPlacePortal(World world, int x, int y, int z)
    {
        for (var dx = -1; dx <= 2; dx++)
        {
            for (var dy = 0; dy < 5; dy++)
            {
                var bx = x + dx;
                var by = y + dy;
                var bz = z;
                if (!world.InBounds(bx, by, bz))
                {
                    return false;
                }

                if (world.GetBlock(bx, by, bz) == BlockId.Bedrock)
                {
                    return false;
                }
            }
        }

        // Ensure there's solid ground under the two interior bottom blocks.
        for (var dx = 0; dx <= 1; dx++)
        {
            var below = world.GetBlock(x + dx, y - 1, z);
            if (below == BlockId.Air || BlockRegistry.IsReplaceable(below) || below == BlockId.NetherPortal)
            {
                return false;
            }
        }

        return true;
    }

    private static void BuildPortal(World world, int x, int y, int z, bool alongX, List<BlockChange> changes)
    {
        for (var offset = -1; offset <= 2; offset++)
        {
            for (var height = 0; height < 5; height++)
            {
                var frame = offset is -1 or 2 || height is 0 or 4;
                var block = frame ? BlockId.Obsidian : BlockId.NetherPortal;
                var px = alongX ? x + offset : x;
                var pz = alongX ? z : z + offset;
                var existing = world.GetBlock(px, y + height, pz);
                if (existing == block || existing == BlockId.Bedrock)
                {
                    continue;
                }

                if (world.SetBlock(px, y + height, pz, block))
                {
                    changes.Add(new BlockChange(px, y + height, pz, block));
                }
            }
        }

        // Clear a small pocket in front/behind so the exit is usable.
        for (var side = -1; side <= 1; side += 2)
        {
            for (var offset = 0; offset <= 1; offset++)
            {
                for (var height = 1; height <= 3; height++)
                {
                    var px = alongX ? x + offset : x + side;
                    var pz = alongX ? z + side : z + offset;
                    var py = y + height;
                    var existing = world.GetBlock(px, py, pz);
                    if (existing == BlockId.Obsidian || existing == BlockId.Bedrock)
                    {
                        continue;
                    }

                    if (existing != BlockId.Air && world.SetBlock(px, py, pz, BlockId.Air))
                    {
                        changes.Add(new BlockChange(px, py, pz, BlockId.Air));
                    }
                }
            }
        }
    }

    private static Position FindPortalExit(ServerWorldState state, int x, int y, int z, float yaw, float pitch)
    {
        // Prefer stepping out to the side of the portal so the player doesn't
        // immediately re-enter it after teleport cooldown expires.
        Span<(int dx, int dz)> offsets = stackalloc (int, int)[]
        {
            (1, 0), (-1, 0), (0, 1), (0, -1),
            (1, 1), (-1, 1), (1, -1), (-1, -1),
            (2, 0), (-2, 0), (0, 2), (0, -2),
        };

        lock (state.Sync)
        {
            foreach (var (dx, dz) in offsets)
            {
                var px = x + dx;
                var pz = z + dz;

                for (var py = y + 2; py >= y - 2; py--)
                {
                    if (py <= 0 || py + 1 >= state.World.SizeY) continue;

                    var feet = state.World.GetBlock(px, py, pz);
                    var head = state.World.GetBlock(px, py + 1, pz);
                    var below = state.World.GetBlock(px, py - 1, pz);

                    if (feet == BlockId.NetherPortal || head == BlockId.NetherPortal) continue;
                    if (feet != BlockId.Air && !BlockRegistry.IsReplaceable(feet)) continue;
                    if (head != BlockId.Air && !BlockRegistry.IsReplaceable(head)) continue;
                    if (below == BlockId.Air || BlockRegistry.IsReplaceable(below) || below == BlockId.NetherPortal) continue;

                    return new Position(px + 0.5f, py, pz + 0.5f, yaw, pitch);
                }
            }
        }

        return new Position(x + 0.5f, y, z + 0.5f, yaw, pitch);
    }
}
