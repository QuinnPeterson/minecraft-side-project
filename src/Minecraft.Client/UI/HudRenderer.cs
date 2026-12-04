using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Client.Rendering;

namespace Minecraft.Client.UI;

/// <summary>
/// Draws the in-game HUD: crosshair, hearts, hotbar, debug text, toasts,
/// remote player name tags, and the pause / inventory panels.
/// </summary>
public sealed class HudRenderer
{
    private const int HeartSize = 16;
    private const int HeartCount = 10;

    // Name tags sit above the player head. The pivot heights mirror the model
    // in RemotePlayerVisual so labels track the walk bob.
    private const float HeadPivotY = 1.45f;
    private const float PlayerHeadTop = HeadPivotY + 0.5f;
    private const float NameTagHeight = PlayerHeadTop + 0.15f;

    private readonly SpriteBatch _spriteBatch;
    private readonly SpriteFont _font;
    private readonly Texture2D _pixel;
    private readonly Texture2D _atlas;
    private readonly InventoryScreen _inventoryScreen;

    public HudRenderer(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        Texture2D atlas,
        InventoryScreen inventoryScreen)
    {
        _spriteBatch = spriteBatch;
        _font = font;
        _pixel = pixel;
        _atlas = atlas;
        _inventoryScreen = inventoryScreen;
    }

    public void Draw(HudState state)
    {
        _spriteBatch.Begin(
            SpriteSortMode.Deferred,
            BlendState.AlphaBlend,
            SamplerState.PointClamp,
            DepthStencilState.None,
            RasterizerState.CullNone);

        if (state.Underwater)
        {
            _spriteBatch.Draw(
                _pixel,
                new Rectangle(0, 0, state.Viewport.Width, state.Viewport.Height),
                new Color(24, 62, 140, 90));
        }

        DrawNameTags(state);

        if (!state.Paused && !state.InventoryOpen)
        {
            DrawCrosshair(state.Viewport);
        }

        if (state.Mode == GameMode.Survival && state.GameState == GameState.Playing)
        {
            DrawHearts(state);
        }

        DrawHotbar(state);
        DrawDebugText(state);
        DrawHint(state);
        DrawToast(state);

        if (state.InventoryOpen)
        {
            _inventoryScreen.Draw(
                _spriteBatch,
                _font,
                _pixel,
                _atlas,
                state.Viewport,
                state.Inventory,
                state.Mode,
                state.Inventory.SelectedSlot);
        }

        if (state.Paused)
        {
            DrawPause(state);
        }

        _spriteBatch.End();
    }

    /// <summary>One name label per remote player, billboarded above their head.</summary>
    private void DrawNameTags(HudState state)
    {
        foreach (var tag in state.NameTags)
        {
            var anchor = tag.Anchor + new Vector3(0f, NameTagHeight + tag.Bob, 0f);

            if (Vector3.Dot(anchor - state.Eye, state.Forward) <= 0f)
            {
                continue;
            }

            var screen = state.Viewport.Project(anchor, state.Projection, Matrix.Identity, state.View);

            if (screen.Z < 0f || screen.Z > 1f)
            {
                continue;
            }

            var size = _font.MeasureString(tag.Username);
            var x = MathF.Round(MathHelper.Clamp(
                screen.X - size.X * 0.5f,
                0f,
                Math.Max(0f, state.Viewport.Width - size.X)));
            var y = MathF.Round(MathHelper.Clamp(
                screen.Y - size.Y - 8f,
                0f,
                Math.Max(0f, state.Viewport.Height - size.Y)));

            _spriteBatch.Draw(
                _pixel,
                new Rectangle((int)x - 4, (int)y - 2, (int)size.X + 8, (int)size.Y + 4),
                new Color(0, 0, 0, 160));

            UiDrawing.Label(_spriteBatch, _font, tag.Username, new Vector2(x, y));
        }
    }

    private void DrawCrosshair(Viewport viewport)
    {
        var centerX = viewport.Width / 2;
        var centerY = viewport.Height / 2;

        _spriteBatch.Draw(_pixel, new Rectangle(centerX - 10, centerY, 7, 2), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(centerX + 3, centerY, 7, 2), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(centerX, centerY - 10, 2, 7), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(centerX, centerY + 3, 2, 7), Color.White);
    }

    /// <summary>Ten hearts (or half-hearts) above the hotbar.</summary>
    private void DrawHearts(HudState state)
    {
        var startX = 12;
        var y = state.Viewport.Height - GameConfig.HotbarCell - 16 - 28;

        for (var i = 0; i < HeartCount; i++)
        {
            var x = startX + i * (HeartSize + 2);
            var full = state.Health >= (i + 1) * 2;
            var half = state.Health == (i + 1) * 2 - 1;
            var color = full
                ? new Color(220, 40, 40)
                : half
                    ? new Color(220, 120, 120)
                    : new Color(60, 20, 20);

            _spriteBatch.Draw(_pixel, new Rectangle(x, y, HeartSize, HeartSize), color);
            _spriteBatch.Draw(_pixel, new Rectangle(x, y, HeartSize, 2), new Color(0, 0, 0, 160));
        }
    }

    private void DrawHotbar(HudState state)
    {
        var slots = GameConfig.HotbarSlots;
        var totalWidth = slots * GameConfig.HotbarCell + (slots - 1) * 4;
        var startX = (state.Viewport.Width - totalWidth) / 2;
        var y = state.Viewport.Height - GameConfig.HotbarCell - 16;

        for (var i = 0; i < slots; i++)
        {
            var x = startX + i * (GameConfig.HotbarCell + 4);

            _spriteBatch.Draw(
                _pixel,
                new Rectangle(x, y, GameConfig.HotbarCell, GameConfig.HotbarCell),
                new Color(0, 0, 0, 130));
            _spriteBatch.Draw(
                _pixel,
                new Rectangle(x, y, GameConfig.HotbarCell, 2),
                new Color(80, 80, 80, 170));

            InventoryScreen.DrawIcon(
                _spriteBatch,
                _font,
                _pixel,
                _atlas,
                state.Inventory.Hotbar[i],
                new Rectangle(
                    x + 6,
                    y + 6,
                    GameConfig.HotbarCell - 12,
                    GameConfig.HotbarCell - 12));

            if (state.Mode == GameMode.Survival && state.Inventory.HotbarCounts[i] > 0)
            {
                UiDrawing.Count(
                    _spriteBatch,
                    _font,
                    state.Inventory.HotbarCounts[i].ToString(),
                    x,
                    y,
                    GameConfig.HotbarCell,
                    insetX: 4,
                    insetY: 2);
            }

            if (i == state.Inventory.SelectedSlot)
            {
                DrawSelectionBorder(x, y);
            }
        }
    }

    private void DrawSelectionBorder(int x, int y)
    {
        const int border = 3;
        var size = GameConfig.HotbarCell;

        _spriteBatch.Draw(_pixel, new Rectangle(x, y, size, border), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(x, y + size - border, size, border), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(x, y, border, size), Color.White);
        _spriteBatch.Draw(_pixel, new Rectangle(x + size - border, y, border, size), Color.White);
    }

    private void DrawDebugText(HudState state)
    {
        UiDrawing.Label(
            _spriteBatch,
            _font,
            $"FPS: {state.Fps}   XYZ: {state.Position.X:0.0} {state.Position.Y:0.0} {state.Position.Z:0.0}",
            new Vector2(12f, 12f));

        UiDrawing.Label(
            _spriteBatch,
            _font,
            state.Flying ? "Mode: flying" : state.InWater ? "Mode: swimming" : "Mode: walking",
            new Vector2(12f, 36f));

        UiDrawing.Label(
            _spriteBatch,
            _font,
            $"You: {state.Username}",
            new Vector2(12f, 60f));
    }

    private void DrawHint(HudState state)
    {
        const string hint = "WASD move | Space jump | Ctrl sprint | F fly | E inventory | LMB break | RMB place";
        UiDrawing.Label(
            _spriteBatch,
            _font,
            hint,
            new Vector2(12f, state.Viewport.Height - GameConfig.HotbarCell - 34f));
    }

    private void DrawToast(HudState state)
    {
        if (state.ToastTimer <= 0f || string.IsNullOrEmpty(state.Toast) || state.InventoryOpen)
        {
            return;
        }

        var size = _font.MeasureString(state.Toast);
        var x = MathF.Round((state.Viewport.Width - size.X) / 2f);
        var y = state.Viewport.Height - GameConfig.HotbarCell - 64f;

        _spriteBatch.Draw(
            _pixel,
            new Rectangle((int)x - 6, (int)y - 2, (int)size.X + 12, (int)size.Y + 4),
            new Color(0, 0, 0, 140));

        UiDrawing.Label(_spriteBatch, _font, state.Toast, new Vector2(x, y));
    }

    private void DrawPause(HudState state)
    {
        _spriteBatch.Draw(
            _pixel,
            new Rectangle(0, 0, state.Viewport.Width, state.Viewport.Height),
            new Color(0, 0, 0, 150));

        const float titleScale = 3f;
        var title = "PAUSED";
        var titleSize = _font.MeasureString(title) * titleScale;

        _spriteBatch.DrawString(
            _font,
            title,
            new Vector2(
                MathF.Round((state.Viewport.Width - titleSize.X) / 2f),
                MathF.Round((state.Viewport.Height - titleSize.Y) / 2f - 28f)),
            Color.White,
            0f,
            Vector2.Zero,
            titleScale,
            SpriteEffects.None,
            0f);

        var hint = state.Kicked
            ? "You were kicked - press Q to quit"
            : "Esc to resume    |    Q to quit";
        var hintSize = _font.MeasureString(hint);

        UiDrawing.Label(
            _spriteBatch,
            _font,
            hint,
            new Vector2(
                MathF.Round((state.Viewport.Width - hintSize.X) / 2f),
                MathF.Round((state.Viewport.Height - hintSize.Y) / 2f + 24f)));
    }
}
