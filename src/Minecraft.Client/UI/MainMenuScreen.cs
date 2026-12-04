using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Minecraft.Client.UI;

/// <summary>What the main menu did this frame, if anything.</summary>
public enum MainMenuAction
{
    None,
    PlayCreative,
    PlaySurvival,
    Quit,
}

/// <summary>Title screen: pick a game mode or quit.</summary>
public sealed class MainMenuScreen
{
    private const int OptionCount = 3;

    private int _selectedIndex;

    public MainMenuAction Update(KeyboardState keyboard, KeyboardState previousKeyboard)
    {
        if (Pressed(keyboard, previousKeyboard, Keys.Up))
        {
            _selectedIndex = Math.Max(0, _selectedIndex - 1);
        }

        if (Pressed(keyboard, previousKeyboard, Keys.Down))
        {
            _selectedIndex = Math.Min(OptionCount - 1, _selectedIndex + 1);
        }

        if (!Pressed(keyboard, previousKeyboard, Keys.Enter))
        {
            return MainMenuAction.None;
        }

        return _selectedIndex switch
        {
            0 => MainMenuAction.PlayCreative,
            1 => MainMenuAction.PlaySurvival,
            _ => MainMenuAction.Quit,
        };
    }

    public void Draw(SpriteBatch spriteBatch, SpriteFont font, Viewport viewport)
    {
        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

        var title = "Minecraft";
        var titleSize = font.MeasureString(title) * 4f;
        spriteBatch.DrawString(
            font,
            title,
            new Vector2((viewport.Width - titleSize.X) / 2f, viewport.Height * 0.18f),
            Color.White,
            0f,
            Vector2.Zero,
            4f,
            SpriteEffects.None,
            0f);

        var options = new[] { "Play Creative", "Play Survival", "Quit" };

        for (var i = 0; i < options.Length; i++)
        {
            var color = i == _selectedIndex ? Color.Yellow : Color.White;
            var size = font.MeasureString(options[i]);
            var position = new Vector2(
                (viewport.Width - size.X) / 2f,
                viewport.Height * 0.45f + i * 44f);

            spriteBatch.DrawString(font, options[i], position + Vector2.One, Color.Black);
            spriteBatch.DrawString(font, options[i], position, color);
        }

        DrawHint(spriteBatch, font, viewport, "Up/Down select   Enter confirm");

        spriteBatch.End();
    }

    private static void DrawHint(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Viewport viewport,
        string hint)
    {
        var size = font.MeasureString(hint);
        spriteBatch.DrawString(
            font,
            hint,
            new Vector2((viewport.Width - size.X) / 2f, viewport.Height * 0.85f),
            Color.Gray);
    }

    private static bool Pressed(KeyboardState keyboard, KeyboardState previous, Keys key) =>
        keyboard.IsKeyDown(key) && !previous.IsKeyDown(key);
}
