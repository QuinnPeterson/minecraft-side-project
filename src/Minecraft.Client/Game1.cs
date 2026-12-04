using System;
using System.Collections.Generic;
using System.Diagnostics;
using LetsCreateNetworkGame.OpenGL.Manager;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Minecraft.Client.Entities;
using Minecraft.Client.Inventory;
using Minecraft.Client.Player;
using Minecraft.Client.Players;
using Minecraft.Client.Rendering;
using Minecraft.Client.Server;
using Minecraft.Client.UI;
using Minecraft.Client.Worlds;
using Minecraft.Shared.Net;
using Minecraft.Shared.Worlds;
using NetworkPosition = LetsCreateNetworkGame.OpenGL.Library.Position;

namespace Minecraft.Client;

/// <summary>
/// The playable client. This class owns the game loop and nothing else: the
/// world copy, player physics, block editing, inventory, HUD, menus, and
/// rendering all live in their own folders and are wired together here.
/// </summary>
public class Game1 : Game
{
    private const int ChunkMeshBudgetPerFrame = 6;

    private readonly GraphicsDeviceManager _graphics;
    private readonly ManagerNetwork _network;

    private readonly ClientWorldState _worldState = new();
    private readonly EntityTracker _entities = new();
    private readonly PlayerInventory _inventory = new();

    private readonly MainMenuScreen _mainMenu = new();
    private readonly WorldCreateScreen _worldCreate = new();
    private readonly InventoryScreen _inventoryScreen = new();

    private PlayerController _player = null!;
    private BlockInteractor _interactor = null!;
    private RemotePlayerManager _remotePlayers = null!;
    private SkyRenderer _sky = null!;
    private EntityRenderer _entityRenderer = null!;
    private BlockOverlayRenderer _overlay = null!;
    private HudRenderer _hud = null!;

    private BasicEffect _texturedEffect = null!;
    private BasicEffect _colorEffect = null!;
    private Texture2D _atlasTexture = null!;
    private CloudLayer _clouds = null!;

    private SpriteBatch _spriteBatch = null!;
    private SpriteFont _font = null!;
    private Texture2D _pixel = null!;

    private Process? _serverProcess;
    private bool _networkStarted;

    private double _timeOfDay = 12.0;
    private double _networkTime;

    private int _fps;
    private int _frameCount;
    private double _fpsTimer;

    private bool _kicked;
    private bool _paused;
    private bool _inventoryOpen;
    private GameState _state = GameState.MainMenu;
    private GameMode _mode = GameMode.Creative;

    private string _toast = string.Empty;
    private float _toastTimer;

    private KeyboardState _previousKeyboard;
    private MouseState _previousMouse;

    public Game1()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = false;

        _network = new ManagerNetwork(
            GameConfig.Host,
            GameConfig.Port,
            GameConfig.GroupId,
            CreateUsername());
    }

    protected override void Initialize()
    {
        _graphics.SynchronizeWithVerticalRetrace = true;
        IsFixedTimeStep = true;
        TargetElapsedTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);

        _graphics.PreferredBackBufferWidth = 1152;
        _graphics.PreferredBackBufferHeight = 648;
        _graphics.ApplyChanges();

        Window.AllowUserResizing = true;
        Window.Title = "Minecraft Client - connecting";

        base.Initialize();

        // Network is started when entering the Playing state.
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _font = Content.Load<SpriteFont>("UiFont");

        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        _atlasTexture = BlockAtlas.CreateTexture(GraphicsDevice);
        _clouds = new CloudLayer(GraphicsDevice);
        _sky = new SkyRenderer(GraphicsDevice);

        _texturedEffect = new BasicEffect(GraphicsDevice)
        {
            TextureEnabled = true,
            Texture = _atlasTexture,
            VertexColorEnabled = true,
            LightingEnabled = false,
            FogEnabled = true,
            FogColor = SkyRenderer.ColorAt(_timeOfDay).ToVector3(),
            FogStart = 90f,
            FogEnd = 200f,
        };

        _colorEffect = new BasicEffect(GraphicsDevice)
        {
            TextureEnabled = false,
            VertexColorEnabled = true,
            LightingEnabled = false,
            FogEnabled = false,
        };

        _player = new PlayerController(_worldState, _entities);
        _interactor = new BlockInteractor(
            _worldState, _player, _inventory, _entities, _network, ShowToast);
        _remotePlayers = new RemotePlayerManager(GraphicsDevice, _colorEffect);
        _entityRenderer = new EntityRenderer(GraphicsDevice, _colorEffect, _worldState);
        _overlay = new BlockOverlayRenderer(GraphicsDevice, _texturedEffect, _colorEffect, _atlasTexture);
        _hud = new HudRenderer(_spriteBatch, _font, _pixel, _atlasTexture, _inventoryScreen);

        _inventory.SelectSlot(0);
    }

    protected override void Update(GameTime gameTime)
    {
        var deltaTime = Math.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 0.1f);
        _networkTime = gameTime.TotalGameTime.TotalSeconds;

        var keyboard = Keyboard.GetState();
        var mouse = Mouse.GetState();

        if (_state == GameState.MainMenu)
        {
            ApplyMainMenu(_mainMenu.Update(keyboard, _previousKeyboard));
        }
        else if (_state == GameState.WorldCreate)
        {
            ApplyWorldCreate(_worldCreate.Update(keyboard, _previousKeyboard));
        }
        else
        {
            UpdatePlaying(deltaTime, keyboard, mouse);
        }

        _previousKeyboard = keyboard;
        _previousMouse = mouse;

        base.Update(gameTime);
    }

    private void UpdatePlaying(float deltaTime, KeyboardState keyboard, MouseState mouse)
    {
        HandleGlobalKeys(keyboard);
        ApplyServerMessages();

        _entities.DecayHurtTimers(deltaTime);

        if (_mode == GameMode.Survival)
        {
            _entities.RequestPickups(
                _player.Position + new Vector3(0, 1f, 0),
                entity => _interactor.IsOwnRecentDrop(entity.Position, _networkTime),
                _network.SendEntityPickup);
        }

        var captured = !_paused && !_inventoryOpen && !_kicked;

        if (captured)
        {
            _player.UpdateLook(IsActive, _kicked, ViewportCenter());
            _player.Update(deltaTime, keyboard, _mode);
            UpdateHotbarKeys(keyboard);
            _interactor.UpdateTarget();
            _interactor.UpdateBlockActions(
                mouse, _previousMouse, deltaTime, IsActive, _kicked, _mode, _networkTime);

            _network.SetLocalPosition(
                new NetworkPosition(
                    _player.Position.X, _player.Position.Y, _player.Position.Z,
                    _player.Yaw, _player.Pitch));
        }
        else if (_inventoryOpen && _inventoryScreen.HandleClick(
                     mouse, _previousMouse, GraphicsDevice.Viewport, _inventory, _mode,
                     ShowToast))
        {
            SetInventoryOpen(false);
        }

        if (_toastTimer > 0f)
        {
            _toastTimer -= deltaTime;
        }

        _remotePlayers.Update(_networkTime, deltaTime);

        if (_state == GameState.Playing)
        {
            _worldState.UpdateLighting(_timeOfDay, _networkTime);
        }

        if (_state == GameState.Playing && !_paused)
        {
            // One full day/night cycle per ten real minutes.
            _timeOfDay += deltaTime / 600.0;
        }

        if (_worldState.IsReady)
        {
            _worldState.RebuildDirtyChunks(GraphicsDevice, ChunkMeshBudgetPerFrame);
        }

        if (_state == GameState.Playing)
        {
            BlockAtlas.UpdateWaterAnimation(_atlasTexture, (float)_networkTime);
            BlockAtlas.UpdateFireAnimation(_atlasTexture, (float)_networkTime);
            BlockAtlas.UpdatePortalAnimation(_atlasTexture, (float)_networkTime);
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_state == GameState.MainMenu)
        {
            GraphicsDevice.Clear(MenuBackgroundColor);
            _mainMenu.Draw(_spriteBatch, _font, GraphicsDevice.Viewport);
            base.Draw(gameTime);
            return;
        }

        if (_state == GameState.WorldCreate)
        {
            GraphicsDevice.Clear(MenuBackgroundColor);
            _worldCreate.Draw(_spriteBatch, _font, GraphicsDevice.Viewport);
            base.Draw(gameTime);
            return;
        }

        DrawPlaying(gameTime);
        base.Draw(gameTime);
    }

    private static readonly Color MenuBackgroundColor = new(15, 15, 24);

    private void DrawPlaying(GameTime gameTime)
    {
        CountFrame(gameTime);

        var rotation = Matrix.CreateFromYawPitchRoll(_player.Yaw, _player.Pitch, 0);
        var eye = _player.Eye;
        var view = Matrix.CreateLookAt(eye, eye + rotation.Forward, Vector3.Up);
        var projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(70f),
            GraphicsDevice.Viewport.AspectRatio,
            0.1f,
            220f);

        var inNether = _worldState.Dimension == (byte)Dimension.Nether;
        var underwater = _player.IsEyeInWater();
        var fogColor = underwater
            ? GameConfig.UnderwaterColor
            : inNether
                ? new Color(90, 18, 12)
                : SkyRenderer.ColorAt(_timeOfDay);

        GraphicsDevice.Clear(fogColor);
        GraphicsDevice.SamplerStates[0] = SamplerState.PointClamp;
        GraphicsDevice.RasterizerState = RasterizerState.CullNone;

        _sky.Draw(_spriteBatch, view, projection, rotation.Forward, eye, _timeOfDay, _worldState.Dimension);

        _texturedEffect.View = view;
        _texturedEffect.Projection = projection;
        _texturedEffect.World = Matrix.Identity;
        _texturedEffect.FogColor = fogColor.ToVector3();
        _texturedEffect.FogStart = underwater ? 1f : inNether ? 20f : 90f;
        _texturedEffect.FogEnd = underwater ? 20f : inNether ? 110f : 200f;

        _colorEffect.View = view;
        _colorEffect.Projection = projection;

        // Opaque world.
        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;

        foreach (var chunk in _worldState.ChunkMeshes)
        {
            DrawWorldMesh(chunk.Opaque);
        }

        _remotePlayers.Draw();
        _entityRenderer.Draw(_entities.Entities);

        if (!inNether)
        {
            // Cloud plane: translucent, depth-tested, but never writes depth.
            GraphicsDevice.BlendState = BlendState.AlphaBlend;
            GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
            var cloudOffset = (float)(gameTime.TotalGameTime.TotalSeconds * 1.5 % 512.0);
            _clouds.Draw(GraphicsDevice, _texturedEffect, cloudOffset);
        }

        // Glass: separate mesh, drawn before translucent water.
        GraphicsDevice.BlendState = BlendState.AlphaBlend;
        GraphicsDevice.DepthStencilState = DepthStencilState.DepthRead;

        foreach (var chunk in _worldState.ChunkMeshes)
        {
            DrawWorldMesh(chunk.Glass);
        }

        // Transparent world, far chunks first so water blends over distant water.
        foreach (var chunk in _worldState.TransparentChunks(eye))
        {
            DrawWorldMesh(chunk);
        }

        GraphicsDevice.BlendState = BlendState.Opaque;
        GraphicsDevice.DepthStencilState = DepthStencilState.Default;

        DrawTargetOverlay();
        DrawHud(view, projection, rotation.Forward, eye, underwater);
    }

    /// <summary>Selection wireframe plus the survival break-progress cracks.</summary>
    private void DrawTargetOverlay()
    {
        if (!_interactor.HasTarget)
        {
            return;
        }

        _overlay.DrawSelection(
            _interactor.TargetX,
            _interactor.TargetY,
            _interactor.TargetZ,
            _interactor.BreakProgress,
            showProgress: _mode == GameMode.Survival);

        if (_mode == GameMode.Survival && _interactor.IsBreaking)
        {
            _overlay.DrawCrack(
                _interactor.TargetX,
                _interactor.TargetY,
                _interactor.TargetZ,
                _interactor.BreakProgress);
        }
    }

    private void DrawHud(Matrix view, Matrix projection, Vector3 forward, Vector3 eye, bool underwater)
    {
        var nameTags = new List<RemotePlayerLabel>(_remotePlayers.Visuals.Count);

        foreach (var visual in _remotePlayers.Visuals)
        {
            nameTags.Add(new RemotePlayerLabel(visual.Username, visual.RenderPosition, visual.Bob));
        }

        _hud.Draw(new HudState
        {
            Viewport = GraphicsDevice.Viewport,
            View = view,
            Projection = projection,
            Forward = forward,
            Eye = eye,
            Inventory = _inventory,
            Mode = _mode,
            GameState = _state,
            Paused = _paused,
            InventoryOpen = _inventoryOpen,
            Kicked = _kicked,
            Flying = _player.Flying,
            InWater = _player.InWater,
            Underwater = underwater,
            Health = _player.Health,
            Fps = _fps,
            Position = _player.Position,
            Username = _network.Username,
            Toast = _toast,
            ToastTimer = _toastTimer,
            NameTags = nameTags,
        });
    }

    private void DrawWorldMesh(PrimitiveMesh<VertexPositionColorTexture> mesh)
    {
        if (mesh.IndexCount == 0 || mesh.Vertices is null || mesh.Indices is null)
        {
            return;
        }

        _texturedEffect.World = Matrix.Identity;
        _texturedEffect.CurrentTechnique.Passes[0].Apply();

        GraphicsDevice.SetVertexBuffer(mesh.Vertices);
        GraphicsDevice.Indices = mesh.Indices;
        GraphicsDevice.DrawIndexedPrimitives(
            PrimitiveType.TriangleList,
            0,
            0,
            mesh.IndexCount / 3);
    }

    private void CountFrame(GameTime gameTime)
    {
        _frameCount++;
        _fpsTimer += gameTime.ElapsedGameTime.TotalSeconds;

        if (_fpsTimer >= 1.0)
        {
            _fps = _frameCount;
            _frameCount = 0;
            _fpsTimer -= 1.0;
        }
    }

    // ------------------------------------------------------------------
    // Screen flow
    // ------------------------------------------------------------------

    private void ApplyMainMenu(MainMenuAction action)
    {
        switch (action)
        {
            case MainMenuAction.PlayCreative:
                _mode = GameMode.Creative;
                EnterWorldCreate();
                break;

            case MainMenuAction.PlaySurvival:
                _mode = GameMode.Survival;
                EnterWorldCreate();
                break;

            case MainMenuAction.Quit:
                Exit();
                break;
        }
    }

    private void EnterWorldCreate()
    {
        _worldCreate.Reset(_mode);
        _state = GameState.WorldCreate;
    }

    private void ApplyWorldCreate(WorldCreateAction action)
    {
        switch (action)
        {
            case WorldCreateAction.Create:
                EnterPlaying();
                break;

            case WorldCreateAction.Back:
                _state = GameState.MainMenu;
                break;
        }
    }

    private void EnterPlaying()
    {
        // The form owns the mode while it is open; adopt it before starting.
        _mode = _worldCreate.Mode;

        // Pass seed via env var for the (already running or to-be-started) server.
        var seed = _worldCreate.WorldSeed;

        if (!string.IsNullOrWhiteSpace(seed) && int.TryParse(seed, out var parsed))
        {
            Environment.SetEnvironmentVariable("MINECRAFT_SEED", parsed.ToString());
        }

        try
        {
            _serverProcess = ServerLauncher.Launch(seed);
        }
        catch (Exception)
        {
            // Ignore server startup errors; the client will still attempt to connect.
        }

        if (!_networkStarted)
        {
            _network.Start();
            _networkStarted = true;
        }

        _state = GameState.Playing;
        _paused = false;
        _player.Flying = _mode == GameMode.Creative;

        if (_mode == GameMode.Survival)
        {
            _inventory.LoadSurvivalKit();
            _player.Health = 20;
        }

        CaptureMouse();
    }

    // ------------------------------------------------------------------
    // Server message pump
    // ------------------------------------------------------------------

    private void ApplyServerMessages()
    {
        while (_network.Statuses.TryDequeue(out var status))
        {
            if (!_kicked)
            {
                Window.Title = $"Minecraft Client - {status}";
            }
        }

        while (_network.WorldInfos.TryDequeue(out var info))
        {
            InitializeWorld(info);
        }

        while (_network.TimeUpdates.TryDequeue(out var hours))
        {
            SetTimeOfDay(hours);
        }

        while (_network.Chunks.TryDequeue(out var chunk))
        {
            _worldState.ApplyChunk(chunk);
        }

        while (_network.Changes.TryDequeue(out var change))
        {
            _worldState.ApplyBlockChange(change);
        }

        while (_network.PlayerLists.TryDequeue(out var players))
        {
            _remotePlayers.Sync(players, _network.Username, _worldState.Dimension, _networkTime);
        }

        while (_network.PlayerUpdates.TryDequeue(out var playerUpdate))
        {
            _remotePlayers.Apply(playerUpdate, _network.Username, _worldState.Dimension, _networkTime);
        }

        while (_network.EntitySpawns.TryDequeue(out var snapshot))
        {
            _entities.Spawn(snapshot);
        }

        while (_network.EntityUpdates.TryDequeue(out var update))
        {
            _entities.ApplyUpdate(update.Id, update.X, update.Y, update.Z, update.Yaw);
        }

        while (_network.EntityHits.TryDequeue(out var hitId))
        {
            _entities.ApplyHit(hitId);
        }

        while (_network.EntityRemoves.TryDequeue(out var removeId))
        {
            // A removal this client asked for is a pickup: bank the item.
            if (_entities.Remove(removeId, out var removed) &&
                _mode == GameMode.Survival &&
                removed is not null)
            {
                _inventory.Add(removed.Data);
            }
        }

        while (_network.Kicks.TryDequeue(out var username))
        {
            if (!string.Equals(username, _network.Username, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _kicked = true;
            SetPaused(true);
            Window.Title = "Minecraft Client - kicked from server";
            _remotePlayers.Clear();
        }
    }

    private void InitializeWorld(WorldInfo info)
    {
        _worldState.Initialize(info, _networkTime);
        _player.ResetForWorld(new Vector3(info.SpawnX + 0.5f, info.SpawnY, info.SpawnZ + 0.5f));
        _interactor.Reset();
        _entities.Clear();
        _remotePlayers.Clear();
        _network.ClearWorldQueues();

        var worldName = _worldState.Dimension == (byte)Dimension.Nether ? "Nether" : "Overworld";
        Window.Title =
            $"Minecraft Client - {worldName} {info.SizeX}x{info.SizeY}x{info.SizeZ} (seed {info.Seed})";
    }

    private void SetTimeOfDay(double hours)
    {
        _timeOfDay = Math.Clamp(hours, 0.0, 24.0);
        _worldState.RequestRelight();
        _sky.Invalidate();
        ShowToast($"Time: {_timeOfDay:0.0}:00");
    }

    // ------------------------------------------------------------------
    // Input and window chrome
    // ------------------------------------------------------------------

    private void HandleGlobalKeys(KeyboardState keyboard)
    {
        if (Pressed(keyboard, Keys.Escape))
        {
            if (_inventoryOpen)
            {
                SetInventoryOpen(false);
            }
            else if (!_kicked)
            {
                SetPaused(!_paused);
            }
        }

        if (Pressed(keyboard, Keys.Q) && (_paused || _kicked))
        {
            Exit();
            return;
        }

        if (Pressed(keyboard, Keys.E) && !_paused && !_kicked)
        {
            SetInventoryOpen(!_inventoryOpen);
        }
    }

    private void UpdateHotbarKeys(KeyboardState keyboard)
    {
        for (var i = 0; i < GameConfig.HotbarSlots; i++)
        {
            if (Pressed(keyboard, (Keys)((int)Keys.D1 + i)))
            {
                _inventory.SelectSlot(i);
                ShowToast(GameConfig.ItemName(_inventory.SelectedItem));
            }
        }

        if (Pressed(keyboard, Keys.F) && _player.ToggleFly(_mode))
        {
            ShowToast(_player.Flying ? "Flying" : "Walking");
        }
    }

    private bool Pressed(KeyboardState keyboard, Keys key) =>
        keyboard.IsKeyDown(key) && !_previousKeyboard.IsKeyDown(key);

    private void SetPaused(bool paused)
    {
        _paused = paused;
        ReleaseMouse();

        if (!paused && !_inventoryOpen)
        {
            CaptureMouse();
        }
    }

    private void SetInventoryOpen(bool open)
    {
        _inventoryOpen = open;
        ReleaseMouse();

        if (!open && !_paused)
        {
            CaptureMouse();
        }
    }

    private void CaptureMouse()
    {
        IsMouseVisible = false;
        _previousMouse = Mouse.GetState();
        _player.ResetMouseCentering();
    }

    private void ReleaseMouse()
    {
        IsMouseVisible = true;
        _previousMouse = Mouse.GetState();
        _player.ResetMouseCentering();
    }

    private Point ViewportCenter() => new(
        GraphicsDevice.Viewport.Width / 2,
        GraphicsDevice.Viewport.Height / 2);

    private void ShowToast(string text)
    {
        _toast = text;
        _toastTimer = 2.2f;
    }

    /// <summary>Derive a short player name from the OS user plus a random tag.</summary>
    private static string CreateUsername()
    {
        var prefix = string.IsNullOrWhiteSpace(Environment.UserName)
            ? "player"
            : new string(Array.FindAll(Environment.UserName.ToCharArray(), char.IsLetterOrDigit));

        if (string.IsNullOrEmpty(prefix))
        {
            prefix = "player";
        }

        var suffix = Random.Shared.Next(1000, 9999).ToString();
        var maxPrefix = Math.Min(prefix.Length, 16 - suffix.Length);
        return prefix[..maxPrefix] + suffix;
    }

    // ------------------------------------------------------------------
    // Lifetime
    // ------------------------------------------------------------------

    protected override void UnloadContent()
    {
        _remotePlayers.Clear();
        _worldState.ClearChunkMeshes();
        _overlay.Dispose();
        _sky.Dispose();

        _texturedEffect?.Dispose();
        _colorEffect?.Dispose();
        _pixel?.Dispose();
        _spriteBatch?.Dispose();

        base.UnloadContent();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _network.Dispose();

            try
            {
                if (_serverProcess is { HasExited: false })
                {
                    _serverProcess.Kill();
                    _serverProcess.WaitForExit(2000);
                }
            }
            catch
            {
                // Ignore cleanup errors.
            }
        }

        base.Dispose(disposing);
    }
}
