namespace Minecraft.Server.Entities;

/// <summary>
/// Server-authoritative copy of a spawned entity (mob, dropped item or
/// falling block). The network thread and the tick thread both touch it,
/// always under the owning server's entity lock.
/// </summary>
internal sealed class ServerEntity
{
    public int Id;
    public Minecraft.Shared.Entities.EntityType Type;
    public float X, Y, Z;
    public float Vx, Vy, Vz;
    public float Yaw;

    /// <summary>Entities die at zero; hits subtract 4 damage.</summary>
    public int Health = 10;

    /// <summary>Counts down after a hit so clients can flash the red tint.</summary>
    public float HurtTimer;

    /// <summary>Payload data: block id for items/falling blocks, -1 otherwise.</summary>
    public int Data;

    /// <summary>The dimension this entity currently lives in.</summary>
    public byte World;

    public ServerEntity(int id, Minecraft.Shared.Entities.EntityType type, float x, float y, float z, int data)
    {
        Id = id; Type = type; X = x; Y = y; Z = z; Data = data;
        Vx = 0; Vy = 0; Vz = 0;
        Yaw = 0;
    }
}
