namespace Minecraft.Shared.Worlds;

/// <summary>
/// The outcome of world generation: the built world plus its seed and
/// preferred spawn column.
/// </summary>
public sealed record TerrainGenerationResult(World World, int Seed, int SpawnX, int SpawnY, int SpawnZ);
