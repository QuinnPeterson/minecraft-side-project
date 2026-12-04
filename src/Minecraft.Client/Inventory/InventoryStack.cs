namespace Minecraft.Client.Inventory;

/// <summary>One stack in the survival main inventory.</summary>
public sealed class InventoryStack
{
    public InventoryStack(int blockId, int count)
    {
        BlockId = blockId;
        Count = count;
    }

    /// <summary>Block id, or a negative id for non-block item drops.</summary>
    public int BlockId { get; }

    public int Count { get; set; }
}
