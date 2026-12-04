using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Shared.Blocks;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Layout and procedural generation for the block texture atlas.
///
/// The atlas is generated at runtime so the project stays asset-free. Each
/// tile is a 16x16 pixel-art pattern in the spirit of the beta textures.
/// </summary>
public static class BlockAtlas
{
    public const int TileSize = 16;
    public const int Columns = 16;
    public const int Rows = 16;
    public const int Width = TileSize * Columns;
    public const int Height = TileSize * Rows;

    public static Rectangle GetSourceRect(BlockTexture tile)
    {
        var index = (int)tile;
        return new Rectangle(
            index % Columns * TileSize,
            index / Columns * TileSize,
            TileSize,
            TileSize);
    }

    public static Vector4 GetUvRect(BlockTexture tile)
    {
        var index = (int)tile;
        var x = index % Columns * TileSize;
        var y = index / Columns * TileSize;

        // Half-texel inset keeps point sampling away from the neighboring tile.
        const float inset = 0.5f;

        return new Vector4(
            (x + inset) / Width,
            (y + inset) / Height,
            (x + TileSize - inset) / Width,
            (y + TileSize - inset) / Height);
    }

    public static Texture2D CreateTexture(GraphicsDevice device)
    {
        var pixels = new Color[Width * Height];
        var tiles = Enum.GetValues<BlockTexture>();

        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = Color.Transparent;
        }

        foreach (var tile in tiles)
        {
            AtlasPainter.DrawTile(pixels, tile);
        }

        AtlasPainter.DrawCrackTiles(pixels);

        var texture = new Texture2D(device, Width, Height, false, SurfaceFormat.Color);
        texture.SetData(pixels);
        return texture;
    }

    public static void UpdateWaterAnimation(Texture2D atlas, float time)
    {
        var rect = GetSourceRect(BlockTexture.Water);
        var pixels = new Color[TileSize * TileSize];

        for (var y = 0; y < TileSize; y++)
        {
            for (var x = 0; x < TileSize; x++)
            {
                var wave = (int)(MathF.Sin((x + y * 0.6f + time * 2f) * 0.8f) * 12f);
                pixels[y * TileSize + x] = new Color(44 + wave, 94 + wave, 196 + wave);
            }
        }

        atlas.SetData(0, rect, pixels, 0, pixels.Length);
    }

    public static void UpdateFireAnimation(Texture2D atlas, float time)
    {
        var rect = GetSourceRect(BlockTexture.Fire);
        var pixels = new Color[TileSize * TileSize];

        for (var y = 0; y < TileSize; y++)
        {
            for (var x = 0; x < TileSize; x++)
            {
                var flicker = MathF.Sin(time * 10f + x * 0.7f + y * 0.4f) * 0.5f + 0.5f;
                var n = AtlasPainter.Rand(x, y, (int)(time * 6f) % 97 + 700);
                var flame = y > 1 && n > 0.2f + (1f - y / 15f) * 0.25f;
                if (!flame)
                {
                    pixels[y * TileSize + x] = Color.Transparent;
                    continue;
                }

                var t = y / 15f;
                pixels[y * TileSize + x] = new Color(
                    (byte)255,
                    (byte)Math.Clamp(220 - t * 170 + flicker * 30, 40, 255),
                    (byte)Math.Clamp(60 - t * 50, 0, 120),
                    (byte)(220 - t * 40));
            }
        }

        atlas.SetData(0, rect, pixels, 0, pixels.Length);
    }

    public static void UpdatePortalAnimation(Texture2D atlas, float time)
    {
        var rect = GetSourceRect(BlockTexture.Portal);
        var pixels = new Color[TileSize * TileSize];

        for (var y = 0; y < TileSize; y++)
        {
            for (var x = 0; x < TileSize; x++)
            {
                var swirl = (MathF.Sin(x * 0.5f + time * 2.2f) + MathF.Cos(y * 0.7f - time * 1.7f)) * 0.25f + 0.5f;
                var n = AtlasPainter.Rand(x, y, 1900) * 0.2f;
                var v = Math.Clamp(swirl + n, 0f, 1f);
                pixels[y * TileSize + x] = new Color(
                    (byte)(80 + v * 90),
                    (byte)(20 + v * 50),
                    (byte)(150 + v * 90),
                    (byte)(170 + v * 70));
            }
        }

        atlas.SetData(0, rect, pixels, 0, pixels.Length);
    }

    public static Rectangle GetCrackSourceRect(int stage)
    {
        stage = Math.Clamp(stage, 0, 9);
        return new Rectangle(stage * TileSize, 15 * TileSize, TileSize, TileSize);
    }

    public static Vector4 GetCrackUvRect(int stage)
    {
        var rect = GetCrackSourceRect(stage);
        const float inset = 0.5f;
        return new Vector4(
            (rect.X + inset) / Width,
            (rect.Y + inset) / Height,
            (rect.X + TileSize - inset) / Width,
            (rect.Y + TileSize - inset) / Height);
    }
}
