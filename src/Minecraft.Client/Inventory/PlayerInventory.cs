using System;
using System.Collections.Generic;
using Minecraft.Shared.Blocks;

namespace Minecraft.Client.Inventory;

/// <summary>
/// The player's nine hotbar slots plus, in survival, per-slot stack counts
/// and the overflow inventory. Creative mode uses the hotbar as a plain
/// palette of block ids with no counts.
/// </summary>
public sealed class PlayerInventory
{
    public PlayerInventory()
    {
        Hotbar = GameConfig.CreateDefaultHotbar();
        HotbarCounts = new int[GameConfig.HotbarSlots];
        Main = new List<InventoryStack>();
    }

    public int[] Hotbar { get; }

    public int[] HotbarCounts { get; }

    public List<InventoryStack> Main { get; }

    public int SelectedSlot { get; private set; }

    public int SelectedItem => Hotbar[SelectedSlot];

    /// <summary>Survival stack count in the selected slot.</summary>
    public int SelectedCount => HotbarCounts[SelectedSlot];

    public void SelectSlot(int index) =>
        SelectedSlot = Math.Clamp(index, 0, GameConfig.HotbarSlots - 1);

    public void SetHotbarSlot(int index, int itemId) => Hotbar[index] = itemId;

    public void SetSelectedSlot(int itemId) => Hotbar[SelectedSlot] = itemId;

    /// <summary>
    /// Decrement the selected survival stack. When it runs out the slot is
    /// cleared so the hotbar shows as empty.
    /// </summary>
    public void ConsumeSelected()
    {
        HotbarCounts[SelectedSlot]--;

        if (HotbarCounts[SelectedSlot] <= 0)
        {
            Hotbar[SelectedSlot] = -1;
            HotbarCounts[SelectedSlot] = 0;
        }
    }

    /// <summary>Give the survival hotbar its starting stacks.</summary>
    public void LoadSurvivalKit()
    {
        Hotbar[0] = (int)BlockId.Dirt;
        HotbarCounts[0] = 64;
        Hotbar[1] = (int)BlockId.Cobblestone;
        HotbarCounts[1] = 64;
        Hotbar[2] = (int)BlockId.WoodenPlanks;
        HotbarCounts[2] = 32;
    }

    /// <summary>
    /// Route a mined or picked-up item into the hotbar, stacking onto an
    /// existing slot when possible and spilling into the main inventory when
    /// every slot is full.
    /// </summary>
    public void Add(int itemId)
    {
        // Buckets are hotbar state rather than inventory stacks.
        if (itemId == GameConfig.ItemEmptyBucket ||
            itemId == GameConfig.ItemWaterBucket ||
            itemId == GameConfig.ItemLavaBucket)
        {
            return;
        }

        if (itemId <= 0)
        {
            // Negative ids are item drops from mob deaths (pork, wool, beef,
            // leather). They are not placeable blocks, so keep them as item
            // stacks in the main inventory.
            if (itemId < 0)
            {
                Main.Add(new InventoryStack(itemId, 1));
            }

            return;
        }

        if (itemId == (int)BlockId.Air)
        {
            return;
        }

        if (TryStackIntoHotbar(itemId, count: 1))
        {
            return;
        }

        var emptySlot = FindEmptyHotbarSlot();

        if (emptySlot >= 0)
        {
            Hotbar[emptySlot] = itemId;
            HotbarCounts[emptySlot] = 1;
            return;
        }

        // Hotbar full: add to main inventory.
        Main.Add(new InventoryStack(itemId, 1));
    }

    /// <summary>
    /// Move a clicked stack onto the selected hotbar slot, swapping the old
    /// contents into the main inventory when the slot was occupied by a
    /// different item. Returns true when a slot was touched.
    /// </summary>
    public bool MoveStackToSelected(int sourceIndex, int blockId, int count)
    {
        if (blockId < 0 || count <= 0)
        {
            return false;
        }

        if (Hotbar[SelectedSlot] == blockId)
        {
            HotbarCounts[SelectedSlot] += count;
        }
        else
        {
            if (Hotbar[SelectedSlot] >= 0 && HotbarCounts[SelectedSlot] > 0)
            {
                Main.Add(new InventoryStack(Hotbar[SelectedSlot], HotbarCounts[SelectedSlot]));
            }

            Hotbar[SelectedSlot] = blockId;
            HotbarCounts[SelectedSlot] = count;
        }

        if (sourceIndex < GameConfig.HotbarSlots)
        {
            Hotbar[sourceIndex] = -1;
            HotbarCounts[sourceIndex] = 0;
        }
        else
        {
            Main.RemoveAt(sourceIndex - GameConfig.HotbarSlots);
        }

        return true;
    }

    /// <summary>Read a stack by hotbar index, or null when the slot is empty.</summary>
    public (int BlockId, int Count)? ReadSlot(int index)
    {
        if (index < GameConfig.HotbarSlots)
        {
            var count = HotbarCounts[index];

            return count > 0 && Hotbar[index] >= 0
                ? (Hotbar[index], count)
                : ((int, int)?)null;
        }

        var stackIndex = index - GameConfig.HotbarSlots;

        return stackIndex >= 0 && stackIndex < Main.Count
            ? (Main[stackIndex].BlockId, Main[stackIndex].Count)
            : ((int, int)?)null;
    }

    private bool TryStackIntoHotbar(int itemId, int count)
    {
        for (var i = 0; i < GameConfig.HotbarSlots; i++)
        {
            if (Hotbar[i] == itemId)
            {
                HotbarCounts[i] += count;
                return true;
            }
        }

        return false;
    }

    private int FindEmptyHotbarSlot()
    {
        for (var i = 0; i < GameConfig.HotbarSlots; i++)
        {
            if (Hotbar[i] < 0 || HotbarCounts[i] <= 0)
            {
                return i;
            }
        }

        return -1;
    }
}
