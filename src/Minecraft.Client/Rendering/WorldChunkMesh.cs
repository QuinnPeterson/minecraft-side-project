using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;

namespace Minecraft.Client.Rendering;

/// <summary>
/// The opaque and transparent geometry for one 16x16 column of the world.
/// Chunks live in their own buffers so edits only rebuild the affected area.
/// </summary>
public sealed class WorldChunkMesh : IDisposable
{
    public WorldChunkMesh(
        GraphicsDevice device,
        MeshData opaque,
        MeshData transparent,
        MeshData glass)
    {
        Opaque = new PrimitiveMesh<VertexPositionColorTexture>(
            device,
            opaque.Vertices,
            opaque.Indices);

        Transparent = new PrimitiveMesh<VertexPositionColorTexture>(
            device,
            transparent.Vertices,
            transparent.Indices);

        Glass = new PrimitiveMesh<VertexPositionColorTexture>(
            device,
            glass.Vertices,
            glass.Indices);
    }

    public PrimitiveMesh<VertexPositionColorTexture> Opaque { get; }

    public PrimitiveMesh<VertexPositionColorTexture> Transparent { get; }

    public PrimitiveMesh<VertexPositionColorTexture> Glass { get; }

    public void Dispose()
    {
        Opaque.Dispose();
        Transparent.Dispose();
        Glass.Dispose();
    }
}

/// <summary>Vertex and index lists used while building a chunk.</summary>
public sealed class MeshData
{
    public List<VertexPositionColorTexture> Vertices { get; } = new();

    public List<int> Indices { get; } = new();
}

/// <summary>
/// Converts blocks into textured geometry. Faces are culled against solid
/// neighbours, plants and water use their own shapes, and every face gets a
/// fixed directional shade so the world reads as cubes without dynamic lights.
/// </summary>
public static class WorldMeshBuilder
{
    private const int ChunkSize = WorldProtocol.ChunkSize;

    private static readonly Vector3[] TopCorners =
    {
        new(0, 1, 0), new(0, 1, 1), new(1, 1, 1), new(1, 1, 0),
    };

    private static readonly Vector3[] BottomCorners =
    {
        new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1),
    };

    private static readonly Vector3[] NorthCorners =
    {
        new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0),
    };

    private static readonly Vector3[] SouthCorners =
    {
        new(1, 0, 1), new(1, 1, 1), new(0, 1, 1), new(0, 0, 1),
    };

    private static readonly Vector3[] WestCorners =
    {
        new(0, 0, 1), new(0, 1, 1), new(0, 1, 0), new(0, 0, 0),
    };

    private static readonly Vector3[] EastCorners =
    {
        new(1, 0, 0), new(1, 1, 0), new(1, 1, 1), new(1, 0, 1),
    };

    // Side textures are upright: bottom-left, top-left, top-right, bottom-right.
    private static readonly Vector2[] SideUvs =
    {
        new(0, 1), new(0, 0), new(1, 0), new(1, 1),
    };

    // Top and bottom textures read left to right, near to far.
    private static readonly Vector2[] HorizontalUvs =
    {
        new(0, 0), new(1, 0), new(1, 1), new(0, 1),
    };

    public static WorldChunkMesh Build(
        GraphicsDevice device,
        World world,
        int chunkX,
        int chunkZ)
    {
        var opaque = new MeshData();
        var transparent = new MeshData();
        var glass = new MeshData();

        var baseX = chunkX * ChunkSize;
        var baseZ = chunkZ * ChunkSize;

        for (var x = baseX; x < baseX + ChunkSize; x++)
        {
            for (var z = baseZ; z < baseZ + ChunkSize; z++)
            {
                for (var y = 0; y < world.SizeY; y++)
                {
                    var block = world.GetBlock(x, y, z);

                    if (block == BlockId.Air)
                    {
                        continue;
                    }

                    if (!BlockRegistry.TryGet(block, out var definition))
                    {
                        continue;
                    }

                    var light = world.GetLight(x, y, z);
                    var target = definition.Shape == BlockShape.Glass
                        ? glass
                        : definition.UsesTransparentPass
                            ? transparent
                            : opaque;
                    switch (definition.Shape)
                    {
                        case BlockShape.Water:
                            AddWater(target, world, x, y, z, definition);
                            break;

                        case BlockShape.Cross:
                            AddCross(
                                target,
                                new Vector3(x, y, z),
                                PlantHeight(block),
                                BlockAtlas.GetUvRect(definition.Texture),
                                Tint(definition, 1f, light));
                            break;

                        case BlockShape.Torch:
                            AddBox(
                                target,
                                new Vector3(x, y, z),
                                new Vector3(0.375f, 0f, 0.375f),
                                new Vector3(0.625f, 0.625f, 0.625f),
                                definition,
                                light);
                            break;

                        case BlockShape.SnowLayer:
                            AddSnowLayer(target, world, x, y, z, definition, light);
                            break;

                        case BlockShape.Fire:
                            AddCross(
                                target,
                                new Vector3(x, y, z),
                                1f,
                                BlockAtlas.GetUvRect(definition.Texture),
                                Tint(definition, 1f, 15));
                            break;

                        case BlockShape.Portal:
                            AddPortal(target, world, x, y, z, definition);
                            break;

                        default:
                            AddCube(target, world, x, y, z, definition);
                            break;
                    }
                }
            }
        }

        return new WorldChunkMesh(device, opaque, transparent, glass);
    }

    private static void AddCube(
        MeshData data,
        World world,
        int x,
        int y,
        int z,
        BlockDefinition definition)
    {
        var origin = new Vector3(x, y, z);
        var sideUv = BlockAtlas.GetUvRect(definition.Texture);
        var topUv = BlockAtlas.GetUvRect(definition.Top);
        var bottomUv = BlockAtlas.GetUvRect(definition.Bottom);
        var block = definition.Id;

        // Shade every face with the light of the air cell in front of it, which
        // is how Minecraft lights block faces (a placed block in the open is
        // therefore bright even though the block cell itself is opaque).
        if (IsFaceVisible(block, world.GetBlock(x, y + 1, z)))
        {
            AddFace(data, origin, TopCorners, topUv, HorizontalUvs,
                Tint(definition, 1f, world.GetLight(x, y + 1, z)));
        }

        if (y > 0 && IsFaceVisible(block, world.GetBlock(x, y - 1, z)))
        {
            AddFace(data, origin, BottomCorners, bottomUv, HorizontalUvs,
                Tint(definition, 0.45f, world.GetLight(x, y - 1, z)));
        }

        if (FaceVisible(world, block, x, y, z, 0, 0, -1))
        {
            AddFace(data, origin, NorthCorners, sideUv, SideUvs,
                Tint(definition, 0.72f, world.GetLight(x, y, z - 1)));
        }

        if (FaceVisible(world, block, x, y, z, 0, 0, 1))
        {
            AddFace(data, origin, SouthCorners, sideUv, SideUvs,
                Tint(definition, 0.80f, world.GetLight(x, y, z + 1)));
        }

        if (FaceVisible(world, block, x, y, z, -1, 0, 0))
        {
            AddFace(data, origin, WestCorners, sideUv, SideUvs,
                Tint(definition, 0.68f, world.GetLight(x - 1, y, z)));
        }

        if (FaceVisible(world, block, x, y, z, 1, 0, 0))
        {
            AddFace(data, origin, EastCorners, sideUv, SideUvs,
                Tint(definition, 0.76f, world.GetLight(x + 1, y, z)));
        }
    }

    /// <summary>
    /// Faces on the outside of the world are never visible to a player inside
    /// it, so skip them instead of building geometry for the world shell.
    /// </summary>
    private static bool FaceVisible(
        World world,
        BlockId current,
        int x,
        int y,
        int z,
        int dx,
        int dy,
        int dz) =>
        world.InBounds(x + dx, y + dy, z + dz) &&
        IsFaceVisible(current, world.GetBlock(x + dx, y + dy, z + dz));

    private static void AddWater(
        MeshData data,
        World world,
        int x,
        int y,
        int z,
        BlockDefinition definition)
    {
        var origin = new Vector3(x, y, z);
        var uv = BlockAtlas.GetUvRect(definition.Texture);
        var fallback = WaterHeight(definition.Id);
        var block = definition.Id;

        var isWater = BlockRegistry.IsWater(block);
        var h00 = GetWaterCornerHeight(world, x, y, z, fallback, isWater);
        var h10 = GetWaterCornerHeight(world, x + 1, y, z, fallback, isWater);
        var h11 = GetWaterCornerHeight(world, x + 1, y, z + 1, fallback, isWater);
        var h01 = GetWaterCornerHeight(world, x, y, z + 1, fallback, isWater);

        if (y > 0 && IsFaceVisible(block, world.GetBlock(x, y - 1, z)))
        {
            AddFace(data, origin, BottomCorners, uv, HorizontalUvs,
                Tint(definition, 0.42f, world.GetLight(x, y - 1, z)));
        }

        if (y < world.SizeY - 1 && IsFaceVisible(block, world.GetBlock(x, y + 1, z)))
        {
            var top = new[]
            {
                new Vector3(0f, h00, 0f),
                new Vector3(0f, h01, 1f),
                new Vector3(1f, h11, 1f),
                new Vector3(1f, h10, 0f),
            };

            var topUvs = GetWaterTopUvs(world, x, y, z, block);
            AddFace(data, origin, top, uv, topUvs,
                Tint(definition, 1f, world.GetLight(x, y + 1, z)));
        }

        if (FaceVisible(world, block, x, y, z, 0, 0, -1))
        {
            var north = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(0f, h00, 0f),
                new Vector3(1f, h10, 0f),
                new Vector3(1f, 0f, 0f),
            };

            AddFace(data, origin, north, uv, WaterSideUvs(h00, h10),
                Tint(definition, 0.65f, world.GetLight(x, y, z - 1)));
        }

        if (FaceVisible(world, block, x, y, z, 0, 0, 1))
        {
            var south = new[]
            {
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, h01, 1f),
                new Vector3(1f, h11, 1f),
                new Vector3(1f, 0f, 1f),
            };

            AddFace(data, origin, south, uv, WaterSideUvs(h01, h11),
                Tint(definition, 0.72f, world.GetLight(x, y, z + 1)));
        }

        if (FaceVisible(world, block, x, y, z, -1, 0, 0))
        {
            var west = new[]
            {
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, h01, 1f),
                new Vector3(0f, h00, 0f),
                new Vector3(0f, 0f, 0f),
            };

            AddFace(data, origin, west, uv, WaterSideUvs(h01, h00),
                Tint(definition, 0.62f, world.GetLight(x - 1, y, z)));
        }

        if (FaceVisible(world, block, x, y, z, 1, 0, 0))
        {
            var east = new[]
            {
                new Vector3(1f, 0f, 0f),
                new Vector3(1f, h10, 0f),
                new Vector3(1f, h11, 1f),
                new Vector3(1f, 0f, 1f),
            };

            AddFace(data, origin, east, uv, WaterSideUvs(h10, h11),
                Tint(definition, 0.70f, world.GetLight(x + 1, y, z)));
        }
    }

    private static void AddSnowLayer(
        MeshData data,
        World world,
        int x,
        int y,
        int z,
        BlockDefinition definition,
        byte light)
    {
        var origin = new Vector3(x, y, z);
        var uv = BlockAtlas.GetUvRect(definition.Texture);
        var block = definition.Id;

        // A snow layer is a thin slab in its own cell. Cull faces shared with
        // neighbouring snow or solid blocks: otherwise adjacent layers draw
        // the same coplanar quads twice and z-fight.
        var above = world.InBounds(x, y + 1, z)
            ? world.GetBlock(x, y + 1, z)
            : BlockId.Air;

        if (above != block && !BlockRegistry.IsOpaque(above))
        {
            var top = new[]
            {
                new Vector3(0f, 0.125f, 0f),
                new Vector3(0f, 0.125f, 1f),
                new Vector3(1f, 0.125f, 1f),
                new Vector3(1f, 0.125f, 0f),
            };

            AddFace(data, origin, top, uv, HorizontalUvs,
                Tint(definition, 1f, world.GetLight(x, y + 1, z)));
        }

        var north = new[]
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 0.125f, 0f),
            new Vector3(1f, 0.125f, 0f),
            new Vector3(1f, 0f, 0f),
        };

        var south = new[]
        {
            new Vector3(1f, 0f, 1f),
            new Vector3(1f, 0.125f, 1f),
            new Vector3(0f, 0.125f, 1f),
            new Vector3(0f, 0f, 1f),
        };

        var west = new[]
        {
            new Vector3(0f, 0f, 1f),
            new Vector3(0f, 0.125f, 1f),
            new Vector3(0f, 0.125f, 0f),
            new Vector3(0f, 0f, 0f),
        };

        var east = new[]
        {
            new Vector3(1f, 0f, 0f),
            new Vector3(1f, 0.125f, 0f),
            new Vector3(1f, 0.125f, 1f),
            new Vector3(1f, 0f, 1f),
        };

        if (FaceVisible(world, block, x, y, z, 0, 0, -1))
        {
            AddFace(data, origin, north, uv, SideUvs,
                Tint(definition, 0.72f, world.GetLight(x, y, z - 1)));
        }

        if (FaceVisible(world, block, x, y, z, 0, 0, 1))
        {
            AddFace(data, origin, south, uv, SideUvs,
                Tint(definition, 0.80f, world.GetLight(x, y, z + 1)));
        }

        if (FaceVisible(world, block, x, y, z, -1, 0, 0))
        {
            AddFace(data, origin, west, uv, SideUvs,
                Tint(definition, 0.68f, world.GetLight(x - 1, y, z)));
        }

        if (FaceVisible(world, block, x, y, z, 1, 0, 0))
        {
            AddFace(data, origin, east, uv, SideUvs,
                Tint(definition, 0.76f, world.GetLight(x + 1, y, z)));
        }
    }

    private static void AddBox(
        MeshData data,
        Vector3 origin,
        Vector3 min,
        Vector3 max,
        BlockDefinition definition,
        byte light)
    {
        var sideUv = BlockAtlas.GetUvRect(definition.Texture);
        var topUv = BlockAtlas.GetUvRect(definition.Top);
        var bottomUv = BlockAtlas.GetUvRect(definition.Bottom);

        Vector3 Corner(Vector3 unit) => min + unit * (max - min);

        AddFace(data, origin,
            new[] { Corner(TopCorners[0]), Corner(TopCorners[1]), Corner(TopCorners[2]), Corner(TopCorners[3]) },
            topUv, HorizontalUvs, Tint(definition, 1f, light));

        AddFace(data, origin,
            new[] { Corner(BottomCorners[0]), Corner(BottomCorners[1]), Corner(BottomCorners[2]), Corner(BottomCorners[3]) },
            bottomUv, HorizontalUvs, Tint(definition, 0.45f, light));

        AddFace(data, origin,
            new[] { Corner(NorthCorners[0]), Corner(NorthCorners[1]), Corner(NorthCorners[2]), Corner(NorthCorners[3]) },
            sideUv, SideUvs, Tint(definition, 0.72f, light));

        AddFace(data, origin,
            new[] { Corner(SouthCorners[0]), Corner(SouthCorners[1]), Corner(SouthCorners[2]), Corner(SouthCorners[3]) },
            sideUv, SideUvs, Tint(definition, 0.80f, light));

        AddFace(data, origin,
            new[] { Corner(WestCorners[0]), Corner(WestCorners[1]), Corner(WestCorners[2]), Corner(WestCorners[3]) },
            sideUv, SideUvs, Tint(definition, 0.68f, light));

        AddFace(data, origin,
            new[] { Corner(EastCorners[0]), Corner(EastCorners[1]), Corner(EastCorners[2]), Corner(EastCorners[3]) },
            sideUv, SideUvs, Tint(definition, 0.76f, light));
    }

    private static void AddPortal(
        MeshData data,
        World world,
        int x,
        int y,
        int z,
        BlockDefinition definition)
    {
        var origin = new Vector3(x, y, z);
        var uv = BlockAtlas.GetUvRect(definition.Texture);
        var color = Tint(definition, 1f, 15);

        var alongX = world.GetBlock(x - 1, y, z) == BlockId.NetherPortal ||
                     world.GetBlock(x + 1, y, z) == BlockId.NetherPortal ||
                     world.GetBlock(x - 1, y, z) == BlockId.Obsidian ||
                     world.GetBlock(x + 1, y, z) == BlockId.Obsidian;

        if (alongX)
        {
            AddQuad(data, origin,
                new Vector3(0f, 0f, 0.5f),
                new Vector3(0f, 1f, 0.5f),
                new Vector3(1f, 1f, 0.5f),
                new Vector3(1f, 0f, 0.5f),
                uv, color);
            AddQuad(data, origin,
                new Vector3(1f, 0f, 0.5f),
                new Vector3(1f, 1f, 0.5f),
                new Vector3(0f, 1f, 0.5f),
                new Vector3(0f, 0f, 0.5f),
                uv, color);
        }
        else
        {
            AddQuad(data, origin,
                new Vector3(0.5f, 0f, 0f),
                new Vector3(0.5f, 1f, 0f),
                new Vector3(0.5f, 1f, 1f),
                new Vector3(0.5f, 0f, 1f),
                uv, color);
            AddQuad(data, origin,
                new Vector3(0.5f, 0f, 1f),
                new Vector3(0.5f, 1f, 1f),
                new Vector3(0.5f, 1f, 0f),
                new Vector3(0.5f, 0f, 0f),
                uv, color);
        }
    }

    private static void AddCross(
        MeshData data,
        Vector3 origin,
        float height,
        Vector4 uv,
        Color color)
    {
        AddQuad(data, origin,
            new Vector3(0.15f, 0f, 0.15f),
            new Vector3(0.15f, height, 0.15f),
            new Vector3(0.85f, height, 0.85f),
            new Vector3(0.85f, 0f, 0.85f),
            uv, color);

        AddQuad(data, origin,
            new Vector3(0.85f, 0f, 0.15f),
            new Vector3(0.85f, height, 0.15f),
            new Vector3(0.15f, height, 0.85f),
            new Vector3(0.15f, 0f, 0.85f),
            uv, color);
    }

    private static void AddQuad(
        MeshData data,
        Vector3 origin,
        Vector3 bottomLeft,
        Vector3 topLeft,
        Vector3 topRight,
        Vector3 bottomRight,
        Vector4 uv,
        Color color)
    {
        var start = data.Vertices.Count;

        data.Vertices.Add(new VertexPositionColorTexture(origin + bottomLeft, color, Uv(uv, 0f, 1f)));
        data.Vertices.Add(new VertexPositionColorTexture(origin + topLeft, color, Uv(uv, 0f, 0f)));
        data.Vertices.Add(new VertexPositionColorTexture(origin + topRight, color, Uv(uv, 1f, 0f)));
        data.Vertices.Add(new VertexPositionColorTexture(origin + bottomRight, color, Uv(uv, 1f, 1f)));

        data.Indices.Add(start);
        data.Indices.Add(start + 1);
        data.Indices.Add(start + 2);
        data.Indices.Add(start);
        data.Indices.Add(start + 2);
        data.Indices.Add(start + 3);
    }

    private static void AddFace(
        MeshData data,
        Vector3 origin,
        Vector3[] corners,
        Vector4 uv,
        Vector2[] pattern,
        Color color)
    {
        var start = data.Vertices.Count;

        for (var i = 0; i < 4; i++)
        {
            data.Vertices.Add(new VertexPositionColorTexture(
                origin + corners[i],
                color,
                Uv(uv, pattern[i].X, pattern[i].Y)));
        }

        data.Indices.Add(start);
        data.Indices.Add(start + 1);
        data.Indices.Add(start + 2);
        data.Indices.Add(start);
        data.Indices.Add(start + 2);
        data.Indices.Add(start + 3);
    }

    private static Vector2 Uv(Vector4 rect, float u, float v) =>
        new(
            MathHelper.Lerp(rect.X, rect.Z, u),
            MathHelper.Lerp(rect.Y, rect.W, v));

    private static bool IsFaceVisible(BlockId current, BlockId neighbor)
    {
        if (neighbor == BlockId.Air)
        {
            return true;
        }

        if (neighbor == current)
        {
            return false;
        }

        if (BlockRegistry.IsWater(current) && BlockRegistry.IsWater(neighbor))
        {
            return false;
        }

        if (BlockRegistry.IsLava(current) && BlockRegistry.IsLava(neighbor))
        {
            return false;
        }

        if (!BlockRegistry.TryGet(neighbor, out var definition))
        {
            return false;
        }

        // Glass: only show faces against air/liquids to avoid transparent overdraw artifacts.
        if (current == BlockId.Glass)
        {
            return BlockRegistry.IsWater(neighbor) || BlockRegistry.IsLava(neighbor);
        }

        return definition.IsTransparent || definition.Shape == BlockShape.Water;
    }

    /// <summary>
    /// Corner height for smooth water. Averages the four surrounding columns like
    /// classic Minecraft: if water is above, the corner is full; sources/falling
    /// water contribute more weight; non-solid neighbors pull the edge down.
    /// </summary>
    private static float GetWaterCornerHeight(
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

    private static float WaterHeight(BlockId block)
    {
        var depth = GetRenderedWaterDepth(block);
        if (depth < 0)
        {
            return 0.8888889f;
        }

        return 1f - WaterHeightFromDepth(depth);
    }

    private static Vector2[] WaterSideUvs(float leftHeight, float rightHeight) =>
        new[]
        {
            new Vector2(0f, 1f),
            new Vector2(0f, 1f - leftHeight),
            new Vector2(1f, 1f - rightHeight),
            new Vector2(1f, 1f),
        };

    private static Vector2[] GetWaterTopUvs(World world, int x, int y, int z, BlockId block)
    {
        var angle = GetWaterSlopeAngle(world, x, y, z, block);
        if (angle <= -999f)
        {
            return HorizontalUvs;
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
            var ok = FaceVisible(world, block, x, y, z, 0, 0, -1) ||
                     FaceVisible(world, block, x, y, z, 0, 0, 1) ||
                     FaceVisible(world, block, x, y, z, -1, 0, 0) ||
                     FaceVisible(world, block, x, y, z, 1, 0, 0) ||
                     FaceVisible(world, block, x, y + 1, z, 0, 0, -1) ||
                     FaceVisible(world, block, x, y + 1, z, 0, 0, 1) ||
                     FaceVisible(world, block, x, y + 1, z, -1, 0, 0) ||
                     FaceVisible(world, block, x, y + 1, z, 1, 0, 0);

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

    private static float PlantHeight(BlockId block)
    {
        if (BlockRegistry.IsCrop(block))
        {
            return 0.35f + 0.1f * ((int)block - (int)BlockId.Wheat1);
        }

        return block switch
        {
            BlockId.Sapling => 0.7f,
            BlockId.SugarCane => 1f,
            _ => 0.95f,
        };
    }

    private static Color Tint(BlockDefinition definition, float shade, byte light)
    {
        var rgb = definition.Tint;
        var factor = shade * LightFactor(light);
        var red = (byte)Math.Clamp((int)(((rgb >> 16) & 0xFF) * factor), 0, 255);
        var green = (byte)Math.Clamp((int)(((rgb >> 8) & 0xFF) * factor), 0, 255);
        var blue = (byte)Math.Clamp((int)((rgb & 0xFF) * factor), 0, 255);
        var alpha = (byte)Math.Clamp((int)(definition.Alpha * 255f), 0, 255);
        return new Color(red, green, blue, alpha);
    }

    /// <summary>
    /// Maps a 0-15 light level to a brightness multiplier. Even unlit caves
    /// keep a little ambient light so they stay readable.
    /// </summary>
    private static float LightFactor(byte light)
    {
        var level = Math.Clamp((int)light, 0, 15) / 15f;
        return 0.16f + 0.84f * level;
    }
}
