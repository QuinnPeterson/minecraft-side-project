using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Shared box/line geometry helpers: unit-cube corner tables, shaded box
/// builders, and the small math helpers used by player models.
/// </summary>
public static class MeshGeometry
{
    public static readonly Vector3[] TopCorners =
    {
        new(0, 1, 0), new(0, 1, 1), new(1, 1, 1), new(1, 1, 0),
    };

    public static readonly Vector3[] BottomCorners =
    {
        new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1),
    };

    public static readonly Vector3[] NorthCorners =
    {
        new(0, 0, 0), new(0, 1, 0), new(1, 1, 0), new(1, 0, 0),
    };

    public static readonly Vector3[] SouthCorners =
    {
        new(1, 0, 1), new(1, 1, 1), new(0, 1, 1), new(0, 0, 1),
    };

    public static readonly Vector3[] WestCorners =
    {
        new(0, 0, 1), new(0, 1, 1), new(0, 1, 0), new(0, 0, 0),
    };

    public static readonly Vector3[] EastCorners =
    {
        new(1, 0, 0), new(1, 1, 0), new(1, 1, 1), new(1, 0, 1),
    };

    public static readonly Vector3[] UnitCorners =
    {
        new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1),
        new(0, 1, 0), new(1, 1, 0), new(1, 1, 1), new(0, 1, 1),
    };

    public static readonly int[,] BoxEdges =
    {
        { 0, 1 }, { 1, 2 }, { 2, 3 }, { 3, 0 },
        { 4, 5 }, { 5, 6 }, { 6, 7 }, { 7, 4 },
        { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 },
    };

    /// <summary>Appends one shaded unit cube scaled by <paramref name="size"/>.</summary>
    public static void AddBox(
        List<VertexPositionColor> vertices,
        List<int> indices,
        Vector3 origin,
        Vector3 min,
        Vector3 size,
        Color color)
    {
        var boxMin = origin + min;

        AddBoxFace(vertices, indices, boxMin, size, TopCorners, Shade(color, 1f));
        AddBoxFace(vertices, indices, boxMin, size, BottomCorners, Shade(color, 0.45f));
        AddBoxFace(vertices, indices, boxMin, size, NorthCorners, Shade(color, 0.7f));
        AddBoxFace(vertices, indices, boxMin, size, SouthCorners, Shade(color, 0.8f));
        AddBoxFace(vertices, indices, boxMin, size, WestCorners, Shade(color, 0.6f));
        AddBoxFace(vertices, indices, boxMin, size, EastCorners, Shade(color, 0.65f));
    }

    public static void AddBoxFace(
        List<VertexPositionColor> vertices,
        List<int> indices,
        Vector3 boxMin,
        Vector3 size,
        Vector3[] corners,
        Color color)
    {
        var start = vertices.Count;

        foreach (var corner in corners)
        {
            vertices.Add(new VertexPositionColor(boxMin + corner * size, color));
        }

        indices.Add(start);
        indices.Add(start + 1);
        indices.Add(start + 2);
        indices.Add(start);
        indices.Add(start + 2);
        indices.Add(start + 3);
    }

    public static Color Shade(Color color, float factor) =>
        new(
            (int)(color.R * factor),
            (int)(color.G * factor),
            (int)(color.B * factor),
            color.A);

    /// <summary>Deterministic colour derived from a username.</summary>
    public static Color PlayerColor(string username)
    {
        var hash = username.GetHashCode();
        var hue = Math.Abs(hash % 360) * MathF.PI / 180f;
        var red = (int)(MathF.Abs(MathF.Sin(hue)) * 200);
        var blue = (int)(MathF.Abs(MathF.Cos(hue)) * 200);
        return new Color(red, 90, blue);
    }

    public static float YawFromDirection(Vector3 direction) =>
        MathF.Atan2(-direction.X, -direction.Z);

    public static float LerpAngle(float from, float to, float t) =>
        from + MathHelper.WrapAngle(to - from) * t;
}
