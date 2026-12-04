using Minecraft.Shared.Blocks;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;

namespace Minecraft.Server.Worlds;

/// <summary>
/// Ignites nether portals from fire placed inside an obsidian frame and
/// collapses portals whose frame has been broken. Runs on the block-simulation
/// thread; the world lock is held by the caller.
/// </summary>
internal sealed class PortalIgnition
{
    private readonly World _world;
    private readonly Action<int, int, int> _activateNeighbors;

    public PortalIgnition(World world, Action<int, int, int> activateNeighbors)
    {
        _world = world;
        _activateNeighbors = activateNeighbors;
    }

    public void TryIgnitePortal(List<BlockChange> changes, int x, int y, int z)
    {
        TryIgnitePortalFrame(changes, x, y, z, alongX: true);
        TryIgnitePortalFrame(changes, x, y, z, alongX: false);
    }

    private void TryIgnitePortalFrame(List<BlockChange> changes, int x, int y, int z, bool alongX)
    {
        var minOffset = 0;
        while (true)
        {
            var nx = alongX ? x + minOffset - 1 : x;
            var nz = alongX ? z : z + minOffset - 1;
            if (!_world.InBounds(nx, y, nz) || !IsPortalInterior(_world.GetBlock(nx, y, nz))) break;
            minOffset--;
            if (minOffset < -22) return;
        }

        var baseX = alongX ? x + minOffset : x;
        var baseZ = alongX ? z : z + minOffset;
        var baseY = y;
        while (baseY > 0 && _world.InBounds(baseX, baseY - 1, baseZ) &&
               IsPortalInterior(_world.GetBlock(baseX, baseY - 1, baseZ)))
        {
            baseY--;
        }

        for (var width = 2; width <= 21; width++)
        {
            for (var height = 3; height <= 21; height++)
            {
                if (IsValidPortalFrame(baseX, baseY, baseZ, width, height, alongX))
                {
                    FillPortalFrame(changes, baseX, baseY, baseZ, width, height, alongX);
                    return;
                }
            }
        }
    }

    private bool IsPortalInterior(BlockId block) =>
        block == BlockId.Air || block == BlockId.Fire || block == BlockId.NetherPortal;

    private bool IsValidPortalFrame(int x, int y, int z, int width, int height, bool alongX)
    {
        var hasFire = false;

        for (var dx = -1; dx <= width; dx++)
        {
            for (var dy = -1; dy <= height; dy++)
            {
                var px = alongX ? x + dx : x;
                var py = y + dy;
                var pz = alongX ? z : z + dx;

                if (!_world.InBounds(px, py, pz)) return false;

                var frame = dx == -1 || dx == width || dy == -1 || dy == height;
                var corner = (dx == -1 || dx == width) && (dy == -1 || dy == height);
                var block = _world.GetBlock(px, py, pz);
                if (frame)
                {
                    if (!corner && block != BlockId.Obsidian) return false;
                }
                else
                {
                    if (!IsPortalInterior(block)) return false;
                    if (block == BlockId.Fire) hasFire = true;
                }
            }
        }

        return hasFire;
    }

    private void FillPortalFrame(List<BlockChange> changes, int x, int y, int z, int width, int height, bool alongX)
    {
        for (var dx = 0; dx < width; dx++)
        {
            for (var dy = 0; dy < height; dy++)
            {
                var px = alongX ? x + dx : x;
                var py = y + dy;
                var pz = alongX ? z : z + dx;

                if (_world.GetBlock(px, py, pz) == BlockId.NetherPortal)
                {
                    continue;
                }

                if (_world.SetBlock(px, py, pz, BlockId.NetherPortal))
                {
                    changes.Add(new BlockChange(px, py, pz, BlockId.NetherPortal));
                    _activateNeighbors(px, py, pz);
                }
            }
        }
    }

    public void BreakInvalidPortals(List<BlockChange> changes, int x, int y, int z)
    {
        Span<(int dx, int dy, int dz)> neighbors = stackalloc (int, int, int)[]
        {
            (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1),
        };

        for (var i = 0; i < neighbors.Length; i++)
        {
            var nx = x + neighbors[i].dx;
            var ny = y + neighbors[i].dy;
            var nz = z + neighbors[i].dz;
            if (!_world.InBounds(nx, ny, nz)) continue;
            if (_world.GetBlock(nx, ny, nz) != BlockId.NetherPortal) continue;

            CollapsePortalIfInvalid(changes, nx, ny, nz);
        }
    }

    private void CollapsePortalIfInvalid(List<BlockChange> changes, int x, int y, int z)
    {
        if (_world.GetBlock(x, y, z) != BlockId.NetherPortal)
        {
            return;
        }

        var hasX = _world.GetBlock(x + 1, y, z) == BlockId.NetherPortal ||
                   _world.GetBlock(x - 1, y, z) == BlockId.NetherPortal;
        var hasZ = _world.GetBlock(x, y, z + 1) == BlockId.NetherPortal ||
                   _world.GetBlock(x, y, z - 1) == BlockId.NetherPortal;

        var alongX = hasX || !hasZ;

        if (IsPortalRegionValid(x, y, z, alongX))
        {
            return;
        }

        var other = !alongX;
        if (IsPortalRegionValid(x, y, z, other))
        {
            return;
        }

        // Remove the detected orientation first; removing the wrong one would
        // delete only the start block and leave the real portal behind.
        RemovePortalRegion(changes, x, y, z, alongX);
        if (_world.InBounds(x, y, z) && _world.GetBlock(x, y, z) == BlockId.NetherPortal)
        {
            RemovePortalRegion(changes, x, y, z, other);
        }
    }

    private bool IsPortalRegionValid(int x, int y, int z, bool alongX)
    {
        if (!TryGetPortalBounds(x, y, z, alongX, out var minX, out var minY, out var minZ, out var maxX, out var maxY, out var maxZ))
        {
            return false;
        }

        var width = alongX ? maxX - minX + 1 : maxZ - minZ + 1;
        var height = maxY - minY + 1;
        if (width < 2 || height < 3 || width > 21 || height > 21)
        {
            return false;
        }

        for (var dx = -1; dx <= width; dx++)
        {
            for (var dy = -1; dy <= height; dy++)
            {
                var px = alongX ? minX + dx : minX;
                var py = minY + dy;
                var pz = alongX ? minZ : minZ + dx;
                if (!_world.InBounds(px, py, pz)) return false;

                var frame = dx == -1 || dx == width || dy == -1 || dy == height;
                var corner = (dx == -1 || dx == width) && (dy == -1 || dy == height);
                var block = _world.GetBlock(px, py, pz);
                if (frame)
                {
                    if (!corner && block != BlockId.Obsidian) return false;
                }
                else
                {
                    if (block != BlockId.NetherPortal) return false;
                }
            }
        }

        return true;
    }

    private bool TryGetPortalBounds(int x, int y, int z, bool alongX, out int minX, out int minY, out int minZ, out int maxX, out int maxY, out int maxZ)
    {
        minX = maxX = x;
        minY = maxY = y;
        minZ = maxZ = z;

        if (_world.GetBlock(x, y, z) != BlockId.NetherPortal)
        {
            return false;
        }

        var queue = new Queue<(int x, int y, int z)>();
        var visited = new HashSet<(int x, int y, int z)>();
        queue.Enqueue((x, y, z));
        visited.Add((x, y, z));

        while (queue.Count > 0)
        {
            var (cx, cy, cz) = queue.Dequeue();
            minX = Math.Min(minX, cx); maxX = Math.Max(maxX, cx);
            minY = Math.Min(minY, cy); maxY = Math.Max(maxY, cy);
            minZ = Math.Min(minZ, cz); maxZ = Math.Max(maxZ, cz);

            var dirs = alongX
                ? new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0) }
                : new[] { (0, 0, 1), (0, 0, -1), (0, 1, 0), (0, -1, 0) };

            foreach (var (dx, dy, dz) in dirs)
            {
                var n = (cx + dx, cy + dy, cz + dz);
                if (visited.Contains(n)) continue;
                if (!_world.InBounds(n.Item1, n.Item2, n.Item3)) continue;
                if (_world.GetBlock(n.Item1, n.Item2, n.Item3) != BlockId.NetherPortal) continue;
                visited.Add(n);
                queue.Enqueue(n);
            }
        }

        // For an alongX portal, Z should be constant; for alongZ, X should be constant.
        if (alongX && minZ != maxZ) return false;
        if (!alongX && minX != maxX) return false;
        return true;
    }

    private void RemovePortalRegion(List<BlockChange> changes, int x, int y, int z, bool alongX)
    {
        if (_world.GetBlock(x, y, z) != BlockId.NetherPortal)
        {
            return;
        }

        var queue = new Queue<(int x, int y, int z)>();
        var visited = new HashSet<(int x, int y, int z)>();
        queue.Enqueue((x, y, z));
        visited.Add((x, y, z));

        while (queue.Count > 0)
        {
            var (cx, cy, cz) = queue.Dequeue();
            if (_world.SetBlock(cx, cy, cz, BlockId.Air))
            {
                changes.Add(new BlockChange(cx, cy, cz, BlockId.Air));
                _activateNeighbors(cx, cy, cz);
            }

            var dirs = alongX
                ? new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0) }
                : new[] { (0, 0, 1), (0, 0, -1), (0, 1, 0), (0, -1, 0) };

            foreach (var (dx, dy, dz) in dirs)
            {
                var n = (cx + dx, cy + dy, cz + dz);
                if (visited.Contains(n)) continue;
                if (!_world.InBounds(n.Item1, n.Item2, n.Item3)) continue;
                if (_world.GetBlock(n.Item1, n.Item2, n.Item3) != BlockId.NetherPortal) continue;
                visited.Add(n);
                queue.Enqueue(n);
            }
        }
    }
}
