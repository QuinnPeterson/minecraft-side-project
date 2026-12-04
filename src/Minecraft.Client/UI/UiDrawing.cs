using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Minecraft.Client.UI;

/// <summary>Shared 2D drawing helpers for text and panel chrome.</summary>
public static class UiDrawing
{
    /// <summary>White text with a one-pixel black drop shadow.</summary>
    public static void Label(SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position)
    {
        var rounded = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));
        spriteBatch.DrawString(font, text, rounded + Vector2.One, Color.Black);
        spriteBatch.DrawString(font, text, rounded, Color.White);
    }

    /// <summary>Two-pixel outline around an inventory or pause panel.</summary>
    public static void PanelBorder(SpriteBatch spriteBatch, Texture2D pixel, Rectangle panel, Color color)
    {
        const int width = 2;

        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Y, panel.Width, width), color);
        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Bottom - width, panel.Width, width), color);
        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Y, width, panel.Height), color);
        spriteBatch.Draw(pixel, new Rectangle(panel.Right - width, panel.Y, width, panel.Height), color);
    }

    /// <summary>A solid letter tile used for bucket and flint-and-steel icons.</summary>
    public static void TextIcon(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        string label,
        Rectangle destination,
        Color color)
    {
        spriteBatch.Draw(pixel, destination, color);

        var size = font.MeasureString(label);
        var position = new Vector2(
            destination.X + (destination.Width - size.X) / 2f,
            destination.Y + (destination.Height - size.Y) / 2f);

        spriteBatch.DrawString(font, label, position + Vector2.One, Color.Black);
        spriteBatch.DrawString(font, label, position, Color.White);
    }

    /// <summary>Stack count in the bottom-right corner of an inventory cell.</summary>
    public static void Count(
        SpriteBatch spriteBatch,
        SpriteFont font,
        string text,
        int x,
        int y,
        int cellSize,
        int insetX,
        int insetY)
    {
        var size = font.MeasureString(text);
        var position = new Vector2(x + cellSize - size.X - insetX, y + cellSize - size.Y - insetY);

        spriteBatch.DrawString(font, text, position + Vector2.One, Color.Black);
        spriteBatch.DrawString(font, text, position, Color.White);
    }
}
