using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NetworkPosition = LetsCreateNetworkGame.OpenGL.Library.Position;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Interpolated remote player model. Network samples are rendered slightly in
/// the past; the body turns toward travel and the head keeps the aim.
/// </summary>
public sealed class RemotePlayerVisual : IDisposable
{
    private const int MaxSamples = 64;
    private const float TeleportDistance = 5f;
    private const float MaxHeadTurn = 1.3f;

    private readonly List<Sample> _samples = new();
    private float _walkPhase;

    public RemotePlayerVisual(GraphicsDevice device, string username)
    {
        Username = username;

        var color = MeshGeometry.PlayerColor(username);
        var headColor = Color.Lerp(color, Color.White, 0.25f);

        Torso = CreatePart(
            device, new Vector3(-0.30f, 0.75f, -0.15f), new Vector3(0.60f, 0.70f, 0.30f), color);
        Head = CreatePart(
            device, new Vector3(-0.25f, 0f, -0.25f), new Vector3(0.50f, 0.50f, 0.50f), headColor);
        LeftArm = CreatePart(
            device, new Vector3(-0.075f, -0.60f, -0.15f), new Vector3(0.15f, 0.60f, 0.30f), MeshGeometry.Shade(color, 0.9f));
        RightArm = CreatePart(
            device, new Vector3(-0.075f, -0.60f, -0.15f), new Vector3(0.15f, 0.60f, 0.30f), MeshGeometry.Shade(color, 0.9f));
        LeftLeg = CreatePart(
            device, new Vector3(-0.125f, -0.75f, -0.15f), new Vector3(0.25f, 0.75f, 0.30f), MeshGeometry.Shade(color, 0.8f));
        RightLeg = CreatePart(
            device, new Vector3(-0.125f, -0.75f, -0.15f), new Vector3(0.25f, 0.75f, 0.30f), MeshGeometry.Shade(color, 0.8f));
    }

    public string Username { get; }

    public PrimitiveMesh<VertexPositionColor> Torso { get; }

    public PrimitiveMesh<VertexPositionColor> Head { get; }

    public PrimitiveMesh<VertexPositionColor> LeftArm { get; }

    public PrimitiveMesh<VertexPositionColor> RightArm { get; }

    public PrimitiveMesh<VertexPositionColor> LeftLeg { get; }

    public PrimitiveMesh<VertexPositionColor> RightLeg { get; }

    public Vector3 RenderPosition { get; private set; }

    public float BodyYaw { get; private set; }

    public float HeadYaw { get; private set; }

    public float HeadPitch { get; private set; }

    public float Swing { get; private set; }

    public float Bob { get; private set; }

    public void AddSample(double time, NetworkPosition position)
    {
        var sample = new Sample(
            time,
            new Vector3(position.XPosition, position.YPosition, position.ZPosition),
            position.Yaw,
            position.Pitch);

        if (_samples.Count == 0 ||
            Vector3.Distance(_samples[^1].Position, sample.Position) > TeleportDistance)
        {
            _samples.Clear();
            _samples.Add(sample);
            RenderPosition = sample.Position;
            BodyYaw = sample.Yaw;
            HeadYaw = sample.Yaw;
            _walkPhase = 0f;
            return;
        }

        _samples.Add(sample);

        if (_samples.Count > MaxSamples)
        {
            _samples.RemoveAt(0);
        }
    }

    public void Update(double renderTime, float deltaTime)
    {
        if (_samples.Count == 0)
        {
            return;
        }

        while (_samples.Count > 2 && _samples[1].Time < renderTime)
        {
            _samples.RemoveAt(0);
        }

        Sample from;
        Sample to;

        if (renderTime <= _samples[0].Time)
        {
            from = to = _samples[0];
        }
        else if (renderTime >= _samples[^1].Time)
        {
            from = to = _samples[^1];
        }
        else
        {
            var index = 0;

            while (index < _samples.Count - 2 && _samples[index + 1].Time < renderTime)
            {
                index++;
            }

            from = _samples[index];
            to = _samples[index + 1];
        }

        var t = from.Time >= to.Time
            ? 1f
            : MathHelper.Clamp((float)((renderTime - from.Time) / (to.Time - from.Time)), 0f, 1f);

        RenderPosition = Vector3.Lerp(from.Position, to.Position, t);

        var viewYaw = MeshGeometry.LerpAngle(from.Yaw, to.Yaw, t);
        var viewPitch = MathHelper.Lerp(from.Pitch, to.Pitch, t);

        var dx = to.Position.X - from.Position.X;
        var dz = to.Position.Z - from.Position.Z;
        var sampleDelta = Math.Max(to.Time - from.Time, 1e-4);
        var speed = MathF.Sqrt(dx * dx + dz * dz) / (float)sampleDelta;

        var targetBodyYaw = speed > 0.25f
            ? MeshGeometry.YawFromDirection(new Vector3(dx, 0f, dz))
            : viewYaw;
        var smoothing = 1f - MathF.Exp(-12f * deltaTime);

        BodyYaw = MeshGeometry.LerpAngle(BodyYaw, targetBodyYaw, smoothing);
        HeadYaw = viewYaw;

        var relativeYaw = MathHelper.WrapAngle(HeadYaw - BodyYaw);

        if (relativeYaw > MaxHeadTurn)
        {
            HeadYaw = BodyYaw + MaxHeadTurn;
        }
        else if (relativeYaw < -MaxHeadTurn)
        {
            HeadYaw = BodyYaw - MaxHeadTurn;
        }

        HeadPitch = MathHelper.Clamp(viewPitch, -1f, 1f);

        var intensity = MathHelper.Clamp(speed / 6f, 0f, 1f);
        _walkPhase += deltaTime * (2f + speed * 1.5f) * intensity;
        Swing = MathF.Sin(_walkPhase) * 0.7f * intensity;
        Bob = MathF.Abs(MathF.Sin(_walkPhase)) * 0.05f * intensity;
    }

    public void Dispose()
    {
        Torso.Dispose();
        Head.Dispose();
        LeftArm.Dispose();
        RightArm.Dispose();
        LeftLeg.Dispose();
        RightLeg.Dispose();
    }

    private static PrimitiveMesh<VertexPositionColor> CreatePart(
        GraphicsDevice device,
        Vector3 min,
        Vector3 size,
        Color color)
    {
        var vertices = new List<VertexPositionColor>();
        var indices = new List<int>();

        MeshGeometry.AddBox(vertices, indices, Vector3.Zero, min, size, color);
        return new PrimitiveMesh<VertexPositionColor>(device, vertices, indices);
    }

    private readonly struct Sample
    {
        public Sample(double time, Vector3 position, float yaw, float pitch)
        {
            Time = time;
            Position = position;
            Yaw = yaw;
            Pitch = pitch;
        }

        public double Time { get; }

        public Vector3 Position { get; }

        public float Yaw { get; }

        public float Pitch { get; }
    }
}
