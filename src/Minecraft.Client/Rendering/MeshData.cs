using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;

namespace Minecraft.Client.Rendering;

/// <summary>Vertex and index lists used while building a chunk.</summary>
public sealed class MeshData
{
    public List<VertexPositionColorTexture> Vertices { get; } = new();

    public List<int> Indices { get; } = new();
}
