using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Minecraft.Client.Inventory;
using Minecraft.Client.Rendering;
using Minecraft.Shared.Blocks;

namespace Minecraft.Client.UI;

/// <summary>
/// The full-screen inventory: a creative block palette, or in survival the
/// hotbar row plus the overflow stacks. Handles both drawing and the click
/// that moves a stack onto the selected hotbar slot.
/// </summary>
public sealed class InventoryScreen
{
    private const int Padding = 16;
    private const int CreativeHeader = 84;
    private const int SurvivalHeader = 60;

    public void Draw(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        Texture2D atlas,
        Viewport viewport,
        PlayerInventory inventory,
        GameMode mode,
        int selectedSlot)
    {
        spriteBatch.Draw(
            pixel,
            new Rectangle(0, 0, viewport.Width, viewport.Height),
            new Color(0, 0, 0, 140));

        if (mode == GameMode.Survival)
        {
            DrawSurvival(spriteBatch, font, pixel, atlas, viewport, inventory);
            return;
        }

        DrawCreative(spriteBatch, font, pixel, atlas, viewport, inventory, selectedSlot);
    }

    /// <summary>
    /// Apply a left click to the open inventory. Returns true when the click
    /// was consumed and the inventory should close.
    /// </summary>
    public bool HandleClick(
        MouseState mouse,
        MouseState previousMouse,
        Viewport viewport,
        PlayerInventory inventory,
        GameMode mode,
        Action<string> showToast)
    {
        if (mouse.LeftButton != ButtonState.Pressed ||
            previousMouse.LeftButton == ButtonState.Pressed)
        {
            return false;
        }

        return mode == GameMode.Survival
            ? HandleSurvivalClick(mouse, viewport, inventory)
            : HandleCreativeClick(mouse, viewport, inventory, showToast);
    }

    private static void DrawCreative(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        Texture2D atlas,
        Viewport viewport,
        PlayerInventory inventory,
        int selectedSlot)
    {
        var palette = BlockRegistry.CreativePalette;
        var totalCount = palette.Count + GameConfig.CreativeExtraItems.Length;
        var panel = CreativePanel(viewport, totalCount);

        spriteBatch.Draw(pixel, panel, new Color(28, 28, 34, 240));
        UiDrawing.PanelBorder(spriteBatch, pixel, panel, new Color(180, 180, 190));

        UiDrawing.Label(spriteBatch, font, "Inventory", new Vector2(panel.X + Padding, panel.Y + 10f));
        UiDrawing.Label(
            spriteBatch,
            font,
            $"Slot {selectedSlot + 1}  |  Click a block, E or Esc to close",
            new Vector2(panel.X + Padding, panel.Y + 34f));

        for (var i = 0; i < totalCount; i++)
        {
            var column = i % GameConfig.InventoryColumns;
            var row = i / GameConfig.InventoryColumns;
            var x = panel.X + Padding + column * GameConfig.InventoryCell;
            var y = panel.Y + CreativeHeader + row * GameConfig.InventoryCell;

            spriteBatch.Draw(
                pixel,
                new Rectangle(x + 3, y + 3, GameConfig.InventoryCell - 6, GameConfig.InventoryCell - 6),
                new Color(52, 52, 60, 230));

            DrawIcon(
                spriteBatch,
                font,
                pixel,
                atlas,
                ReadPaletteItem(i, palette).ItemId,
                new Rectangle(
                    x + 8,
                    y + 8,
                    GameConfig.InventoryCell - 16,
                    GameConfig.InventoryCell - 16));
        }
    }

    private static void DrawSurvival(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        Texture2D atlas,
        Viewport viewport,
        PlayerInventory inventory)
    {
        var panel = SurvivalPanel(viewport, inventory);

        spriteBatch.Draw(pixel, panel, new Color(28, 28, 34, 240));
        UiDrawing.PanelBorder(spriteBatch, pixel, panel, new Color(180, 180, 190));

        UiDrawing.Label(spriteBatch, font, "Inventory", new Vector2(panel.X + Padding, panel.Y + 10f));
        UiDrawing.Label(
            spriteBatch,
            font,
            "Click a slot to move it to the selected hotbar slot",
            new Vector2(panel.X + Padding, panel.Y + 34f));

        // Hotbar row first, then the overflow stacks.
        for (var i = 0; i < GameConfig.HotbarSlots + inventory.Main.Count; i++)
        {
            var x = panel.X + Padding + (i % GameConfig.InventoryColumns) * GameConfig.InventoryCell;
            var y = panel.Y + SurvivalHeader + (i / GameConfig.InventoryColumns) * GameConfig.InventoryCell;

            spriteBatch.Draw(
                pixel,
                new Rectangle(x + 3, y + 3, GameConfig.InventoryCell - 6, GameConfig.InventoryCell - 6),
                new Color(52, 52, 60, 230));

            var stack = inventory.ReadSlot(i);

            if (stack is null)
            {
                continue;
            }

            var (blockId, count) = stack.Value;

            // The hotbar row only shows slots with a positive stack (ReadSlot
            // already guarantees that). Main-inventory stacks keep their count
            // label even for unknown ids, whose icon simply draws nothing.
            DrawIcon(
                spriteBatch,
                font,
                pixel,
                atlas,
                blockId,
                new Rectangle(
                    x + 8,
                    y + 8,
                    GameConfig.InventoryCell - 16,
                    GameConfig.InventoryCell - 16));

            UiDrawing.Count(
                spriteBatch,
                font,
                count.ToString(),
                x,
                y,
                GameConfig.InventoryCell,
                insetX: 6,
                insetY: 4);
        }
    }

    private static bool HandleCreativeClick(
        MouseState mouse,
        Viewport viewport,
        PlayerInventory inventory,
        Action<string> showToast)
    {
        var palette = BlockRegistry.CreativePalette;
        var totalCount = palette.Count + GameConfig.CreativeExtraItems.Length;
        var panel = CreativePanel(viewport, totalCount);

        var index = SlotAt(mouse, panel, CreativeHeader, GameConfig.InventoryCell, totalCount);

        if (index is null)
        {
            return false;
        }

        var item = ReadPaletteItem(index.Value, palette);
        inventory.SetSelectedSlot(item.ItemId);
        showToast(item.Name);
        return true;
    }

    private static bool HandleSurvivalClick(
        MouseState mouse,
        Viewport viewport,
        PlayerInventory inventory)
    {
        var panel = SurvivalPanel(viewport, inventory);
        var totalSlots = GameConfig.HotbarSlots + inventory.Main.Count;
        var index = SlotAt(mouse, panel, SurvivalHeader, GameConfig.InventoryCell, totalSlots);

        if (index is null)
        {
            return false;
        }

        var stack = inventory.ReadSlot(index.Value);

        if (stack is null)
        {
            return false;
        }

        // Matches the original: negative-id stacks (mob drops) are not moved
        // and the inventory stays open.
        return inventory.MoveStackToSelected(index.Value, stack.Value.BlockId, stack.Value.Count);
    }

    /// <summary>Map a mouse position onto a slot index inside the panel grid.</summary>
    private static int? SlotAt(
        MouseState mouse,
        Rectangle panel,
        int header,
        int cellSize,
        int totalSlots)
    {
        var columns = GameConfig.InventoryColumns;
        var localX = mouse.X - (panel.X + Padding);
        var localY = mouse.Y - (panel.Y + header);

        if (localX < 0 || localY < 0 ||
            localX >= columns * cellSize ||
            localY >= (totalSlots + columns - 1) / columns * cellSize)
        {
            return null;
        }

        var index = localY / cellSize * columns + localX / cellSize;

        return index >= 0 && index < totalSlots ? index : null;
    }

    private static Rectangle CreativePanel(Viewport viewport, int totalCount)
    {
        var rows = (totalCount + GameConfig.InventoryColumns - 1) / GameConfig.InventoryColumns;
        var width = GameConfig.InventoryColumns * GameConfig.InventoryCell + Padding * 2;
        var height = rows * GameConfig.InventoryCell + CreativeHeader;

        return CenterPanel(viewport, width, height);
    }

    private static Rectangle SurvivalPanel(Viewport viewport, PlayerInventory inventory)
    {
        var totalSlots = GameConfig.HotbarSlots + inventory.Main.Count;
        var rows = (totalSlots + GameConfig.InventoryColumns - 1) / GameConfig.InventoryColumns;
        var width = GameConfig.InventoryColumns * GameConfig.InventoryCell + Padding * 2;
        var height = rows * GameConfig.InventoryCell + SurvivalHeader + Padding;

        return CenterPanel(viewport, width, height);
    }

    private static Rectangle CenterPanel(Viewport viewport, int width, int height) =>
        new(
            (viewport.Width - width) / 2,
            (viewport.Height - height) / 2,
            width,
            height);

    private static (int ItemId, string Name) ReadPaletteItem(
        int index,
        IReadOnlyList<BlockDefinition> palette)
    {
        if (index < palette.Count)
        {
            return ((int)palette[index].Id, palette[index].Name);
        }

        var itemId = GameConfig.CreativeExtraItems[index - palette.Count];
        return (itemId, GameConfig.ItemName(itemId));
    }

    /// <summary>Draw a block from the atlas, or a labelled tile for tool items.</summary>
    public static void DrawIcon(
        SpriteBatch spriteBatch,
        SpriteFont font,
        Texture2D pixel,
        Texture2D atlas,
        int itemId,
        Rectangle destination)
    {
        switch (itemId)
        {
            case GameConfig.ItemEmptyBucket:
                UiDrawing.TextIcon(spriteBatch, font, pixel, "B", destination, new Color(180, 180, 190));
                return;
            case GameConfig.ItemWaterBucket:
                UiDrawing.TextIcon(spriteBatch, font, pixel, "W", destination, new Color(63, 118, 228));
                return;
            case GameConfig.ItemLavaBucket:
                UiDrawing.TextIcon(spriteBatch, font, pixel, "L", destination, new Color(226, 112, 25));
                return;
            case GameConfig.ItemFlintSteel:
                UiDrawing.TextIcon(spriteBatch, font, pixel, "F", destination, new Color(210, 120, 40));
                return;
        }

        if (!BlockRegistry.TryGet((BlockId)itemId, out var definition))
        {
            return;
        }

        var tint = definition.Tint;
        var color = new Color(
            (int)((tint >> 16) & 0xFF),
            (int)((tint >> 8) & 0xFF),
            (int)(tint & 0xFF));

        spriteBatch.Draw(atlas, destination, BlockAtlas.GetSourceRect(definition.Top), color);
    }
}
