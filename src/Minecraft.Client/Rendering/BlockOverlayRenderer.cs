using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Minecraft.Client.Rendering;

/// <summary>
/// The white wireframe around the targeted block plus the multiplicative
/// crack texture that shows survival break progress. Owns the crack mesh,
/// which is rebuilt only when the visible stage changes.
/// </summary>
public sealed class BlockOverlayRenderer : IDisposable
{
    private const int CrackStages = 9;

    private readonly GraphicsDevice _device;
    private readonly BasicEffect _texturedEffect;
    private readonly BasicEffect _colorEffect;
    private readonly Texture2D _atlas;

    private VertexBuffer? _crackVertices;
    private IndexBuffer? _crackIndices;
    private int _crackIndexCount;
    private int _crackStage = -1;

    public BlockOverlayRenderer(
        GraphicsDevice device,
        BasicEffect texturedEffect,
        BasicEffect colorEffect,
        Texture2D atlas)
    {
        _device = device;
        _texturedEffect = texturedEffect;
        _colorEffect = colorEffect;
        _atlas = atlas;
    }

    /// <summary>Draw the target outline, tinted red as a break nears completion.</summary>
    public void DrawSelection(int x, int y, int z, float breakProgress, bool showProgress)
    {
        var progress = showProgress ? MathHelper.Clamp(breakProgress, 0f, 1f) : 0f;
        var color = Color.Lerp(Color.White, new Color(220, 40, 40), progress);

        var edges = MeshGeometry.BoxEdges;
        var corners = MeshGeometry.UnitCorners;
        var edgeCount = edges.GetLength(0);
        var vertices = new VertexPositionColor[edgeCount * 2];
        var min = new Vector3(x - 0.005f, y - 0.005f, z - 0.005f);
        var size = new Vector3(1.01f, 1.01f, 1.01f);

        for (var i = 0; i < edgeCount; i++)
        {
            vertices[i * 2] = new VertexPositionColor(min + corners[edges[i, 0]] * size, color);
            vertices[i * 2 + 1] = new VertexPositionColor(min + corners[edges[i, 1]] * size, color);
        }

        _colorEffect.World = Matrix.Identity;

        foreach (var pass in _colorEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawUserPrimitives(PrimitiveType.LineList, vertices, 0, edgeCount);
        }
    }

    /// <summary>
    /// Blend the crack texture over the block being broken. Uses multiplicative
    /// blending with a depth bias so the overlay sticks to the block face
    /// without z-fighting.
    /// </summary>
    public void DrawCrack(int x, int y, int z, float breakProgress)
    {
        var stage = Math.Clamp((int)(breakProgress * 9.99f), 0, CrackStages);

        if (stage != _crackStage)
        {
            _crackStage = stage;
            RebuildCrackMesh(stage);
        }

        if (_crackVertices is null || _crackIndices is null || _crackIndexCount == 0)
        {
            return;
        }

        var previousBlend = _device.BlendState;
        var previousRasterizer = _device.RasterizerState;
        var previousDepth = _device.DepthStencilState;

        _device.BlendState = new BlendState
        {
            ColorSourceBlend = Blend.DestinationColor,
            ColorDestinationBlend = Blend.SourceColor,
            AlphaSourceBlend = Blend.DestinationAlpha,
            AlphaDestinationBlend = Blend.SourceAlpha,
        };
        _device.RasterizerState = new RasterizerState
        {
            DepthBias = -1,
            SlopeScaleDepthBias = -1,
            CullMode = CullMode.CullCounterClockwiseFace,
        };
        _device.DepthStencilState = DepthStencilState.DepthRead;

        _texturedEffect.Texture = _atlas;
        _texturedEffect.World = Matrix.CreateTranslation(x, y, z);
        _texturedEffect.CurrentTechnique.Passes[0].Apply();

        _device.SetVertexBuffer(_crackVertices);
        _device.Indices = _crackIndices;
        _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _crackIndexCount / 3);

        _device.BlendState = previousBlend;
        _device.RasterizerState = previousRasterizer;
        _device.DepthStencilState = previousDepth;
    }

    public void Dispose()
    {
        _crackVertices?.Dispose();
        _crackIndices?.Dispose();
        _crackVertices = null;
        _crackIndices = null;
        _crackIndexCount = 0;
    }

    /// <summary>Build the six textured faces of a unit cube for one crack stage.</summary>
    private void RebuildCrackMesh(int stage)
    {
        _crackVertices?.Dispose();
        _crackIndices?.Dispose();
        _crackVertices = null;
        _crackIndices = null;
        _crackIndexCount = 0;

        var uv = BlockAtlas.GetCrackUvRect(stage);
        var vertices = new List<VertexPositionColorTexture>();
        var indices = new List<int>();

        void AddFace(Vector3[] corners, Vector2[] pattern)
        {
            var start = vertices.Count;

            for (var i = 0; i < 4; i++)
            {
                vertices.Add(new VertexPositionColorTexture(
                    corners[i],
                    Color.White,
                    new Vector2(
                        MathHelper.Lerp(uv.X, uv.Z, pattern[i].X),
                        MathHelper.Lerp(uv.Y, uv.W, pattern[i].Y))));
            }

            indices.Add(start);
            indices.Add(start + 1);
            indices.Add(start + 2);
            indices.Add(start);
            indices.Add(start + 2);
            indices.Add(start + 3);
        }

        var horizontalUv = new[]
        {
            new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1),
        };
        var sideUv = new[]
        {
            new Vector2(0, 1), new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1),
        };

        AddFace(MeshGeometry.TopCorners, horizontalUv);
        AddFace(MeshGeometry.BottomCorners, horizontalUv);
        AddFace(MeshGeometry.NorthCorners, sideUv);
        AddFace(MeshGeometry.SouthCorners, sideUv);
        AddFace(MeshGeometry.WestCorners, sideUv);
        AddFace(MeshGeometry.EastCorners, sideUv);

        _crackVertices = new VertexBuffer(
            _device,
            typeof(VertexPositionColorTexture),
            vertices.Count,
            BufferUsage.WriteOnly);
        _crackVertices.SetData(vertices.ToArray());

        _crackIndices = new IndexBuffer(
            _device,
            IndexElementSize.SixteenBits,
            indices.Count,
            BufferUsage.WriteOnly);
        _crackIndices.SetData(indices.Select(index => (short)index).ToArray());

        _crackIndexCount = indices.Count;
    }
}
