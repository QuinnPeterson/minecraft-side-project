using Microsoft.Xna.Framework;
using Minecraft.Shared.Blocks;

namespace Minecraft.Client;

/// <summary>
/// Tuning constants shared across the client: connection details, camera,
/// hotbar layout, and the item ids that are not real blocks.
/// </summary>
public static class GameConfig
{
    // Connection (see README for firewall notes).
    public const string Host = "127.0.0.1";
    public const int Port = 14241;
    public const string GroupId = "world";

    // Camera and interaction.
    public const float MouseSensitivity = 0.0025f;
    public const float Reach = 6f;
    public const float InterpolationDelay = 0.1f;

    // Hotbar / inventory layout.
    public const int HotbarSlots = 9;
    public const int HotbarCell = 46;
    public const int InventoryColumns = 9;
    public const int InventoryCell = 48;

    // Non-block items carried in the hotbar (negative ids).
    public const int ItemEmptyBucket = -1;
    public const int ItemWaterBucket = -2;
    public const int ItemFlintSteel = -3;
    public const int ItemLavaBucket = -4;

    public static readonly int[] CreativeExtraItems =
    {
        ItemFlintSteel,
        ItemEmptyBucket,
        ItemWaterBucket,
        ItemLavaBucket,
    };

    public static readonly Color UnderwaterColor = new(22, 48, 104);

    /// <summary>The default creative hotbar contents.</summary>
    public static int[] CreateDefaultHotbar() => new int[]
    {
        (int)BlockId.Grass,
        (int)BlockId.Dirt,
        (int)BlockId.Stone,
        (int)BlockId.Cobblestone,
        (int)BlockId.WoodenPlanks,
        (int)BlockId.Wood,
        (int)BlockId.Leaves,
        (int)BlockId.Sand,
        ItemFlintSteel,
    };

    /// <summary>Display name for a hotbar/inventory item id.</summary>
    public static string ItemName(int id)
    {
        if (id == ItemEmptyBucket) return "Empty Bucket";
        if (id == ItemWaterBucket) return "Water Bucket";
        if (id == ItemLavaBucket) return "Lava Bucket";
        if (id == ItemFlintSteel) return "Flint and Steel";

        if (id < 0)
        {
            // Mob drops and other item entities arrive here as negative ids.
            return id switch
            {
                -10 => "Pork",
                -11 => "Wool",
                -12 => "Beef",
                -13 => "Leather",
                -14 => "Ghast Tear",
                -15 => "Gold Nugget",
                _ => $"Item {System.Math.Abs(id)}",
            };
        }

        return BlockRegistry.Get((BlockId)id).Name;
    }
}
