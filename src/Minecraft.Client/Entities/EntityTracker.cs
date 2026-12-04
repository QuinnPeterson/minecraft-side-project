using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Minecraft.Shared.Entities;

namespace Minecraft.Client.Entities;

/// <summary>
/// The client's view of the server's entity list: it applies spawn/update/
/// hit/remove messages, tracks which item drops this client has asked to
/// pick up, and answers collision and aiming queries for the local player.
/// </summary>
public sealed class EntityTracker
{
    /// <summary>Mobs are solid to the player; item drops are pickups instead.</summary>
    private const float EntityHalfWidth = 0.4f;

    private const float EntityHeight = 1f;
    private const float PickupRadius = 1.5f;
    private const float AimDotThreshold = 0.9f;

    private readonly List<ClientEntity> _entities = new();
    private readonly HashSet<int> _pendingPickups = new();

    public IReadOnlyList<ClientEntity> Entities => _entities;

    public void Spawn(EntitySnapshot snapshot)
    {
        _entities.Add(new ClientEntity
        {
            Id = snapshot.Id,
            Type = snapshot.Type,
            Position = new Vector3(snapshot.X, snapshot.Y, snapshot.Z),
            Data = snapshot.Data,
        });
    }

    public void ApplyUpdate(int id, float x, float y, float z, float yaw)
    {
        var entity = Find(id);

        if (entity is null)
        {
            return;
        }

        entity.Position = new Vector3(x, y, z);
        entity.HeadYaw = yaw;
    }

    public void ApplyHit(int id)
    {
        var entity = Find(id);

        if (entity is not null)
        {
            entity.HurtTimer = 0.5f;
        }
    }

    /// <summary>
    /// Remove an entity. Returns true when it was an item this client asked
    /// for, so the caller can move the drop into the inventory.
    /// </summary>
    public bool Remove(int id, out ClientEntity? removed)
    {
        removed = Find(id);

        if (removed is null)
        {
            return false;
        }

        var claimedPickup = removed.Type == EntityType.Item && _pendingPickups.Remove(id);
        _entities.Remove(removed);
        return claimedPickup;
    }

    public void DecayHurtTimers(float deltaTime)
    {
        foreach (var entity in _entities)
        {
            if (entity.HurtTimer > 0)
            {
                entity.HurtTimer -= deltaTime;
            }
        }
    }

    /// <summary>
    /// Ask the server to pick up nearby item drops that this client did not
    /// just create itself (its own block break already went to the inventory).
    /// </summary>
    public void RequestPickups(
        Vector3 playerCenter,
        Func<ClientEntity, bool> isOwnDrop,
        Action<int> sendPickup)
    {
        foreach (var entity in _entities)
        {
            if (entity.Type != EntityType.Item)
            {
                continue;
            }

            if (_pendingPickups.Contains(entity.Id))
            {
                continue;
            }

            if (isOwnDrop(entity))
            {
                continue;
            }

            if (Vector3.Distance(entity.Position, playerCenter) < PickupRadius)
            {
                _pendingPickups.Add(entity.Id);
                sendPickup(entity.Id);
            }
        }
    }

    /// <summary>Mobs block player movement; items and falling blocks do not.</summary>
    public bool CollidesPlayer(Vector3 feet, float playerHalfWidth, float playerHeight)
    {
        foreach (var entity in _entities)
        {
            if (entity.Type == EntityType.Item || entity.Type == EntityType.FallingBlock)
            {
                continue;
            }

            var ex = entity.Position.X;
            var ey = entity.Position.Y;
            var ez = entity.Position.Z;

            if (feet.X + playerHalfWidth <= ex - EntityHalfWidth ||
                feet.X - playerHalfWidth >= ex + EntityHalfWidth ||
                feet.Y + playerHeight <= ey ||
                feet.Y >= ey + EntityHeight ||
                feet.Z + playerHalfWidth <= ez - EntityHalfWidth ||
                feet.Z - playerHalfWidth >= ez + EntityHalfWidth)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    /// <summary>The closest mob the local player is looking at within reach.</summary>
    public ClientEntity? FindAimTarget(Vector3 eye, Vector3 direction, float reach)
    {
        ClientEntity? nearest = null;
        var nearestDistance = reach;

        foreach (var entity in _entities)
        {
            var toEntity = entity.Position + new Vector3(0, 0.5f, 0) - eye;
            var distance = toEntity.Length();

            if (distance > reach || distance < 0.1f)
            {
                continue;
            }

            if (Vector3.Dot(Vector3.Normalize(toEntity), direction) < AimDotThreshold)
            {
                continue;
            }

            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = entity;
            }
        }

        return nearest;
    }

    public void Clear()
    {
        _entities.Clear();
        _pendingPickups.Clear();
    }

    private ClientEntity? Find(int id)
    {
        foreach (var entity in _entities)
        {
            if (entity.Id == id)
            {
                return entity;
            }
        }

        return null;
    }
}
