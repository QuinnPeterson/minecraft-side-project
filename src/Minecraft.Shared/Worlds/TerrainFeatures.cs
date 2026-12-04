using Minecraft.Shared.Blocks;

namespace Minecraft.Shared.Worlds;

/// <summary>
/// Decoration pass helpers: ore veins, trees and plants scattered across
/// a generated overworld.
/// </summary>
internal static class TerrainFeatures
{
    internal static void ScatterVeins(
        World world,
        Random random,
        BlockId ore,
        int veins,
        int minY,
        int maxY,
        int minSize,
        int maxSize)
    {
        for (var vein = 0; vein < veins; vein++)
        {
            var x = random.Next(1, world.SizeX - 1);
            var y = random.Next(minY, Math.Min(maxY, world.SizeY - 2));
            var z = random.Next(1, world.SizeZ - 1);
            var size = random.Next(minSize, maxSize + 1);

            for (var i = 0; i < size; i++)
            {
                if (world.InBounds(x, y, z) && world.GetBlock(x, y, z) == BlockId.Stone)
                {
                    world.SetBlock(x, y, z, ore);
                }

                x += random.Next(-1, 2);
                y += random.Next(-1, 2);
                z += random.Next(-1, 2);

                if (y < minY || y > maxY)
                {
                    break;
                }
            }
        }
    }

    internal static void PlaceTree(World world, Random random, int x, int groundY, int z)
    {
        var trunkHeight = 4 + random.Next(3);
        var topY = groundY + trunkHeight;

        if (!world.InBounds(x, topY + 1, z))
        {
            return;
        }

        for (var y = groundY + 1; y <= topY; y++)
        {
            if (world.GetBlock(x, y, z) != BlockId.Air)
            {
                return;
            }
        }

        for (var y = groundY + 1; y <= topY; y++)
        {
            world.SetBlock(x, y, z, BlockId.Wood);
        }

        for (var dy = -2; dy <= 1; dy++)
        {
            var radius = dy <= 0 ? 2 : 1;
            var leafY = topY + dy;

            for (var dx = -radius; dx <= radius; dx++)
            {
                for (var dz = -radius; dz <= radius; dz++)
                {
                    if (radius == 2 && Math.Abs(dx) == radius && Math.Abs(dz) == radius)
                    {
                        continue;
                    }

                    if (dx == 0 && dz == 0 && dy <= 0)
                    {
                        continue;
                    }

                    var leafX = x + dx;
                    var leafZ = z + dz;

                    if (world.InBounds(leafX, leafY, leafZ) &&
                        world.GetBlock(leafX, leafY, leafZ) == BlockId.Air)
                    {
                        world.SetBlock(leafX, leafY, leafZ, BlockId.Leaves);
                    }
                }
            }
        }

        world.SetBlock(x, topY + 1, z, BlockId.Leaves);
    }

    internal static bool HasWaterNeighbor(World world, int x, int y, int z)
    {
        return BlockRegistry.IsWater(world.GetBlock(x + 1, y, z)) ||
               BlockRegistry.IsWater(world.GetBlock(x - 1, y, z)) ||
               BlockRegistry.IsWater(world.GetBlock(x, y, z + 1)) ||
               BlockRegistry.IsWater(world.GetBlock(x, y, z - 1));
    }
}
