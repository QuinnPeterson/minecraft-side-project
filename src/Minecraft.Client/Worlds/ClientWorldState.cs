using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Client.Rendering;
using Minecraft.Shared.Blocks;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;

namespace Minecraft.Client.Worlds;

/// <summary>
/// The client's copy of the server world: block data, the set of chunks that
/// have arrived, their GPU meshes, and the lighting engine. Meshes are held
/// back until lighting has run once so the world appears lit in one go.
/// </summary>
public sealed class ClientWorldState
{
    private const int ChunkSize = WorldProtocol.ChunkSize;

    private readonly Dictionary<long, WorldChunkMesh> _chunkMeshes = new();
    private readonly HashSet<long> _loadedChunks = new();
    private readonly HashSet<long> _dirtyChunks = new();

    private LightingEngine _lighting;
    private bool _worldReady;
    private double _worldStartTime;
    private double _lastLightingHour = -1.0;

    public ClientWorldState()
    {
        World = new World(16, World.DefaultHeight, 16);
        _lighting = new LightingEngine(World);
    }

    public World World { get; private set; }

    public WorldInfo? WorldInfo { get; private set; }

    public byte Dimension { get; private set; }

    public bool IsReady => _worldReady;

    public ICollection<long> LoadedChunks => _loadedChunks;

    public IReadOnlyCollection<WorldChunkMesh> ChunkMeshes => _chunkMeshes.Values;

    /// <summary>Reset for a freshly received world snapshot.</summary>
    public void Initialize(WorldInfo info, double networkTime)
    {
        WorldInfo = info;
        Dimension = info.World;
        World = new World(info.SizeX, info.SizeY, info.SizeZ);

        ClearChunkMeshes();
        _loadedChunks.Clear();
        _dirtyChunks.Clear();
        _lighting = new LightingEngine(World);
        _worldReady = false;
        _worldStartTime = networkTime;
    }

    /// <summary>Copy one 16x16 column of blocks out of a chunk snapshot.</summary>
    public void ApplyChunk(ChunkSnapshot chunk)
    {
        if (chunk.World != Dimension)
        {
            return;
        }

        var expected = ChunkSize * ChunkSize * World.SizeY;

        if (chunk.Blocks.Length != expected)
        {
            return;
        }

        var baseX = chunk.ChunkX * ChunkSize;
        var baseZ = chunk.ChunkZ * ChunkSize;
        var index = 0;

        for (var x = 0; x < ChunkSize; x++)
        {
            for (var z = 0; z < ChunkSize; z++)
            {
                for (var y = 0; y < World.SizeY; y++)
                {
                    World.SetBlock(baseX + x, y, baseZ + z, chunk.Blocks[index++]);
                }
            }
        }

        _loadedChunks.Add(ChunkKey(chunk.ChunkX, chunk.ChunkZ));
        MarkDirty(chunk.ChunkX, chunk.ChunkZ);
    }

    /// <summary>Apply one block edit and relight the affected area.</summary>
    public void ApplyBlockChange(BlockChange change)
    {
        if (change.World != Dimension)
        {
            return;
        }

        if (!World.InBounds(change.X, change.Y, change.Z))
        {
            return;
        }

        var previous = World.GetBlock(change.X, change.Y, change.Z);

        if (!World.SetBlock(change.X, change.Y, change.Z, change.Block))
        {
            return;
        }

        var chunkX = change.X / ChunkSize;
        var chunkZ = change.Z / ChunkSize;

        MarkDirty(chunkX, chunkZ);

        // A face on a chunk border needs the neighbouring chunk rebuilt too.
        if (change.X % ChunkSize == 0) MarkDirty(chunkX - 1, chunkZ);
        if (change.X % ChunkSize == ChunkSize - 1) MarkDirty(chunkX + 1, chunkZ);
        if (change.Z % ChunkSize == 0) MarkDirty(chunkX, chunkZ - 1);
        if (change.Z % ChunkSize == ChunkSize - 1) MarkDirty(chunkX, chunkZ + 1);

        if (!_worldReady)
        {
            return;
        }

        var lightChanged =
            BlockRegistry.LightEmission(previous) != BlockRegistry.LightEmission(change.Block) ||
            BlockRegistry.IsOpaque(previous) != BlockRegistry.IsOpaque(change.Block) ||
            BlockRegistry.SkyAttenuation(previous) != BlockRegistry.SkyAttenuation(change.Block);

        if (lightChanged)
        {
            _lighting.OnBlockChanged(change.X, change.Y, change.Z, previous, change.Block);

            foreach (var (lightChunkX, lightChunkZ) in _lighting.ChangedChunks)
            {
                MarkDirty(lightChunkX, lightChunkZ);
            }

            _lighting.ClearChangedChunks();
        }
    }

    /// <summary>
    /// Lighting is computed once, after every chunk has arrived. Meshes are
    /// held back until then so the world appears properly lit in one go; after
    /// that the day/night cycle relights on every in-game hour.
    /// </summary>
    public void UpdateLighting(double timeOfDay, double networkTime)
    {
        var totalChunks = (World.SizeX / ChunkSize) * (World.SizeZ / ChunkSize);

        if (!_worldReady)
        {
            // Wait for every chunk, but never hold the world hostage if the
            // server is slow or a packet was lost.
            if (_loadedChunks.Count < totalChunks && networkTime - _worldStartTime < 5.0)
            {
                return;
            }

            var lightingTime = Dimension == (byte)Minecraft.Shared.Worlds.Dimension.Nether
                ? 0f
                : (float)timeOfDay;
            _lighting.Initialize(lightingTime);
            _worldReady = true;
            MarkAllLoadedDirty();
            return;
        }

        // The nether has no sky light cycle, so skip the expensive full recompute.
        if (Dimension == (byte)Minecraft.Shared.Worlds.Dimension.Nether)
        {
            return;
        }

        if (System.Math.Floor(timeOfDay) != _lastLightingHour)
        {
            _lastLightingHour = System.Math.Floor(timeOfDay);
            _lighting.Compute((float)timeOfDay);
            MarkAllLoadedDirty();
        }
    }

    /// <summary>Rebuild up to <paramref name="budget"/> stale chunk meshes per frame.</summary>
    public void RebuildDirtyChunks(GraphicsDevice device, int budget)
    {
        if (_dirtyChunks.Count == 0)
        {
            return;
        }

        var completed = new List<long>(budget);
        var built = 0;

        foreach (var key in _dirtyChunks)
        {
            if (built >= budget)
            {
                break;
            }

            completed.Add(key);

            var chunkX = (int)(key >> 32);
            var chunkZ = (int)(uint)key;

            if (!_loadedChunks.Contains(key))
            {
                continue;
            }

            if (_chunkMeshes.TryGetValue(key, out var existing))
            {
                existing.Dispose();
            }

            _chunkMeshes[key] = WorldMeshBuilder.Build(device, World, chunkX, chunkZ);
            built++;
        }

        foreach (var key in completed)
        {
            _dirtyChunks.Remove(key);
        }
    }

    public void ClearChunkMeshes()
    {
        foreach (var mesh in _chunkMeshes.Values)
        {
            mesh.Dispose();
        }

        _chunkMeshes.Clear();
    }

    /// <summary>
    /// True when a player-sized box at <paramref name="feet"/> overlaps a
    /// solid block. Unloaded chunks are solid so the player cannot walk into
    /// geometry the server has not sent yet.
    /// </summary>
    public bool IsSolidAt(int x, int y, int z)
    {
        if (x < 0 || z < 0 || x >= World.SizeX || z >= World.SizeZ || y < 0)
        {
            return true;
        }

        if (y >= World.SizeY)
        {
            return false;
        }

        if (!_loadedChunks.Contains(ChunkKey(x / ChunkSize, z / ChunkSize)))
        {
            return true;
        }

        var block = World.GetBlock(x, y, z);

        if (block == BlockId.Air)
        {
            return false;
        }

        return BlockRegistry.TryGet(block, out var definition) && definition.IsSolid;
    }

    public bool IsChunkLoadedAt(Vector3 position)
    {
        var x = (int)System.MathF.Floor(position.X);
        var z = (int)System.MathF.Floor(position.Z);

        if (x < 0 || z < 0 || x >= World.SizeX || z >= World.SizeZ)
        {
            return false;
        }

        return _loadedChunks.Contains(ChunkKey(x / ChunkSize, z / ChunkSize));
    }

    /// <summary>Transparent chunk meshes ordered far-to-near for blending.</summary>
    public List<PrimitiveMesh<VertexPositionColorTexture>> TransparentChunks(Vector3 eye)
    {
        var chunks = new List<(PrimitiveMesh<VertexPositionColorTexture> Mesh, float Distance)>();

        foreach (var pair in _chunkMeshes)
        {
            var chunkX = (int)(pair.Key >> 32);
            var chunkZ = (int)(uint)pair.Key;
            var center = new Vector3(
                chunkX * ChunkSize + ChunkSize * 0.5f,
                eye.Y,
                chunkZ * ChunkSize + ChunkSize * 0.5f);

            chunks.Add((pair.Value.Transparent, Vector3.DistanceSquared(eye, center)));
        }

        chunks.Sort((a, b) => b.Distance.CompareTo(a.Distance));

        var result = new List<PrimitiveMesh<VertexPositionColorTexture>>(chunks.Count);
        foreach (var entry in chunks)
        {
            result.Add(entry.Mesh);
        }

        return result;
    }

    public static long ChunkKey(int chunkX, int chunkZ) =>
        ((long)chunkX << 32) | (uint)chunkZ;

    /// <summary>
    /// Force the next lighting pass to run. Used when the server tells us the
    /// time of day changed, since that invalidates the cached sky light.
    /// </summary>
    public void RequestRelight() => _lastLightingHour = -1.0;

    private void MarkDirty(int chunkX, int chunkZ)
    {
        if (chunkX < 0 || chunkZ < 0 ||
            chunkX >= World.SizeX / ChunkSize ||
            chunkZ >= World.SizeZ / ChunkSize)
        {
            return;
        }

        _dirtyChunks.Add(ChunkKey(chunkX, chunkZ));
    }

    private void MarkAllLoadedDirty()
    {
        foreach (var key in _loadedChunks)
        {
            _dirtyChunks.Add(key);
        }
    }
}
