#region Includes
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Collections.Generic;
using ImGuiNET;
using ImGuiNET.SampleProgram.XNA;
using ZeEngine.Content;
using ZeEngine.Graphics;
using ZeEngine.Scenes;
using ZeEngine.Input;
using ZeEngine.Audio;
using ZeEngine.Networking;
using ZeEngine.Saves;
using ZeEngine.Achievements;
#endregion

namespace ZeEngine;

public class Core : Game
{
    /// <summary>  
    /// The material that is used when changing scenes  
    /// </summary>  
    public static Material SceneTransitionMaterial { get; private set; }

    /// <summary>  
    /// Gets a runtime generated 1x1 pixel texture.  
    /// </summary>  
    public static Texture2D Pixel { get; private set; }

    internal static Core s_instance;

    /// <summary>
    /// Gets a reference to the Core instance.
    /// </summary>
    public static Core Instance => s_instance;

    // The scene stack. Index 0 is the base scene (what ChangeScene sets); anything above it was pushed on top
    // of it (pause menu, dialog). The last item is the scene the player is interacting with.
    private static readonly List<Scene> s_scenes = new();

    // Push/pop requests made while scenes are updating, applied once the update loop is finished.
    private static readonly Queue<Action> s_pendingStackChanges = new();

    // The next base scene to switch to, if there is one.
    private static Scene s_nextScene;

    /// <summary>
    /// Gets the graphics device manager to control the presentation of graphics.
    /// </summary>
    public static GraphicsDeviceManager Graphics { get; private set; }

    /// <summary>
    /// Gets the graphics device used to create graphical resources and perform primitive rendering.
    /// </summary>
    public static new GraphicsDevice GraphicsDevice { get; private set; }

    /// <summary>
    /// Gets the sprite batch used for all 2D rendering.
    /// </summary>
    public static SpriteBatch SpriteBatch { get; private set; }

    /// <summary>
    /// Gets the content manager used to load global assets.
    /// </summary>
    public static new ContentManager Content { get; private set; }

    /// <summary>  
    /// Gets the content manager that can load global assets from the SharedContent folder.  
    /// </summary>  
    public static ContentManager SharedContent { get; private set; }


    /// <summary>
    /// Gets a reference to the input management system.
    /// </summary>
    public static InputManager Input { get; private set; }

    /// <summary>
    /// Gets or Sets a value that indicates if the game should exit when the esc key on the keyboard is pressed.
    /// </summary>
    public static bool ExitOnEscape { get; set; }

    /// <summary>
    /// Gets a reference to the audio control system.
    /// </summary>
    public static AudioController Audio { get; private set; }

    /// <summary>  
    /// Gets the ImGui renderer used for debug UIs.  
    /// </summary>  
    public static ImGuiRenderer ImGuiRenderer { get; private set; }

    /// <summary>
    /// Gets whether the ImGui debug UI can run on this platform. ImGui.NET only ships native
    /// libraries for desktop operating systems, so it is unavailable on Android and iOS.
    /// When false, <see cref="ImGuiRenderer"/> is null.
    /// </summary>
    public static bool IsImGuiSupported => !IsMobile;

    /// <summary>True on Android and iOS.</summary>
    public static bool IsMobile => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>  
    /// A set of grayscale gradient textures to use as transition guides  
    /// </summary>  
    public static List<Texture2D> SceneTransitionTextures { get; private set; }

    /// <summary>  
    /// The current transition between scenes  
    /// </summary>  
    public static SceneTransition SceneTransition { get; protected set; } = SceneTransition.Open(1000);

    /// <summary>  
    /// The material that draws point lights  
    /// </summary>  
    public static Material PointLightMaterial { get; private set; }

    /// <summary>  
    /// The material that combines the various off screen textures  
    /// </summary>  
    public static Material DeferredCompositeMaterial { get; private set; }

    public static Material DeferredSpriteMaterial { get; private set; }

    public static Texture2D FlatNormalMap { get; private set; }

    /// <summary>  
    /// The  material that draws shadow hulls  
    /// </summary>  
    public static Material ShadowHullMaterial { get; private set; }

    /// <summary>
    /// The achievements: define them once, then call <c>Unlock</c> / <c>AddProgress</c> from gameplay. Saved
    /// to disk, shown as a popup, and passed on to Steam when a provider is added. See <see cref="AchievementService"/>.
    /// </summary>
    public static AchievementService Achievements { get; } = new AchievementService();

    /// <summary>The "Achievement unlocked" popup. Set <c>Enabled</c> to false to turn it off.</summary>
    public static AchievementToasts AchievementToasts { get; } = new AchievementToasts();

    public static NetworkManager Network { get; private set; }

    public static bool ShowInputDebug { get; set; }

    /// <summary>
    /// Reads a plain text file that the content project ships with <c>/copy:</c> (JSON, for example), the same way
    /// the atlas and map loaders do. <paramref name="fileName"/> is relative to the content folder, e.g.
    /// "data/achievements.json". Returns null when there is no such file.
    /// </summary>
    public static string ReadContentText(string fileName)
    {
        try
        {
            using var stream = TitleContainer.OpenStream(System.IO.Path.Combine(Content.RootDirectory, fileName));
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (System.IO.FileNotFoundException) { return null; }
        catch (System.IO.DirectoryNotFoundException) { return null; }
    }
    public static LanDiscovery Discovery { get; private set; }

    // resize event to notify subscribers when the window is resized
    public static event Action<int, int> Resized;
    private bool _resizing;
    public static NineSlice PanelSlice { get; private set; }

    /// <summary>
    /// The virtual resolution. Call <c>Screen.SetDesignResolution(w, h, mode)</c> once at startup to have the
    /// game drawn at a fixed size and scaled to fit the window. Off by default.
    /// </summary>
    public static VirtualScreen Screen { get; } = new VirtualScreen();

    /// <summary>The player's current options (a shortcut for <c>OptionsService.Instance.Current</c>).</summary>
    public static GameOptions Options => OptionsService.Instance.Current;

    /// <summary>
    /// A font the engine may use for small overlays (the FPS counter, touch button labels). Set it in your
    /// game's LoadContent. When null those overlays simply skip their text.
    /// </summary>
    public static SpriteFont OverlayFont { get; set; }

    /// <summary>Draw a frames-per-second counter in the corner. Driven by the Show FPS option.</summary>
    public static bool ShowFps { get; set; }

    /// <summary>
    /// The player's game-speed setting (1 = normal). Multiply your gameplay frame time by this, or call
    /// <see cref="ScaledDelta"/>. Menus should use the unscaled time.
    /// </summary>
    public static float TimeScale { get; set; } = 1f;

    /// <summary>The frame time in seconds with <see cref="TimeScale"/> applied.</summary>
    public static float ScaledDelta(GameTime gameTime) => (float)gameTime.ElapsedGameTime.TotalSeconds * TimeScale;

    /// <summary>Real window (back buffer) width in pixels. Unlike <c>Viewport</c>, correct at any time.</summary>
    public static int WindowWidth => GraphicsDevice?.PresentationParameters.BackBufferWidth ?? Graphics?.PreferredBackBufferWidth ?? 1;

    /// <summary>Real window (back buffer) height in pixels.</summary>
    public static int WindowHeight => GraphicsDevice?.PresentationParameters.BackBufferHeight ?? Graphics?.PreferredBackBufferHeight ?? 1;

    /// <summary>The scene on top of the stack, the one the player is interacting with.</summary>
    public static Scene ActiveScene => s_scenes.Count > 0 ? s_scenes[^1] : null;

    /// <summary>How many scenes are on the stack (1 normally, more while overlays are open).</summary>
    public static int SceneCount => s_scenes.Count;

    /// <summary>Raised when the window gains (true) or loses (false) focus. Use it to pause the game.</summary>
    public static event Action<bool> FocusChanged;

    private bool _mutedByFocusLoss;
    private double _fpsTimer;
    private int _fpsFrames;
    private int _fps;

    
    

    /// <summary>
    /// Creates a new Core instance.
    /// </summary>
    /// <param name="title">The title to display in the title bar of the game window.</param>
    /// <param name="width">The initial width, in pixels, of the game window.</param>
    /// <param name="height">The initial height, in pixels, of the game window.</param>
    /// <param name="fullScreen">Indicates if the game should start in fullscreen mode.</param>
    // public Core(string title, int width, int height, bool fullScreen)
    // {
    //     // Ensure that multiple cores are not created.
    //     if (s_instance != null)
    //     {
    //         throw new InvalidOperationException($"Only a single Core instance can be created");
    //     }

    //     // Store reference to engine for global member access.
    //     s_instance = this;

    //     // Saves and options live in a folder named after the game. Override SaveManager.GameName in your
    //     // game's constructor if you want a different folder name.
    //     SaveManager.GameName = SanitizeFolderName(title);

    //     // Create a new graphics device manager.
    //     Graphics = new GraphicsDeviceManager(this);

    //     // Set the graphics defaults.
    //     Graphics.PreferredBackBufferWidth = width;
    //     Graphics.PreferredBackBufferHeight = height;
    //     Graphics.IsFullScreen = fullScreen;

    //     // Apply the graphic presentation changes.
    //     Graphics.ApplyChanges();

    //     Screen.Refresh(width, height);

    //     // Set the window title.
    //     Window.Title = title;

    //     // Set the core's content manager to a reference of the base Game's
    //     // content manager.
    //     Content = base.Content;

    //     // Set the root directory for content.
    //     Content.RootDirectory = "Content";

    //     // Set the core's shared content manager, pointing to the SharedContent folder.
    //     SharedContent = new ContentManager(Services, "SharedContent");

    //     // Mouse is visible by default.
    //     IsMouseVisible = true;

    //     ExitOnEscape = true;

    //     // Resizable windows only exist on desktop.
    //     // Resizable windows only exist on desktop.
    //     if (!IsMobile) Window.AllowUserResizing = true;

    //     // On desktop the player drags the window; on a phone the screen turns. Either way the back buffer has to
    //     // follow the size of the window.
    //     Window.ClientSizeChanged += OnClientSizeChanged;

    //     if (IsMobile)
    //     {
    //         var display = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
    //         width = display.Width;
    //         height = display.Height;
    //         fullScreen = true;
    //     }
    // }
    public Core(string title, int width, int height, bool fullScreen)
    {
        if (s_instance != null)
            throw new InvalidOperationException("Only a single Core instance can be created");

        s_instance = this;
        SaveManager.GameName = SanitizeFolderName(title);

        Graphics = new GraphicsDeviceManager(this);

        // On mobile, ignore the requested size and use the device's screen.
        if (IsMobile)
        {
            var display = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
            width = display.Width;
            height = display.Height;
            fullScreen = true;

            Graphics.SupportedOrientations =
                DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            // Use DisplayOrientation.Portrait for a portrait game.
        }

        Graphics.PreferredBackBufferWidth = width;
        Graphics.PreferredBackBufferHeight = height;
        Graphics.IsFullScreen = fullScreen;
        Graphics.ApplyChanges();

        Screen.Refresh(width, height);

        Window.Title = title;
        Content = base.Content;
        Content.RootDirectory = "Content";
        SharedContent = new ContentManager(Services, "SharedContent");

        IsMouseVisible = true;
        ExitOnEscape = true;

        if (!IsMobile) Window.AllowUserResizing = true;
        Window.ClientSizeChanged += OnClientSizeChanged;
    }

    protected override void Initialize()
    {
        base.Initialize();

        Achievements.Unlocked += AchievementToasts.Enqueue;

        Input = new InputManager();

        // Let the game define its input actions (and touch layout) before the saved options are applied,
        // so rebound keys land on actions that already exist.
        ConfigureInput(Input);

        Audio = new AudioController();
        Network = new NetworkManager();
        // in Initialize(), after Network = new NetworkManager();
        Discovery = new LanDiscovery();

        // Load the player's options. The first time the game runs there is no options file yet, so start from
        // what the game itself asked for (the size passed to the constructor) instead of the option defaults.
        var options = OptionsService.Instance;
        if (!options.LoadedFromFile)
        {
            options.Current.ResolutionWidth = Graphics.PreferredBackBufferWidth;
            options.Current.ResolutionHeight = Graphics.PreferredBackBufferHeight;
            options.Current.WindowMode = Graphics.IsFullScreen ? WindowMode.Fullscreen : WindowMode.Windowed;
        }

        // Make the options do something now, and again whenever they change.
        options.OptionsChanged += OptionsApplier.Apply;
        OptionsApplier.Apply(options.Current);
    }

    /// <summary>
    /// Override to define your input actions and touch controls layout. Runs once at startup, after the input
    /// system exists and before the player's saved options (including rebound keys) are applied.
    /// </summary>
    protected virtual void ConfigureInput(InputManager input) { }

    protected override void LoadContent()  
    {  

        // Set the core's graphics device to a reference of the base Game's
        // graphics device.
        GraphicsDevice = base.GraphicsDevice;

        // in LoadContent(), after GraphicsDevice is assigned
        PanelSlice = NineSlice.CreatePanel(GraphicsDevice); 

        // Create the sprite batch instance.
        SpriteBatch = new SpriteBatch(GraphicsDevice);

        // Create the ImGui renderer (desktop only, see IsImGuiSupported).
        if (IsImGuiSupported)
        {
            ImGuiRenderer = new ImGuiRenderer(this);
            ImGuiRenderer.RebuildFontAtlas();
        }

        Pixel = new Texture2D(GraphicsDevice, 1, 1);
        Pixel.SetData(new Color[]{ Color.White });

          

        SceneTransitionMaterial = SharedContent.WatchMaterial("effects/sceneTransitionEffect");  
        SceneTransitionMaterial.SetParameter("EdgeWidth", .05f);
        SceneTransitionMaterial.IsDebugVisible = true;

        SceneTransitionTextures = new List<Texture2D>();
        SceneTransitionTextures.Add(SharedContent.Load<Texture2D>("images/angled"));
        SceneTransitionTextures.Add(SharedContent.Load<Texture2D>("images/concave"));
        SceneTransitionTextures.Add(SharedContent.Load<Texture2D>("images/radial"));
        SceneTransitionTextures.Add(SharedContent.Load<Texture2D>("images/ripple"));

        PointLightMaterial = SharedContent.WatchMaterial("effects/pointLightEffect");
        PointLightMaterial.IsDebugVisible = true;

        // Draws sprites into the color buffer and the normal buffer at once (see LightingSystem.BeginSprites).
        DeferredSpriteMaterial = SharedContent.WatchMaterial("effects/deferredSpriteEffect");
        DeferredSpriteMaterial.IsDebugVisible = true;

        // The normal map for sprites that have none: every pixel faces the viewer.
        FlatNormalMap = new Texture2D(GraphicsDevice, 1, 1);
        FlatNormalMap.SetData(new[] { new Color(128, 128, 255, 255) });

        DeferredCompositeMaterial = SharedContent.WatchMaterial("effects/deferredCompositeEffect");
        DeferredCompositeMaterial.IsDebugVisible = true;

        ShadowHullMaterial = SharedContent.WatchMaterial("effects/shadowHullEffect");
        ShadowHullMaterial.IsDebugVisible = true;

        base.LoadContent();
    }


    protected override void UnloadContent()
    {
        // Write achievement progress and close the platform connections (Steam).
        Achievements.Dispose();

        // Dispose of the audio controller.
        Audio.Dispose();
        Network?.Dispose();
        // in UnloadContent()
        Discovery?.Dispose();
        Screen.Dispose();
        FlatNormalMap?.Dispose();
        
        base.UnloadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        // Tell the virtual screen how big the window is first, so mouse and touch positions convert correctly.
        Screen.Refresh(WindowWidth, WindowHeight);

        // The on-screen touch controls are shown on touch devices, in scenes that ask for them.
        Input.TouchControls.Active = Options.ShowTouchControls
            && (IsMobile || Input.Touch.IsAvailable || Input.Touch.EmulateWithMouse)
            && ActiveScene is { UsesTouchControls: true };

        // Update the input manager.
        Input.Update(gameTime);

        // Deliver queued network events and messages, on the game thread.
        Network.Update();

        // Update the audio controller.
        Audio.Update();

        // Achievements: pump the platforms (Steam callbacks), save pending progress, advance the popup.
        double realSeconds = gameTime.ElapsedGameTime.TotalSeconds;
        Achievements.Update(realSeconds);
        AchievementToasts.Update(realSeconds);

        // if (ExitOnEscape && Input.Keyboard.WasKeyJustPressed(Keys.Escape))
        // {
        //     Exit();
        // }
        // if there is a next scene waiting to be switch to, then transition
        // to that scene.
        if (s_nextScene != null && SceneTransition.IsComplete)
        {
            TransitionScene();
        }

        ApplyPendingStackChanges();

        // Update the top scene, and keep going down the stack for as long as the scenes above let the ones
        // below keep running. Push/pop calls made by a scene wait until this loop is done.
        for (int i = s_scenes.Count - 1; i >= 0; i--)
        {
            Scene scene = s_scenes[i];
            scene.Update(gameTime);
            if (scene.PausesScenesBelow) break;
        }

        ApplyPendingStackChanges();

        SceneTransitionMaterial.SetParameter("Progress", SceneTransition.DirectionalRatio);
        SceneTransitionMaterial.Update();
        PointLightMaterial.Update();
        DeferredSpriteMaterial.Update();

        // The composite shader works on the space the scene is drawn in, which is the virtual size.
        DeferredCompositeMaterial.SetParameter("ScreenSize", new Vector2(Screen.Width, Screen.Height));
        DeferredCompositeMaterial.Update();

        // Shadow strength and length are set per frame by DeferredRenderer (ShadowIntensity, ShadowFade).
        ShadowHullMaterial.Update();


        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        Screen.Refresh(WindowWidth, WindowHeight);

        // With a virtual resolution, scenes draw into an off-screen target of the design size...
        Screen.Begin(GraphicsDevice);

        // Draw the top scene, plus the scenes below it for as long as the ones above are see-through.
        int first = s_scenes.Count - 1;
        while (first > 0 && s_scenes[first].IsTransparent) first--;
        for (int i = Math.Max(first, 0); i < s_scenes.Count; i++)
        {
            s_scenes[i].Draw(gameTime);
        }

        // ...which is now scaled onto the real window. Everything below draws at real window resolution.
        Screen.End(GraphicsDevice, SpriteBatch);

        SpriteBatch.Begin(effect: SceneTransitionMaterial.Effect);  
        SpriteBatch.Draw(SceneTransitionTextures[SceneTransition.TextureIndex % SceneTransitionTextures.Count], GraphicsDevice.Viewport.Bounds, Color.White);
        SpriteBatch.End();

        Input.TouchControls.Draw(SpriteBatch);
        AchievementToasts.Draw(SpriteBatch, OverlayFont, Pixel, WindowWidth, WindowHeight);
        if (ShowInputDebug) InputDebugOverlay.Draw(SpriteBatch, OverlayFont, Pixel, (int)gameTime.TotalGameTime.TotalMilliseconds);
        DrawFps(gameTime);
        
        // Draw debug UI
        Material.DrawVisibleDebugUi(gameTime);

        base.Draw(gameTime);
    }

    private void DrawFps(GameTime gameTime)
    {
        _fpsFrames++;
        _fpsTimer += gameTime.ElapsedGameTime.TotalSeconds;
        if (_fpsTimer >= 0.5)
        {
            _fps = (int)Math.Round(_fpsFrames / _fpsTimer);
            _fpsFrames = 0;
            _fpsTimer = 0;
        }

        if (!ShowFps || OverlayFont == null) return;

        SpriteBatch.Begin(samplerState: SamplerState.PointClamp);
        string text = $"{_fps} FPS";
        SpriteBatch.DrawString(OverlayFont, text, new Vector2(9, 9), Color.Black * 0.7f, 0f, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
        SpriteBatch.DrawString(OverlayFont, text, new Vector2(8, 8), Color.Yellow, 0f, Vector2.Zero, 0.5f, SpriteEffects.None, 0f);
        SpriteBatch.End();
    }

    // ------------------------------------------------------------ Focus

    protected override void OnDeactivated(object sender, EventArgs args)
    {
        base.OnDeactivated(sender, args);

        if (Audio != null && Options.MuteOnFocusLost && !Audio.IsMuted)
        {
            Audio.MuteAudio();
            _mutedByFocusLoss = true;
        }

        FocusChanged?.Invoke(false);
    }

    protected override void OnActivated(object sender, EventArgs args)
    {
        base.OnActivated(sender, args);

        if (_mutedByFocusLoss)
        {
            Audio.UnmuteAudio();
            _mutedByFocusLoss = false;

            // The volumes may have been changed in the options while muted.
            OptionsApplier.ApplyAudio(Options);
        }

        FocusChanged?.Invoke(true);
    }

    public static void ChangeScene(Scene next)
    {
        // Only set the next scene value if it is not the same
        // instance as the currently active scene.
        if (ActiveScene != next)
        {
            s_nextScene = next;
            SceneTransition = SceneTransition.Close(250);
        }
    }

    /// <summary>
    /// Puts a scene on top of the current one without removing it: a pause menu, a dialog, an inventory. The
    /// scenes below stop updating (unless the new scene's <see cref="Scene.PausesScenesBelow"/> is false) and
    /// are still drawn when the new scene's <see cref="Scene.IsTransparent"/> is true. Take it off again with
    /// <see cref="PopScene"/>. There is no fade; the change happens at the end of the current update.
    /// </summary>
    public static void PushScene(Scene scene)
    {
        if (scene == null) throw new ArgumentNullException(nameof(scene));

        s_pendingStackChanges.Enqueue(() =>
        {
            ActiveScene?.OnCovered();
            s_scenes.Add(scene);
            scene.Initialize();
        });
    }

    /// <summary>
    /// Removes the top scene and disposes it, returning to the one underneath. Does nothing when only the base
    /// scene is left; use <see cref="ChangeScene"/> to replace that one.
    /// </summary>
    public static void PopScene()
    {
        s_pendingStackChanges.Enqueue(() =>
        {
            if (s_scenes.Count <= 1) return;

            Scene top = s_scenes[^1];
            s_scenes.RemoveAt(s_scenes.Count - 1);
            top.Dispose();

            ActiveScene?.OnUncovered();
        });
    }

    private static void ApplyPendingStackChanges()
    {
        while (s_pendingStackChanges.Count > 0)
        {
            s_pendingStackChanges.Dequeue().Invoke();
        }
    }

    private static string SanitizeFolderName(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Game";

        foreach (char c in Path.GetInvalidFileNameChars())
            title = title.Replace(c, '_');

        return title.Trim();
    }


    public static int MinWidth { get; set; } = 540;   // 2x the 270x180 design space
    public static int MinHeight { get; set; } = 360;
    

    private void OnClientSizeChanged(object sender, EventArgs e)
    {
        if (_resizing) return;

        int w = Window.ClientBounds.Width;
        int h = Window.ClientBounds.Height;
        if (w == 0 || h == 0) return; // minimized

        if (!IsMobile)
        {
            w = Math.Max(w, MinWidth);    // MonoGame has no minimum window size, so enforce one
            h = Math.Max(h, MinHeight);
        }

        _resizing = true;
        try
        {
            if (Graphics.PreferredBackBufferWidth != w || Graphics.PreferredBackBufferHeight != h)
            {
                Graphics.PreferredBackBufferWidth = w;
                Graphics.PreferredBackBufferHeight = h;
                Graphics.ApplyChanges();
            }
        }
        finally { _resizing = false; }   // reset even if ApplyChanges throws

        if (!Graphics.IsFullScreen) OptionsApplier.NotifyWindowResized(w, h);

        Resized?.Invoke(w, h);
    }


    private static void TransitionScene()
    {
        SceneTransition = SceneTransition.Open(500);

        // Pushes and pops that were waiting belong to the scenes that are about to go away.
        s_pendingStackChanges.Clear();

        // Dispose of every scene on the stack, top first (overlays go before the scene they sit on).
        for (int i = s_scenes.Count - 1; i >= 0; i--)
        {
            s_scenes[i].Dispose();
        }
        s_scenes.Clear();

        // Force the garbage collector to collect to ensure memory is cleared.
        GC.Collect();

        // The new scene becomes the base of the stack.
        Scene next = s_nextScene;

        // Null out the next scene value so it does not trigger a change over and over.
        s_nextScene = null;

        // If the new scene is not null, initialize it.
        // Remember, just like with Game, the Initialize call also calls the
        // Scene.LoadContent
        if (next != null)
        {
            s_scenes.Add(next);
            next.Initialize();
        }
    }
}
