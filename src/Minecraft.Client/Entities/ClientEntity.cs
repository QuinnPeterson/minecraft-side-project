using Microsoft.Xna.Framework;
using Minecraft.Shared.Entities;

namespace Minecraft.Client.Entities;

/// <summary>One entity (item drop or mob) as seen from the server.</summary>
public sealed class ClientEntity
{
    public int Id { get; set; }

    public EntityType Type { get; set; }

    public Vector3 Position { get; set; }

    public int Data { get; set; }

    public float HeadYaw { get; set; }

    public float HurtTimer { get; set; }
}
