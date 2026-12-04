using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Minecraft.Client.UI;

/// <summary>Result of the world-create form for this frame.</summary>
public enum WorldCreateAction
{
    None,
    Create,
    Back,
}

/// <summary>
/// World creation form: name, seed, and game mode, typed with the keyboard.
/// </summary>
public sealed class WorldCreateScreen
{
    private const int FieldCount = 3;

    private int _selectedField;

    public string WorldName { get; private set; } = "New World";

    public string WorldSeed { get; private set; } = string.Empty;

    public GameMode Mode { get; private set; } = GameMode.Creative;

    /// <summary>Re-entering the form keeps the last edited field selected.</summary>
    public void Reset(GameMode mode) => Mode = mode;

    public WorldCreateAction Update(KeyboardState keyboard, KeyboardState previousKeyboard)
    {
        if (Pressed(keyboard, previousKeyboard, Keys.Tab))
        {
            _selectedField = (_selectedField + 1) % FieldCount;
        }

        if (Pressed(keyboard, previousKeyboard, Keys.Back))
        {
            TrimSelectedField();
        }

        if (_selectedField == 2)
        {
            if (Pressed(keyboard, previousKeyboard, Keys.Left))
            {
                Mode = GameMode.Creative;
            }

            if (Pressed(keyboard, previousKeyboard, Keys.Right))
            {
                Mode = GameMode.Survival;
            }
        }
        else
        {
            AppendPressedCharacters(keyboard, previousKeyboard);
        }

        if (Pressed(keyboard, previousKeyboard, Keys.Enter))
        {
            return WorldCreateAction.Create;
        }

        return Pressed(keyboard, previousKeyboard, Keys.Escape)
            ? WorldCreateAction.Back
            : WorldCreateAction.None;
    }

    public void Draw(SpriteBatch spriteBatch, SpriteFont font, Viewport viewport)
    {
        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);

        DrawTitle(
            spriteBatch,
            font,
            "Create World",
            new Vector2(viewport.Width / 2f - 60f, viewport.Height * 0.15f));

        var fields = new[]
        {
            "Name: " + WorldName,
            "Seed: " + WorldSeed,
            "Mode: " + Mode,
        };

        for (var i = 0; i < fields.Length; i++)
        {
            var color = i == _selectedField ? Color.Yellow : Color.White;
            var position = new Vector2(viewport.Width * 0.25f, viewport.Height * 0.35f + i * 48f);

            spriteBatch.DrawString(font, fields[i], position + Vector2.One, Color.Black);
            spriteBatch.DrawString(font, fields[i], position, color);
        }

        var hint = "Tab: next field   Enter: create   Esc: back";
        var hintSize = font.MeasureString(hint);
        spriteBatch.DrawString(
            font,
            hint,
            new Vector2((viewport.Width - hintSize.X) / 2f, viewport.Height * 0.85f),
            Color.Gray);

        spriteBatch.End();
    }

    private static void DrawTitle(
        SpriteBatch spriteBatch,
        SpriteFont font,
        string text,
        Vector2 position)
    {
        var rounded = new Vector2(MathF.Round(position.X), MathF.Round(position.Y));
        spriteBatch.DrawString(font, text, rounded + Vector2.One, Color.Black);
        spriteBatch.DrawString(font, text, rounded, Color.White);
    }

    /// <summary>Type letters, digits, and spaces into the name or seed field.</summary>
    private void AppendPressedCharacters(KeyboardState keyboard, KeyboardState previousKeyboard)
    {
        foreach (var key in keyboard.GetPressedKeys())
        {
            if (previousKeyboard.IsKeyDown(key))
            {
                continue;
            }

            var character = ToCharacter(key, keyboard.IsKeyDown(Keys.LeftShift) ||
                                            keyboard.IsKeyDown(Keys.RightShift));

            if (character is null)
            {
                continue;
            }

            if (_selectedField == 0)
            {
                WorldName += character;
            }
            else if (_selectedField == 1)
            {
                WorldSeed += character;
            }
        }
    }

    private static char? ToCharacter(Keys key, bool shift)
    {
        if (key >= Keys.A && key <= Keys.Z)
        {
            var letter = (char)('a' + (key - Keys.A));
            return shift ? char.ToUpperInvariant(letter) : letter;
        }

        if (key >= Keys.D0 && key <= Keys.D9)
        {
            return (char)('0' + (key - Keys.D0));
        }

        return key == Keys.Space ? ' ' : null;
    }

    private void TrimSelectedField()
    {
        if (_selectedField == 0 && WorldName.Length > 0)
        {
            WorldName = WorldName[..^1];
        }
        else if (_selectedField == 1 && WorldSeed.Length > 0)
        {
            WorldSeed = WorldSeed[..^1];
        }
    }

    private static bool Pressed(KeyboardState keyboard, KeyboardState previous, Keys key) =>
        keyboard.IsKeyDown(key) && !previous.IsKeyDown(key);
}
