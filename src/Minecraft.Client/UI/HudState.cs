using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Client.Inventory;

namespace Minecraft.Client.UI;

/// <summary>
/// Everything the HUD needs for one frame. Game1 fills this in just before
/// drawing so <see cref="HudRenderer"/> stays free of game-state fields.
/// </summary>
public sealed class HudState
{
    public required Viewport Viewport { get; init; }

    public required Matrix View { get; init; }

    public required Matrix Projection { get; init; }

    public required Vector3 Forward { get; init; }

    public required Vector3 Eye { get; init; }

    public required PlayerInventory Inventory { get; init; }

    public required GameMode Mode { get; init; }

    public required GameState GameState { get; init; }

    public required bool Paused { get; init; }

    public required bool InventoryOpen { get; init; }

    public required bool Kicked { get; init; }

    public required bool Flying { get; init; }

    public required bool InWater { get; init; }

    public required bool Underwater { get; init; }

    /// <summary>Survival health in half-hearts, 0..20.</summary>
    public required int Health { get; init; }

    public required int Fps { get; init; }

    public required Vector3 Position { get; init; }

    public required string Username { get; init; }

    public required string Toast { get; init; }

    public required float ToastTimer { get; init; }

    /// <summary>Remote players currently in this dimension, for name tags.</summary>
    public required IReadOnlyList<RemotePlayerLabel> NameTags { get; init; }
}

/// <summary>A remote player's name anchor projected during the HUD pass.</summary>
public readonly record struct RemotePlayerLabel(string Username, Vector3 Anchor, float Bob);
