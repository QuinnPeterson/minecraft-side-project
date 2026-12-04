using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Minecraft.Shared.Worlds;

namespace Minecraft.Client.Rendering;

/// <summary>
/// Day/night sky: a full-screen gradient quad plus a sun or moon disc that
/// follows the current time of day. Replaces the plain clear colour while
/// the world is being drawn.
/// </summary>
public sealed class SkyRenderer : IDisposable
{
    private readonly Texture2D _gradient;
    private readonly Texture2D _celestialBody;

    private double _lastSkyHour = -1.0;
    private float _lastSunset = -1f;

    public SkyRenderer(GraphicsDevice device)
    {
        _gradient = BuildGradientTexture(device);
        _celestialBody = BuildCelestialTexture(device);
    }

    /// <summary>Current sky colour, driven by the day/night cycle.</summary>
    public static Color ColorAt(double timeOfDay)
    {
        var hours = (float)Math.Clamp(timeOfDay, 0.0, 24.0);
        var daylight = Daylight.Level(hours);
        var sunset = Daylight.SunsetStrength(hours);
        var baseColor = Color.Lerp(new Color(8, 12, 34, 255), new Color(135, 206, 235, 255), daylight);
        return Color.Lerp(baseColor, new Color(238, 126, 74, 255), sunset * 0.55f);
    }

    public void Draw(
        SpriteBatch spriteBatch,
        Matrix view,
        Matrix projection,
        Vector3 cameraForward,
        Vector3 eyePosition,
        double timeOfDay,
        byte dimension)
    {
        if (dimension == (byte)Dimension.Nether)
        {
            return;
        }

        var viewport = spriteBatch.GraphicsDevice.Viewport;
        var width = viewport.Width;
        var height = viewport.Height;

        var hours = Math.Clamp(timeOfDay, 0.0, 24.0);
        var sunAngle = (hours - 6.0) / 24.0 * Math.PI * 2.0;
        var elevation = Daylight.SunElevation((float)hours);
        var daylight = Daylight.Level((float)hours);
        var sunset = Daylight.SunsetStrength((float)hours);

        if (Math.Floor(timeOfDay) != _lastSkyHour || Math.Abs(sunset - _lastSunset) > 0.02f)
        {
            RebuildGradient(daylight, sunset);
            _lastSkyHour = Math.Floor(timeOfDay);
            _lastSunset = sunset;
        }

        // The gradient already contains the night/day colours, so draw it unmodified.
        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        spriteBatch.Draw(_gradient, new Rectangle(0, 0, width, height), Color.White);
        spriteBatch.End();

        // The celestial bodies travel opposite arcs across the sky. The arcs
        // are tilted toward -Z (the spawn view direction) so they are actually
        // visible while looking around instead of always being off to the side.
        var sunDirection = Vector3.Normalize(new Vector3(
            (float)Math.Cos(sunAngle) * 0.55f,
            elevation * 0.25f,
            -0.9f));

        var isDay = daylight > 0.05f;
        var bodyDirection = isDay
            ? sunDirection
            : Vector3.Normalize(new Vector3(-sunDirection.X, -sunDirection.Y * 0.6f, -0.9f));
        var bodyTint = isDay
            ? Color.Lerp(new Color(255, 245, 205), new Color(255, 150, 80), sunset)
            : new Color(225, 230, 255);

        // Do not draw a body that is behind the camera: perspective projection
        // of a point behind the near plane lands at mirrored screen coordinates.
        if (Vector3.Dot(bodyDirection, cameraForward) <= 0f)
        {
            return;
        }

        var bodyPosition = eyePosition + bodyDirection * 160f;
        var clip = Vector4.Transform(bodyPosition, view * projection);
        if (clip.W <= 0f)
        {
            return;
        }

        var ndc = new Vector3(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);
        var bodyScreen = new Vector3(
            (ndc.X + 1f) * 0.5f * width,
            (1f - ndc.Y) * 0.5f * height,
            ndc.Z);

        var bodyRadius = (int)Math.Clamp(Math.Min(width, height) / 14f, 16f, 96f);

        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        spriteBatch.Draw(_celestialBody, new Rectangle(
            (int)Math.Round(bodyScreen.X - bodyRadius / 2f),
            (int)Math.Round(bodyScreen.Y - bodyRadius / 2f),
            bodyRadius,
            bodyRadius), bodyTint);
        spriteBatch.End();
    }

    public void Dispose()
    {
        _gradient.Dispose();
        _celestialBody.Dispose();
    }

    /// <summary>Force the gradient texture to rebuild on the next draw.</summary>
    public void Invalidate()
    {
        _lastSkyHour = -1.0;
        _lastSunset = -1f;
    }

    private void RebuildGradient(float daylight, float sunset)
    {
        var top = Color.Lerp(new Color(8, 12, 34, 255), new Color(135, 206, 235, 255), daylight);
        var horizon = Color.Lerp(new Color(30, 34, 52, 255), new Color(255, 250, 230, 255), daylight);

        // Dawn and dusk wash the upper sky violet and the horizon warm orange.
        var sunsetTop = new Color(72, 48, 96, 255);
        var sunsetHorizon = new Color(255, 138, 72, 255);
        top = Color.Lerp(top, sunsetTop, sunset * 0.45f);
        horizon = Color.Lerp(horizon, sunsetHorizon, sunset * 0.9f);

        var skyPixels = new Color[256 * 256];
        for (var y = 0; y < 256; y++)
        {
            var t = (float)y / 255f;
            var color = Color.Lerp(top, horizon, t);

            if (sunset > 0f)
            {
                // A soft warm band just above the horizon, like low sun glow.
                var band = MathF.Exp(-MathF.Pow((t - 0.82f) / 0.22f, 2f)) * sunset;
                color = Color.Lerp(color, new Color(255, 178, 112, 255), band * 0.45f);
            }

            for (var x = 0; x < 256; x++)
            {
                skyPixels[y * 256 + x] = color;
            }
        }

        _gradient.SetData(skyPixels);
    }

    /// <summary>Vertical sky gradient used by the day/night skybox.</summary>
    private static Texture2D BuildGradientTexture(GraphicsDevice device)
    {
        var texture = new Texture2D(device, 256, 256, false, SurfaceFormat.Color);
        var pixels = new Color[256 * 256];

        for (var y = 0; y < 256; y++)
        {
            var t = (float)y / 255f;
            var top = new Color((byte)8, (byte)12, (byte)34, (byte)255);
            var horizon = new Color((byte)135, (byte)206, (byte)235, (byte)255);

            for (var x = 0; x < 256; x++)
            {
                pixels[y * 256 + x] = Color.Lerp(top, horizon, t);
            }
        }

        texture.SetData(pixels);
        return texture;
    }

    /// <summary>
    /// Radial glow texture for the sun/moon disc: solid core with a short soft
    /// rim, so the small on-screen disc reads as a circle rather than a faded square.
    /// </summary>
    private static Texture2D BuildCelestialTexture(GraphicsDevice device)
    {
        var texture = new Texture2D(device, 256, 256, false, SurfaceFormat.Color);
        var pixels = new Color[256 * 256];

        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                var dx = x - 127.5f;
                var dy = y - 127.5f;
                var dist = MathF.Sqrt(dx * dx + dy * dy) / 128f;
                var alpha = dist <= 0.72f ? 1f : Math.Clamp((1f - dist) / 0.28f, 0f, 1f);
                var shade = (byte)(alpha * 255);
                pixels[y * 256 + x] = new Color(shade, shade, shade, (byte)255);
            }
        }

        texture.SetData(pixels);
        return texture;
    }
}
