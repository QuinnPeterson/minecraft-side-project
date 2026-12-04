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
