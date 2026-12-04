using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Client.Rendering;
using NetworkPlayer = LetsCreateNetworkGame.OpenGL.Library.Player;

namespace Minecraft.Client.Players;

/// <summary>
/// Keeps one <see cref="RemotePlayerVisual"/> per other player in the
/// current dimension, interpolates them a little in the past to hide network
/// jitter, and draws their bodies with the shared color effect.
/// </summary>
public sealed class RemotePlayerManager : IDisposable
{
    // Model pivot heights, mirrored by the HUD name-tag placement.
    private const float HeadPivotY = 1.45f;
    private const float ShoulderY = 1.40f;
    private const float ShoulderX = 0.375f;
    private const float HipY = 0.75f;
    private const float HipX = 0.175f;

    private readonly Dictionary<string, RemotePlayerVisual> _visuals =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly GraphicsDevice _device;
    private readonly BasicEffect _colorEffect;

    public RemotePlayerManager(GraphicsDevice device, BasicEffect colorEffect)
    {
        _device = device;
        _colorEffect = colorEffect;
    }

    /// <summary>Visuals currently in this dimension, for HUD name tags.</summary>
    public IReadOnlyCollection<RemotePlayerVisual> Visuals => _visuals.Values;

    /// <summary>
    /// Reconcile against the server's player list: upsert everyone in this
    /// dimension and dispose anyone who left or changed world.
    /// </summary>
    public void Sync(
        IReadOnlyList<NetworkPlayer> players,
        string localUsername,
        byte dimension,
        double networkTime)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var player in players)
        {
            if (player.World == dimension)
            {
                seen.Add(player.Username);
                Apply(player, localUsername, dimension, networkTime);
            }
        }

        List<string>? stale = null;

        foreach (var username in _visuals.Keys)
        {
            if (!seen.Contains(username))
            {
                (stale ??= new List<string>()).Add(username);
            }
        }

        if (stale is null)
        {
            return;
        }

        foreach (var username in stale)
        {
            Remove(username);
        }
    }

    /// <summary>Feed one position update into the interpolation buffer.</summary>
    public void Apply(NetworkPlayer player, string localUsername, byte dimension, double networkTime)
    {
        if (string.Equals(player.Username, localUsername, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (player.World != dimension)
        {
            Remove(player.Username);
            return;
        }

        if (!_visuals.TryGetValue(player.Username, out var visual))
        {
            visual = new RemotePlayerVisual(_device, player.Username);
            _visuals.Add(player.Username, visual);
        }

        visual.AddSample(networkTime, player.Position);
    }

    /// <summary>Advance interpolation, rendering slightly behind the network.</summary>
    public void Update(double networkTime, float deltaTime)
    {
        var renderTime = networkTime - GameConfig.InterpolationDelay;

        foreach (var visual in _visuals.Values)
        {
            visual.Update(renderTime, deltaTime);
        }
    }

    public void Draw()
    {
        foreach (var visual in _visuals.Values)
        {
            DrawOne(visual);
        }
    }

    public void Clear()
    {
        foreach (var visual in _visuals.Values)
        {
            visual.Dispose();
        }

        _visuals.Clear();
    }

    public void Dispose() => Clear();

    private void Remove(string username)
    {
        if (_visuals.Remove(username, out var stale))
        {
            stale.Dispose();
        }
    }

    /// <summary>
    /// Poses one player: the torso takes the smoothed body yaw, the head keeps
    /// the aim within a comfortable neck limit, and limbs swing with the walk
    /// cycle recorded by the interpolation.
    /// </summary>
    private void DrawOne(RemotePlayerVisual visual)
    {
        var baseWorld =
            Matrix.CreateRotationY(visual.BodyYaw) *
            Matrix.CreateTranslation(visual.RenderPosition + new Vector3(0f, visual.Bob, 0f));

        DrawMesh(visual.Torso, baseWorld);

        var headWorld =
            Matrix.CreateRotationX(visual.HeadPitch) *
            Matrix.CreateRotationY(visual.HeadYaw - visual.BodyYaw) *
            Matrix.CreateTranslation(0f, HeadPivotY, 0f) *
            baseWorld;

        DrawMesh(visual.Head, headWorld);

        DrawMesh(
            visual.LeftArm,
            Matrix.CreateRotationX(visual.Swing) *
            Matrix.CreateTranslation(-ShoulderX, ShoulderY, 0f) *
            baseWorld);

        DrawMesh(
            visual.RightArm,
            Matrix.CreateRotationX(-visual.Swing) *
            Matrix.CreateTranslation(ShoulderX, ShoulderY, 0f) *
            baseWorld);

        DrawMesh(
            visual.LeftLeg,
            Matrix.CreateRotationX(-visual.Swing) *
            Matrix.CreateTranslation(-HipX, HipY, 0f) *
            baseWorld);

        DrawMesh(
            visual.RightLeg,
            Matrix.CreateRotationX(visual.Swing) *
            Matrix.CreateTranslation(HipX, HipY, 0f) *
            baseWorld);
    }

    private void DrawMesh(PrimitiveMesh<VertexPositionColor> mesh, Matrix world)
    {
        if (mesh.IndexCount == 0 || mesh.Vertices is null || mesh.Indices is null)
        {
            return;
        }

        _colorEffect.World = world;
        _colorEffect.CurrentTechnique.Passes[0].Apply();

        _device.SetVertexBuffer(mesh.Vertices);
        _device.Indices = mesh.Indices;
        _device.DrawIndexedPrimitives(
            PrimitiveType.TriangleList,
            0,
            0,
            mesh.IndexCount / 3);
    }
}
