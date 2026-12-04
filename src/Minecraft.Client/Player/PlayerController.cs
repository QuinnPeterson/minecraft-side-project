using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Minecraft.Client.Entities;
using Minecraft.Client.Worlds;
using Minecraft.Shared.Blocks;

namespace Minecraft.Client.Player;

/// <summary>
/// First-person player: mouse look, Minecraft-style movement with step-up and
/// AABB collision, swimming, creative flight, fall damage, and respawn.
/// </summary>
public sealed class PlayerController
{
    public const float Width = 0.6f;
    public const float Height = 1.8f;
    public const float EyeHeight = 1.62f;

    private const float StepHeight = 0.6f;
    private const float Gravity = 28f;
    private const float JumpVelocity = 8.4f;
    private const float WalkSpeed = 4.3f;
    private const float SprintSpeed = 5.8f;
    private const float FlySpeed = 11f;
    private const float FlySprintSpeed = 20f;
    private const float MouseSensitivity = 0.0025f;

    private readonly ClientWorldState _worldState;
    private readonly EntityTracker _entities;

    private bool _mouseCentered;
    private bool _wasOnGround;
    private float _fallStartY;

    public PlayerController(ClientWorldState worldState, EntityTracker entities)
    {
        _worldState = worldState;
        _entities = entities;
        _fallStartY = Position.Y;
    }

    public Vector3 Position = new(8f, 80f, 8f);

    public Vector3 Velocity;

    public float Yaw { get; set; }

    public float Pitch { get; set; } = -0.35f;

    public bool OnGround { get; set; }

    public bool Flying { get; set; }

    public bool InWater { get; private set; }

    public bool HasSpawn { get; set; }

    public Vector3 SpawnPoint { get; set; }

    /// <summary>Survival health in half-hearts, 0..20.</summary>
    public int Health { get; set; } = 20;

    /// <summary>Camera position, one eye height above the feet.</summary>
    public Vector3 Eye => Position + new Vector3(0f, EyeHeight, 0f);

    /// <summary>Reset every per-run field when a new world snapshot arrives.</summary>
    public void ResetForWorld(Vector3 spawnPoint)
    {
        SpawnPoint = spawnPoint;
        Position = spawnPoint;
        Velocity = Vector3.Zero;
        HasSpawn = true;
        OnGround = false;
        Flying = false;
        _wasOnGround = false;
        _fallStartY = Position.Y;
        InWater = false;
    }

    /// <summary>Reads the keyboard and advances physics by one frame.</summary>
    public void Update(float deltaTime, KeyboardState keyboard, GameMode mode)
    {
        if (!HasSpawn)
        {
            return;
        }

        if (!_worldState.IsChunkLoadedAt(Position))
        {
            Velocity = Vector3.Zero;
            return;
        }

        if (Position.Y < -8f)
        {
            Respawn();
            return;
        }

        var velocity = Velocity;
        var wish = ReadWishDirection(keyboard);

        InWater = IsBodyInWater();

        var sprinting = keyboard.IsKeyDown(Keys.LeftControl);
        var speed = Flying
            ? (sprinting ? FlySprintSpeed : FlySpeed)
            : (sprinting ? SprintSpeed : WalkSpeed);

        if (InWater && !Flying)
        {
            speed *= 0.55f;
        }

        var acceleration = Flying ? 14f : OnGround ? 16f : 6f;

        if (InWater && !Flying)
        {
            acceleration = 9f;
        }

        // Exponential blend keeps the same feel at any frame rate.
        var blend = 1f - MathF.Exp(-acceleration * deltaTime);
        velocity.X = MathHelper.Lerp(velocity.X, wish.X * speed, blend);
        velocity.Z = MathHelper.Lerp(velocity.Z, wish.Z * speed, blend);
        velocity.Y = ReadVerticalVelocity(keyboard, speed, blend, deltaTime, velocity.Y);

        Velocity = velocity;

        MoveWithCollisions(velocity * deltaTime);
        ClampToWorld();

        ApplyFallDamage(mode);
    }

    /// <summary>
    /// True when the camera is inside a water block. Used for the blue
    /// overlay and the fog distance while swimming.
    /// </summary>
    public bool IsEyeInWater()
    {
        var eye = Eye;

        return BlockRegistry.IsWater(_worldState.World.GetBlock(
            (int)MathF.Floor(eye.X),
            (int)MathF.Floor(eye.Y),
            (int)MathF.Floor(eye.Z)));
    }

    /// <summary>True when the feet or chest is submerged.</summary>
    public bool IsBodyInWater()
    {
        var block = _worldState.World;
        var x = (int)MathF.Floor(Position.X);
        var z = (int)MathF.Floor(Position.Z);
        var feet = (int)MathF.Floor(Position.Y + 0.2f);
        var chest = (int)MathF.Floor(Position.Y + 1.1f);

        return BlockRegistry.IsWater(block.GetBlock(x, feet, z)) ||
               BlockRegistry.IsWater(block.GetBlock(x, chest, z));
    }

    /// <summary>True when a unit block at (x, y, z) would overlap the player.</summary>
    public bool IntersectsBlock(int x, int y, int z)
    {
        const float half = Width * 0.5f;

        return x < Position.X + half && x + 1 > Position.X - half &&
               y < Position.Y + Height && y + 1 > Position.Y &&
               z < Position.Z + half && z + 1 > Position.Z - half;
    }

    /// <summary>
    /// Turns the camera from mouse deltas. The cursor is re-centred every
    /// frame so the window never has to leave the game to keep aiming.
    /// </summary>
    public void UpdateLook(bool active, bool kicked, Point viewportCenter)
    {
        if (!active || kicked)
        {
            _mouseCentered = false;
            return;
        }

        if (!_mouseCentered)
        {
            Mouse.SetPosition(viewportCenter.X, viewportCenter.Y);
            _mouseCentered = true;
            return;
        }

        var mouse = Mouse.GetState();
        var deltaX = mouse.X - viewportCenter.X;
        var deltaY = mouse.Y - viewportCenter.Y;

        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }

        Yaw -= deltaX * MouseSensitivity;
        Pitch = MathHelper.Clamp(
            Pitch - deltaY * MouseSensitivity,
            -MathHelper.PiOver2 + 0.01f,
            MathHelper.PiOver2 - 0.01f);

        Mouse.SetPosition(viewportCenter.X, viewportCenter.Y);
    }

    /// <summary>Forget the cursor position after the mouse is shown or hidden.</summary>
    public void ResetMouseCentering() => _mouseCentered = false;

    /// <summary>Toggle creative flight. Returns false in survival mode.</summary>
    public bool ToggleFly(GameMode mode)
    {
        if (mode != GameMode.Creative)
        {
            return false;
        }

        Flying = !Flying;
        Velocity = Vector3.Zero;
        return true;
    }

    public void Respawn()
    {
        Position = SpawnPoint + new Vector3(0f, 0.5f, 0f);
        Velocity = Vector3.Zero;
        Flying = false;
        Health = 20;
    }

    private Vector3 ReadWishDirection(KeyboardState keyboard)
    {
        var forward = new Vector3(-MathF.Sin(Yaw), 0f, -MathF.Cos(Yaw));
        var right = new Vector3(MathF.Cos(Yaw), 0f, -MathF.Sin(Yaw));
        var wish = Vector3.Zero;

        if (keyboard.IsKeyDown(Keys.W)) wish += forward;
        if (keyboard.IsKeyDown(Keys.S)) wish -= forward;
        if (keyboard.IsKeyDown(Keys.D)) wish += right;
        if (keyboard.IsKeyDown(Keys.A)) wish -= right;

        if (wish.LengthSquared() > 0f)
        {
            wish.Normalize();
        }

        return wish;
    }

    /// <summary>Flight, buoyancy, or gravity plus jumping, depending on state.</summary>
    private float ReadVerticalVelocity(
        KeyboardState keyboard,
        float speed,
        float blend,
        float deltaTime,
        float currentY)
    {
        if (Flying)
        {
            var vertical = 0f;

            if (keyboard.IsKeyDown(Keys.Space)) vertical += speed;
            if (keyboard.IsKeyDown(Keys.LeftShift)) vertical -= speed;

            return MathHelper.Lerp(currentY, vertical, blend);
        }

        if (InWater)
        {
            var waterY = Math.Max(currentY - 9f * deltaTime, -4f);

            if (keyboard.IsKeyDown(Keys.Space))
            {
                waterY = 4.2f;
            }

            return waterY;
        }

        var gravityY = Math.Max(currentY - Gravity * deltaTime, -50f);

        if (keyboard.IsKeyDown(Keys.Space) && OnGround)
        {
            OnGround = false;
            return JumpVelocity;
        }

        return gravityY;
    }

    private void ApplyFallDamage(GameMode mode)
    {
        if (mode != GameMode.Survival)
        {
            return;
        }

        if (OnGround && !_wasOnGround)
        {
            var fallDistance = _fallStartY - Position.Y;

            if (fallDistance > 3f)
            {
                var damage = (int)((fallDistance - 3f) * 2f);
                Health = Math.Max(0, Health - damage);

                if (Health <= 0)
                {
                    Respawn();
                }
            }

            _wasOnGround = true;
        }
        else if (!OnGround && _wasOnGround)
        {
            _fallStartY = Position.Y;
            _wasOnGround = false;
        }
    }

    private void MoveWithCollisions(Vector3 motion)
    {
        var steps = Math.Max(1, (int)MathF.Ceiling(motion.Length() / 0.2f));
        var step = motion / steps;

        for (var i = 0; i < steps; i++)
        {
            MoveVertical(step.Y);
            MoveHorizontal(step.X, step.Z);
        }

        OnGround = Collides(new Vector3(Position.X, Position.Y - 0.02f, Position.Z));
    }

    private void MoveVertical(float delta)
    {
        if (MathF.Abs(delta) < 1e-6f)
        {
            return;
        }

        var previous = Position;
        Position.Y += delta;

        if (!Collides(Position))
        {
            return;
        }

        Position = previous;
        Velocity = new Vector3(Velocity.X, 0f, Velocity.Z);

        if (delta < 0f)
        {
            OnGround = true;
        }
    }

    /// <summary>Moves one axis, stepping up small ledges when grounded.</summary>
    private void MoveHorizontal(float dx, float dz)
    {
        if (MathF.Abs(dx) > 1e-6f)
        {
            var target = new Vector3(Position.X + dx, Position.Y, Position.Z);

            if (!Collides(target))
            {
                Position = target;
            }
            else
            {
                var step = new Vector3(target.X, target.Y + StepHeight, target.Z);

                if ((OnGround || InWater) && !Collides(step))
                {
                    Position = step;
                }
                else
                {
                    Velocity = new Vector3(0f, Velocity.Y, Velocity.Z);
                }
            }
        }

        if (MathF.Abs(dz) > 1e-6f)
        {
            var target = new Vector3(Position.X, Position.Y, Position.Z + dz);

            if (!Collides(target))
            {
                Position = target;
            }
            else
            {
                var step = new Vector3(target.X, target.Y + StepHeight, target.Z);

                if ((OnGround || InWater) && !Collides(step))
                {
                    Position = step;
                }
                else
                {
                    Velocity = new Vector3(Velocity.X, Velocity.Y, 0f);
                }
            }
        }
    }

    /// <summary>
    /// True when a player-sized box at <paramref name="feet"/> overlaps a mob
    /// or a solid block. Unloaded chunks count as solid.
    /// </summary>
    private bool Collides(Vector3 feet)
    {
        if (_entities.CollidesPlayer(feet, Width * 0.5f, Height))
        {
            return true;
        }

        const float half = Width * 0.5f;
        const float epsilon = 0.001f;

        var minX = (int)MathF.Floor(feet.X - half + epsilon);
        var maxX = (int)MathF.Floor(feet.X + half - epsilon);
        var minY = (int)MathF.Floor(feet.Y + epsilon);
        var maxY = (int)MathF.Floor(feet.Y + Height - epsilon);
        var minZ = (int)MathF.Floor(feet.Z - half + epsilon);
        var maxZ = (int)MathF.Floor(feet.Z + half - epsilon);

        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    if (_worldState.IsSolidAt(x, y, z))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private void ClampToWorld()
    {
        const float margin = Width * 0.5f + 0.01f;
        var world = _worldState.World;

        Position = new Vector3(
            MathHelper.Clamp(Position.X, margin, world.SizeX - margin),
            Position.Y,
            MathHelper.Clamp(Position.Z, margin, world.SizeZ - margin));
    }
}
