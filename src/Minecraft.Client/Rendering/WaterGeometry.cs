using System;
using Microsoft.Xna.Framework;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Worlds;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Smooth-water geometry: corner heights, liquid UVs and flow slope used
/// when meshing water and lava surfaces.
/// </summary>
internal static class WaterGeometry
{
    /// <summary>
    /// Corner height for smooth water. Averages the four surrounding columns like
    /// classic Minecraft: if water is above, the corner is full; sources/falling
    /// water contribute more weight; non-solid neighbors pull the edge down.
    /// </summary>
    internal static float GetWaterCornerHeight(
        World world,
        int cornerX,
        int y,
        int cornerZ,
        float fallback,
        bool water)
    {
        var totalHeight = 0f;
        var totalWeight = 0f;
        bool IsSameFluid(BlockId b) => water ? BlockRegistry.IsWater(b) : BlockRegistry.IsLava(b);

        for (var dx = -1; dx <= 0; dx++)
        {
            for (var dz = -1; dz <= 0; dz++)
            {
                var bx = cornerX + dx;
                var bz = cornerZ + dz;
                var block = world.GetBlock(bx, y, bz);

                if (IsSameFluid(world.GetBlock(bx, y + 1, bz)))
                {
                    return 1f;
                }

                if (IsSameFluid(block))
                {
                    var depth = GetRenderedWaterDepth(block);
                    var h = WaterHeightFromDepth(depth);
                    if (depth == 0)
                    {
                        totalHeight += h * 10f;
                        totalWeight += 10f;
                    }

                    totalHeight += h;
                    totalWeight += 1f;
                }
                else if (!BlockRegistry.IsOpaque(block))
                {
                    totalHeight += 1f;
                    totalWeight += 1f;
                }
            }
        }

        return totalWeight <= 0f ? fallback : 1f - totalHeight / totalWeight;
    }

    private static int GetRenderedWaterDepth(BlockId block)
    {
        if (block == BlockId.WaterFalling)
        {
            return 0;
        }

        if (BlockRegistry.IsWater(block))
        {
            var level = BlockRegistry.WaterLevel(block);
            return level < 0 ? -1 : (level >= 8 ? 0 : level);
        }

        if (BlockRegistry.IsLava(block))
        {
            var level = BlockRegistry.LavaLevel(block);
            return level < 0 ? -1 : (level >= 8 ? 0 : level);
        }

        return -1;
    }

    /// <summary>MC-style liquid height: higher depth means lower surface.</summary>
    private static float WaterHeightFromDepth(int depth)
    {
        if (depth >= 8)
        {
            depth = 0;
        }

        return (depth + 1) / 9f;
    }

    internal static float WaterHeight(BlockId block)
    {
        var depth = GetRenderedWaterDepth(block);
        if (depth < 0)
        {
            return 0.8888889f;
        }

        return 1f - WaterHeightFromDepth(depth);
    }

    internal static Vector2[] WaterSideUvs(float leftHeight, float rightHeight) =>
        new[]
        {
            new Vector2(0f, 1f),
            new Vector2(0f, 1f - leftHeight),
            new Vector2(1f, 1f - rightHeight),
            new Vector2(1f, 1f),
        };

    internal static Vector2[] GetWaterTopUvs(World world, int x, int y, int z, BlockId block)
    {
        var angle = GetWaterSlopeAngle(world, x, y, z, block);
        if (angle <= -999f)
        {
            return WorldMeshBuilder.HorizontalUvs;
        }

        var s = MathF.Sin(angle) * 0.5f;
        var c = MathF.Cos(angle) * 0.5f;
        var center = new Vector2(0.5f, 0.5f);

        // TopCorners order: (0,1,0), (0,1,1), (1,1,1), (1,1,0) in world space.
        // HorizontalUvs gives (0,0),(1,0),(1,1),(0,1) for those corners.
        return
        [
            new Vector2(center.X - c - s, center.Y - c + s),
            new Vector2(center.X - c + s, center.Y + c + s),
            new Vector2(center.X + c + s, center.Y + c - s),
            new Vector2(center.X + c - s, center.Y - c - s),
        ];
    }

    private static float GetWaterSlopeAngle(World world, int x, int y, int z, BlockId block)
    {
        var water = BlockRegistry.IsWater(block);
        bool IsSameFluid(BlockId b) => water ? BlockRegistry.IsWater(b) : BlockRegistry.IsLava(b);

        var flowX = 0f;
        var flowZ = 0f;
        var mid = GetRenderedWaterDepth(block);
        if (mid < 0)
        {
            return -1000f;
        }

        for (var dir = 0; dir < 4; dir++)
        {
            var xt = x;
            var zt = z;
            if (dir == 0) xt--;
            if (dir == 1) zt--;
            if (dir == 2) xt++;
            if (dir == 3) zt++;

            var neighbor = world.GetBlock(xt, y, zt);
            var t = IsSameFluid(neighbor) ? GetRenderedWaterDepth(neighbor) : -1;
            if (t < 0)
            {
                if (!BlockRegistry.IsOpaque(neighbor))
                {
                    var belowNeighbor = world.GetBlock(xt, y - 1, zt);
                    var belowDepth = IsSameFluid(belowNeighbor) ? GetRenderedWaterDepth(belowNeighbor) : -1;
                    if (belowDepth >= 0)
                    {
                        var dirFactor = belowDepth - (mid - 8);
                        flowX += (xt - x) * dirFactor;
                        flowZ += (zt - z) * dirFactor;
                    }
                }
            }
            else
            {
                var dirFactor = t - mid;
                flowX += (xt - x) * dirFactor;
                flowZ += (zt - z) * dirFactor;
            }
        }

        if (block == BlockId.WaterFalling || block == BlockId.LavaFalling)
        {
            var ok = WorldMeshBuilder.FaceVisible(world, block, x, y, z, 0, 0, -1) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y, z, 0, 0, 1) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y, z, -1, 0, 0) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y, z, 1, 0, 0) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y + 1, z, 0, 0, -1) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y + 1, z, 0, 0, 1) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y + 1, z, -1, 0, 0) ||
                     WorldMeshBuilder.FaceVisible(world, block, x, y + 1, z, 1, 0, 0);

            if (ok)
            {
                var len = MathF.Sqrt(flowX * flowX + flowZ * flowZ);
                if (len > 0.0001f)
                {
                    flowX /= len;
                    flowZ /= len;
                }

                flowX += 0f;
                flowZ += 0f;
                // Downward bias from C++: flow.add(0,-6,0) then normalize; for 2D angle
                // we keep horizontal as-is but mark as flowing.
                return MathF.Atan2(flowZ, flowX) - MathF.PI * 0.5f;
            }
        }

        if (MathF.Abs(flowX) < 0.0001f && MathF.Abs(flowZ) < 0.0001f)
        {
            return -1000f;
        }

        return MathF.Atan2(flowZ, flowX) - MathF.PI * 0.5f;
    }
}
