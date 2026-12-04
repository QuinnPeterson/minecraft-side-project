using LetsCreateNetworkGame.Server;
using Minecraft.Shared.Worlds;

namespace Minecraft.Server.Worlds;

/// <summary>
/// Per-dimension runtime state owned by the network server: the shared
/// world instance, the lock guarding its blocks, and the block simulation
/// thread that edits it.
/// </summary>
internal sealed class ServerWorldState
{
    public byte Id;
    public World World = null!;
    public int Seed;
    public int SpawnX, SpawnY, SpawnZ;

    /// <summary>Guards every read/write of <see cref="World"/>.</summary>
    public readonly object Sync = new();

    public BlockUpdateService Simulation = null!;
}
