using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Client.Entities;
using Minecraft.Client.Worlds;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Entities;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Draws the box-built models for every entity the server tracks: item
/// drops, falling blocks, and the mob roster. Entities are shaded by the
/// block light where they stand, and flash red while hurt.
/// </summary>
public sealed class EntityRenderer
{
    private readonly GraphicsDevice _device;
    private readonly BasicEffect _colorEffect;
    private readonly ClientWorldState _worldState;

    public EntityRenderer(GraphicsDevice device, BasicEffect colorEffect, ClientWorldState worldState)
    {
        _device = device;
        _colorEffect = colorEffect;
        _worldState = worldState;
    }

    public void Draw(IReadOnlyList<ClientEntity> entities)
    {
        foreach (var entity in entities)
        {
            DrawOne(entity);
        }
    }

    private void DrawOne(ClientEntity entity)
    {
        var position = entity.Position;
        var lightFactor = LightFactorAt(position);

        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();

        void AddBox(Vector3 min, Vector3 size, Color color, Matrix local) =>
            AddShadedBox(vertices, indices, position, min, size, color, local, lightFactor);

        DrawModel(entity, AddBox);

        if (vertices.Count > 0)
        {
            DrawTriangles(vertices, indices);
        }

        if (entity.HurtTimer > 0)
        {
            DrawHurtFlash(entity);
        }
    }

    /// <summary>
    /// Build the per-type box layout. Each mob is a handful of shaded boxes;
    /// heads and heads-on-bodies rotate by the entity's yaw.
    /// </summary>
    private static void DrawModel(ClientEntity entity, Action<Vector3, Vector3, Color, Matrix> addBox)
    {
        var headYaw = Matrix.CreateRotationY(entity.HeadYaw);
        var identity = Matrix.Identity;

        // Offsets are relative to the entity's feet position, which the
        // caller supplies as the box origin.
        switch (entity.Type)
        {
            case EntityType.Pig:
                addBox(new Vector3(-0.45f, 0.4f, -0.3f), new Vector3(0.9f, 0.5f, 0.6f), new Color(240, 150, 150), identity);
                addBox(new Vector3(-0.75f, 0.5f, -0.25f), new Vector3(0.35f, 0.35f, 0.5f), new Color(240, 150, 150), headYaw);
                AddLegs(addBox, new Vector3(-0.35f, 0f, -0.2f), new Vector3(0.2f, 0f, -0.2f), new Vector3(0.15f, 0.4f, 0.15f), new Color(230, 140, 140));
                AddLegs(addBox, new Vector3(-0.35f, 0f, 0.05f), new Vector3(0.2f, 0f, 0.05f), new Vector3(0.15f, 0.4f, 0.15f), new Color(230, 140, 140));
                break;

            case EntityType.Sheep:
                addBox(new Vector3(-0.5f, 0.5f, -0.4f), new Vector3(1.0f, 0.7f, 0.8f), new Color(240, 240, 235), identity);
                addBox(new Vector3(-0.8f, 0.5f, -0.25f), new Vector3(0.3f, 0.35f, 0.5f), new Color(180, 180, 170), headYaw);
                AddLegs(addBox, new Vector3(-0.4f, 0f, -0.25f), new Vector3(0.28f, 0f, -0.25f), new Vector3(0.12f, 0.5f, 0.12f), new Color(80, 80, 70));
                AddLegs(addBox, new Vector3(-0.4f, 0f, 0.13f), new Vector3(0.28f, 0f, 0.13f), new Vector3(0.12f, 0.5f, 0.12f), new Color(80, 80, 70));
                break;

            case EntityType.Cow:
                addBox(new Vector3(-0.5f, 0.5f, -0.4f), new Vector3(1.0f, 0.6f, 0.8f), new Color(120, 80, 50), identity);
                addBox(new Vector3(-0.8f, 0.5f, -0.25f), new Vector3(0.3f, 0.35f, 0.5f), new Color(120, 80, 50), headYaw);
                AddLegs(addBox, new Vector3(-0.4f, 0f, -0.25f), new Vector3(0.28f, 0f, -0.25f), new Vector3(0.12f, 0.5f, 0.12f), new Color(80, 60, 40));
                AddLegs(addBox, new Vector3(-0.4f, 0f, 0.13f), new Vector3(0.28f, 0f, 0.13f), new Vector3(0.12f, 0.5f, 0.12f), new Color(80, 60, 40));
                break;

            case EntityType.Ghast:
                addBox(new Vector3(-1.2f, 1.2f, -1.2f), new Vector3(2.4f, 2.4f, 2.4f), new Color(235, 235, 235), identity);
                addBox(new Vector3(-0.35f, 0.4f, -0.35f), new Vector3(0.2f, 0.8f, 0.2f), new Color(220, 220, 220), identity);
                addBox(new Vector3(0.15f, 0.2f, -0.35f), new Vector3(0.2f, 1.0f, 0.2f), new Color(220, 220, 220), identity);
                addBox(new Vector3(-0.35f, 0.3f, 0.15f), new Vector3(0.2f, 0.9f, 0.2f), new Color(220, 220, 220), identity);
                addBox(new Vector3(0.15f, 0.5f, 0.15f), new Vector3(0.2f, 0.7f, 0.2f), new Color(220, 220, 220), identity);
                break;

            case EntityType.Pigman:
                addBox(new Vector3(-0.25f, 0.75f, -0.15f), new Vector3(0.5f, 0.75f, 0.3f), new Color(150, 110, 90), identity);
                addBox(new Vector3(-0.2f, 1.5f, -0.2f), new Vector3(0.4f, 0.4f, 0.4f), new Color(180, 130, 110), headYaw);
                addBox(new Vector3(-0.45f, 0.8f, -0.1f), new Vector3(0.2f, 0.7f, 0.2f), new Color(140, 100, 80), identity);
                addBox(new Vector3(0.25f, 0.8f, -0.1f), new Vector3(0.2f, 0.7f, 0.2f), new Color(140, 100, 80), identity);
                addBox(new Vector3(-0.2f, 0f, -0.1f), new Vector3(0.18f, 0.75f, 0.2f), new Color(110, 80, 70), identity);
                addBox(new Vector3(0.02f, 0f, -0.1f), new Vector3(0.18f, 0.75f, 0.2f), new Color(110, 80, 70), identity);
                break;

            case EntityType.FallingBlock:
                addBox(
                    new Vector3(-0.5f, -0.5f, -0.5f),
                    new Vector3(1f, 1f, 1f),
                    BlockTint((BlockId)entity.Data),
                    identity);
                break;

            default: // Item drop.
                addBox(new Vector3(-0.15f, 0f, -0.15f), new Vector3(0.3f, 0.3f, 0.3f), Color.White, identity);
                break;
        }
    }

    private static void AddLegs(
        Action<Vector3, Vector3, Color, Matrix> addBox,
        Vector3 frontLeft,
        Vector3 frontRight,
        Vector3 size,
        Color color)
    {
        addBox(frontLeft, size, color, Matrix.Identity);
        addBox(frontRight, size, color, Matrix.Identity);
    }

    private static Color BlockTint(BlockId blockId)
    {
        var tint = BlockRegistry.TryGet(blockId, out var definition) ? definition.Tint : 0xFFFFFFu;

        return new Color(
            (int)((tint >> 16) & 0xFF),
            (int)((tint >> 8) & 0xFF),
            (int)(tint & 0xFF));
    }

    /// <summary>Entities pick up the light of the block they stand in.</summary>
    private float LightFactorAt(Vector3 position)
    {
        var world = _worldState.World;
        var x = (int)MathF.Floor(position.X);
        var y = (int)MathF.Floor(position.Y + 0.5f);
        var z = (int)MathF.Floor(position.Z);

        var light = world.InBounds(x, y, z) ? world.GetLight(x, y, z) : (byte)15;
        return 0.35f + 0.65f * (light / 15f);
    }

    /// <summary>
    /// Append one axis-aligned box as 12 triangles, lit per corner: top faces
    /// catch full light, bottom and side faces fall back toward 0.72.
    /// </summary>
    private static void AddShadedBox(
        List<VertexPositionColor> vertices,
        List<int> indices,
        Vector3 origin,
        Vector3 min,
        Vector3 size,
        Color color,
        Matrix local,
        float lightFactor)
    {
        var boxMin = origin + min;
        var start = vertices.Count;

        var corners = new[]
        {
            new Vector3(0, 0, 0), new Vector3(size.X, 0, 0),
            new Vector3(size.X, 0, size.Z), new Vector3(0, 0, size.Z),
            new Vector3(0, size.Y, 0), new Vector3(size.X, size.Y, 0),
            new Vector3(size.X, size.Y, size.Z), new Vector3(0, size.Y, size.Z),
        };

        for (var i = 0; i < corners.Length; i++)
        {
            var corner = Vector3.Transform(boxMin + corners[i], local);
            var shade = (i >= 4 ? 1f : 0.72f) * lightFactor;

            vertices.Add(new VertexPositionColor(corner, new Color(
                (byte)(color.R * shade),
                (byte)(color.G * shade),
                (byte)(color.B * shade),
                color.A)));
        }

        ReadOnlySpan<int> triangles = stackalloc int[]
        {
            0, 1, 2, 0, 2, 3,
            4, 6, 5, 4, 7, 6,
            0, 4, 5, 0, 5, 1,
            2, 6, 7, 2, 7, 3,
            0, 3, 7, 0, 7, 4,
            1, 5, 6, 1, 6, 2,
        };

        foreach (var triangle in triangles)
        {
            indices.Add(start + triangle);
        }
    }

    private void DrawTriangles(List<VertexPositionColor> vertices, List<int> indices)
    {
        _colorEffect.World = Matrix.Identity;

        foreach (var pass in _colorEffect.CurrentTechnique.Passes)
        {
            pass.Apply();

            _device.DrawUserIndexedPrimitives(
                PrimitiveType.TriangleList,
                vertices.ToArray(), 0, vertices.Count,
                indices.ToArray(), 0, indices.Count / 3);
        }
    }

    /// <summary>Red wireframe box sized to the entity, drawn while hurt.</summary>
    private void DrawHurtFlash(ClientEntity entity)
    {
        var (min, size) = HurtBox(entity);
        var edges = MeshGeometry.BoxEdges;
        var corners = MeshGeometry.UnitCorners;
        var lineCount = edges.GetLength(0);
        var lines = new VertexPositionColor[lineCount * 2];

        for (var i = 0; i < lineCount; i++)
        {
            lines[i * 2] = new VertexPositionColor(min + corners[edges[i, 0]] * size, new Color(255, 60, 60));
            lines[i * 2 + 1] = new VertexPositionColor(min + corners[edges[i, 1]] * size, new Color(255, 60, 60));
        }

        _colorEffect.World = Matrix.Identity;

        foreach (var pass in _colorEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawUserPrimitives(PrimitiveType.LineList, lines, 0, lineCount);
        }
    }

    private static (Vector3 Min, Vector3 Size) HurtBox(ClientEntity entity)
    {
        var position = entity.Position;

        return entity.Type switch
        {
            EntityType.Ghast => (
                new Vector3(position.X - 1.3f, position.Y + 0.2f, position.Z - 1.3f),
                new Vector3(2.6f, 3.4f, 2.6f)),

            EntityType.Item => (
                new Vector3(position.X - 0.2f, position.Y, position.Z - 0.2f),
                new Vector3(0.4f, 0.4f, 0.4f)),

            EntityType.FallingBlock => (
                new Vector3(position.X - 0.5f, position.Y - 0.5f, position.Z - 0.5f),
                new Vector3(1f, 1f, 1f)),

            _ => (
                new Vector3(position.X - 0.6f, position.Y, position.Z - 0.5f),
                new Vector3(1.2f, 1.2f, 1.0f)),
        };
    }
}
