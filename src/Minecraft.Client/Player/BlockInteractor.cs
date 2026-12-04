using System;
using System.Linq;
using LetsCreateNetworkGame.OpenGL.Manager;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Minecraft.Client.Entities;
using Minecraft.Client.Inventory;
using Minecraft.Client.Worlds;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Worlds;

namespace Minecraft.Client.Player;

/// <summary>
/// Aiming and block editing: raycasts the block under the crosshair, then
/// turns mouse input into break, place, pick, bucket, and flint-and-steel
/// actions sent to the server.
/// </summary>
internal sealed class BlockInteractor
{
    private readonly ClientWorldState _worldState;
    private readonly PlayerController _player;
    private readonly PlayerInventory _inventory;
    private readonly EntityTracker _entities;
    private readonly ManagerNetwork _network;
    private readonly Action<string> _showToast;

    private float _breakCooldown;
    private int _breakTargetX;
    private int _breakTargetY;
    private int _breakTargetZ;

    /// <summary>
    /// Position and time of the most recent survival block break, used to skip
    /// the item entity that the server creates for that very break.
    /// </summary>
    private Vector3 _localDropPosition = Vector3.Zero;

    private double _localDropTime = -1;

    public BlockInteractor(
        ClientWorldState worldState,
        PlayerController player,
        PlayerInventory inventory,
        EntityTracker entities,
        ManagerNetwork network,
        Action<string> showToast)
    {
        _worldState = worldState;
        _player = player;
        _inventory = inventory;
        _entities = entities;
        _network = network;
        _showToast = showToast;
    }

    public bool HasTarget { get; private set; }

    public int TargetX { get; private set; }

    public int TargetY { get; private set; }

    public int TargetZ { get; private set; }

    public int TargetFaceX { get; private set; }

    public int TargetFaceY { get; private set; }

    public int TargetFaceZ { get; private set; }

    /// <summary>0..1 progress through the current survival block break.</summary>
    public float BreakProgress { get; private set; }

    public bool IsBreaking => HasTarget && BreakProgress > 0f;

    /// <summary>Clear per-world aim state when a new world arrives.</summary>
    public void Reset()
    {
        HasTarget = false;
        BreakProgress = 0f;
        _breakCooldown = 0f;
        _localDropTime = -1;
    }

    /// <summary>Raycast from the eye along the view direction.</summary>
    public void UpdateTarget()
    {
        var eye = _player.Eye;
        var direction = Matrix.CreateFromYawPitchRoll(_player.Yaw, _player.Pitch, 0).Forward;

        HasTarget = BlockRaycaster.TryHitWithFace(
            _worldState.World,
            eye.X, eye.Y, eye.Z,
            direction.X, direction.Y, direction.Z,
            GameConfig.Reach,
            out var targetX, out var targetY, out var targetZ,
            out var faceX, out var faceY, out var faceZ);

        TargetX = targetX;
        TargetY = targetY;
        TargetZ = targetZ;
        TargetFaceX = faceX;
        TargetFaceY = faceY;
        TargetFaceZ = faceZ;
    }

    /// <summary>Turn this frame's mouse state into block edits.</summary>
    public void UpdateBlockActions(
        MouseState mouse,
        MouseState previousMouse,
        float deltaTime,
        bool active,
        bool kicked,
        GameMode mode,
        double networkTime)
    {
        _breakCooldown -= deltaTime;

        if (!active || kicked)
        {
            return;
        }

        var scrollStep = Math.Sign(mouse.ScrollWheelValue - previousMouse.ScrollWheelValue);

        if (scrollStep != 0)
        {
            _inventory.SelectSlot(
                (_inventory.SelectedSlot + scrollStep + GameConfig.HotbarSlots) %
                GameConfig.HotbarSlots);
            _showToast(GameConfig.ItemName(_inventory.SelectedItem));
        }

        var leftPressed = mouse.LeftButton == ButtonState.Pressed &&
                          previousMouse.LeftButton != ButtonState.Pressed;
        var rightPressed = mouse.RightButton == ButtonState.Pressed &&
                           previousMouse.RightButton != ButtonState.Pressed;
        var middlePressed = mouse.MiddleButton == ButtonState.Pressed &&
                            previousMouse.MiddleButton != ButtonState.Pressed;
        var leftHeld = mouse.LeftButton == ButtonState.Pressed;

        if (leftPressed && TryAttackEntity())
        {
            return;
        }

        if (!HasTarget)
        {
            return;
        }

        if (middlePressed)
        {
            PickBlock();
            return;
        }

        if (leftPressed || (leftHeld && _breakCooldown <= 0f))
        {
            Break(mode, deltaTime, networkTime);
            return;
        }

        if (!leftHeld)
        {
            BreakProgress = 0f;
        }

        if (rightPressed)
        {
            Place(mode);
        }
    }

    /// <summary>Attack the nearest mob the crosshair is pointing at.</summary>
    private bool TryAttackEntity()
    {
        var eye = _player.Eye;
        var direction = Matrix.CreateFromYawPitchRoll(_player.Yaw, _player.Pitch, 0).Forward;

        var target = _entities.FindAimTarget(eye, direction, GameConfig.Reach);

        if (target is null)
        {
            return false;
        }

        _network.SendEntityHit(target.Id);
        _breakCooldown = 0.5f;
        return true;
    }

    private void Break(GameMode mode, float deltaTime, double networkTime)
    {
        if (mode == GameMode.Creative)
        {
            _network.SendBlockChange(TargetX, TargetY, TargetZ, BlockId.Air);
            _breakCooldown = 0.05f;
            return;
        }

        // Survival: accumulate break progress against the block's hardness.
        if (_breakTargetX != TargetX || _breakTargetY != TargetY || _breakTargetZ != TargetZ)
        {
            _breakTargetX = TargetX;
            _breakTargetY = TargetY;
            _breakTargetZ = TargetZ;
            BreakProgress = 0f;
        }

        var hardness = BlockRegistry.Hardness(_worldState.World.GetBlock(TargetX, TargetY, TargetZ));

        if (hardness <= 0f || float.IsInfinity(hardness))
        {
            return;
        }

        BreakProgress += deltaTime / hardness;

        if (BreakProgress < 1f)
        {
            return;
        }

        var brokenBlock = _worldState.World.GetBlock(TargetX, TargetY, TargetZ);

        _network.SendBlockChange(TargetX, TargetY, TargetZ, BlockId.Air);
        _inventory.Add((int)brokenBlock);

        BreakProgress = 0f;
        _breakCooldown = 0.1f;

        // The block already went into the inventory above, so the pickup pass
        // must not collect the item entity the server creates for this break.
        _localDropPosition = new Vector3(TargetX + 0.5f, TargetY + 0.5f, TargetZ + 0.5f);
        _localDropTime = networkTime;
    }

    private void Place(GameMode mode)
    {
        var placeX = TargetX + TargetFaceX;
        var placeY = TargetY + TargetFaceY;
        var placeZ = TargetZ + TargetFaceZ;
        var world = _worldState.World;

        if (!world.InBounds(placeX, placeY, placeZ))
        {
            return;
        }

        var existing = world.GetBlock(placeX, placeY, placeZ);

        if (!BlockRegistry.IsReplaceable(existing) || _player.IntersectsBlock(placeX, placeY, placeZ))
        {
            return;
        }

        if (UseToolOnTarget(placeX, placeY, placeZ, existing))
        {
            return;
        }

        PlaceBlock(placeX, placeY, placeZ, mode);
    }

    /// <summary>Buckets and flint-and-steel resolve before a block is placed.</summary>
    private bool UseToolOnTarget(int placeX, int placeY, int placeZ, BlockId existing)
    {
        var selected = _inventory.SelectedItem;

        if (selected == GameConfig.ItemWaterBucket)
        {
            _network.SendBlockChange(placeX, placeY, placeZ, BlockId.Water);
            _inventory.SetSelectedSlot(GameConfig.ItemEmptyBucket);
            return true;
        }

        if (selected == GameConfig.ItemLavaBucket)
        {
            _network.SendBlockChange(placeX, placeY, placeZ, BlockId.Lava);
            _inventory.SetSelectedSlot(GameConfig.ItemEmptyBucket);
            return true;
        }

        if (selected == GameConfig.ItemEmptyBucket)
        {
            return ScoopFluid(placeX, placeY, placeZ, existing);
        }

        if (selected == GameConfig.ItemFlintSteel)
        {
            _network.SendBlockChange(placeX, placeY, placeZ, BlockId.Fire);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Pick up the fluid being placed against, or the fluid being looked at
    /// when there is no replaceable block to place into.
    /// </summary>
    private bool ScoopFluid(int placeX, int placeY, int placeZ, BlockId existing)
    {
        if (existing == BlockId.Water)
        {
            _network.SendBlockChange(placeX, placeY, placeZ, BlockId.Air);
            _inventory.SetSelectedSlot(GameConfig.ItemWaterBucket);
            return true;
        }

        if (existing == BlockId.Lava)
        {
            _network.SendBlockChange(placeX, placeY, placeZ, BlockId.Air);
            _inventory.SetSelectedSlot(GameConfig.ItemLavaBucket);
            return true;
        }

        var targeted = _worldState.World.GetBlock(TargetX, TargetY, TargetZ);

        if (targeted == BlockId.Water)
        {
            _network.SendBlockChange(TargetX, TargetY, TargetZ, BlockId.Air);
            _inventory.SetSelectedSlot(GameConfig.ItemWaterBucket);
            return true;
        }

        if (targeted == BlockId.Lava)
        {
            _network.SendBlockChange(TargetX, TargetY, TargetZ, BlockId.Air);
            _inventory.SetSelectedSlot(GameConfig.ItemLavaBucket);
            return true;
        }

        return false;
    }

    private void PlaceBlock(int placeX, int placeY, int placeZ, GameMode mode)
    {
        var selected = _inventory.SelectedItem;

        if (selected < 0)
        {
            return;
        }

        if (mode == GameMode.Survival && _inventory.SelectedCount <= 0)
        {
            return;
        }

        _network.SendBlockChange(placeX, placeY, placeZ, (BlockId)selected);

        if (mode == GameMode.Survival)
        {
            _inventory.ConsumeSelected();
        }
    }

    private void PickBlock()
    {
        var block = _worldState.World.GetBlock(TargetX, TargetY, TargetZ);

        if (!BlockRegistry.TryGet(block, out var definition) ||
            !BlockRegistry.CreativePalette.Contains(definition))
        {
            return;
        }

        _inventory.SetSelectedSlot((int)block);
        _showToast(definition.Name);
    }

    /// <summary>
    /// Skip the drop created by this client's own break: that block already
    /// went straight into the inventory.
    /// </summary>
    public bool IsOwnRecentDrop(Vector3 position, double networkTime) =>
        _localDropTime > 0 &&
        networkTime - _localDropTime < 2.0 &&
        Vector3.Distance(position, _localDropPosition) < 0.75f;
}
