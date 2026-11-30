"""Apply *Android-only* changes to pinned Intersect 0.8.0.339.
Fails loudly if upstream source layout changes. Never edits the Windows project in Git.
"""
from pathlib import Path
import sys

root = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else Path("engine").resolve()
base = Path(__file__).resolve().parent / "Kabra.Android" / "EnginePatches"

def replace_once(path, old, new):
    text = path.read_text(encoding="utf-8-sig")
    count = text.count(old)
    if count != 1:
        raise RuntimeError(f"PORT_PATCH_ANCHOR_MISMATCH: {path} expected 1, got {count}: {old[:95]}")
    path.write_text(text.replace(old, new, 1), encoding="utf-8")

proj = root / "Intersect.Client.Core" / "Intersect.Client.Core.csproj"
replace_once(proj, "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>",
"""<AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <TargetFramework Condition="'$(KabraAndroidPort)' == 'true'">net8.0-android</TargetFramework>
    <RuntimeIdentifiers Condition="'$(KabraAndroidPort)' == 'true'">android-arm64</RuntimeIdentifiers>
    <DefineConstants Condition="'$(KabraAndroidPort)' == 'true'">$(DefineConstants);ANDROID</DefineConstants>""")
replace_once(proj, '<PackageReference Include="MonoGame.Framework.DesktopGL" Version="3.8.1.303" GeneratePathProperty="True" />',
"""<PackageReference Include="MonoGame.Framework.DesktopGL" Version="3.8.1.303" GeneratePathProperty="True" Condition="'$(KabraAndroidPort)' != 'true'" />
    <PackageReference Include="MonoGame.Framework.Android" Version="3.8.1.303" Condition="'$(KabraAndroidPort)' == 'true'" />""")
replace_once(proj, '<PackageReference Include="MonoGame.Library.SDL" Version="2.26.5.5" GeneratePathProperty="True" />',
"""<PackageReference Include="MonoGame.Library.SDL" Version="2.26.5.5" GeneratePathProperty="True" Condition="'$(KabraAndroidPort)' != 'true'" />""")
# DesktopGL brought NVorbis transitively; Android MonoGame doesn't.
replace_once(proj, '<PackageReference Include="Steamworks.NET" Version="20.1.0" />',
"""<PackageReference Include="Steamworks.NET" Version="20.1.0" />
    <PackageReference Include="NVorbis" Version="0.10.5" Condition="'$(KabraAndroidPort)' == 'true'" />""")
# Make the client's embedded handshake key use the verified Windows V48 public key.
# Explicit resource name is required by MonoSocket.GetManifestResourceStream.
replace_once(proj, '<EmbeddedResource Include="$(NetworkHandshakePublicKey)" />',
"""<EmbeddedResource Include="$(NetworkHandshakePublicKey)" LogicalName="Intersect.Client.network.handshake.bkey.pub" />""")
replace_once(proj, '<ItemGroup Label="Package Embedded Resources">', """<ItemGroup Label="Package Embedded Resources" Condition="'$(KabraAndroidPort)' != 'true'">""")
replace_once(proj, '<EmbeddedResource Include="Resources\\MonoGame.Framework.dll.config" />',
"""<EmbeddedResource Include="Resources\\MonoGame.Framework.dll.config" Condition="'$(KabraAndroidPort)' != 'true'" />""")
replace_once(proj, '<EmbeddedResource Include="Resources\\openal32.dll" />',
"""<EmbeddedResource Include="Resources\\openal32.dll" Condition="'$(KabraAndroidPort)' != 'true'" />""")
# JsonDatabase is in Client.Framework, not Client.Core. Its desktop preference path
# assumes Assembly.GetEntryAssembly() always exists; on .NET Android that can be null.
# Use our writable app-private working directory instead, without modifying desktop
# source, which is cloned temporarily into the Android CI runner.
json_db = root / "Intersect.Client.Framework" / "Database" / "JsonDatabase.cs"
replace_once(json_db,
    '''        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ".intersect",
            Assembly.GetEntryAssembly().GetName().Name, $"{instance.Host}.{instance.Port}.json");''',
    '''        // Android's managed entry assembly can be null. Keep preferences in the
        // app-private game directory selected by the AndroidBridge bootstrap.
        var preferencesRoot = OperatingSystem.IsAndroid()
            ? Path.Combine(Environment.CurrentDirectory, "preferences")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                ".intersect",
                Assembly.GetEntryAssembly()?.GetName().Name ?? "Intersect");
        return Path.Combine(preferencesRoot, $"{instance.Host}.{instance.Port}.json");''')
# Framework.Core may compile as net8.0 (without the ANDROID preprocessor
# symbol) even when called by the Android app. Choose the safe shader cache
# based on the *runtime platform*, not on a conditional compilation symbol.
fs_helper = root / "Framework" / "Intersect.Framework.Core" / "IO" / "Files" / "FileSystemHelper.cs"
replace_once(fs_helper,
    '        var temporaryDirectoryPath = Path.Combine(Path.GetTempPath(), Assembly.GetEntryAssembly().GetName().Name);',
"""        if (stream == null)
            throw new FileNotFoundException("KABRA_EMBEDDED_RESOURCE_MISSING: " + name, name);
        // Assembly.GetEntryAssembly() is null on .NET Android (native entry point).
        // Never dereference it directly, on either runtime path.
        var appName = Assembly.GetEntryAssembly()?.GetName().Name
            ?? typeof(FileSystemHelper).Assembly.GetName().Name ?? "Intersect";
        var temporaryDirectoryPath = OperatingSystem.IsAndroid()
            ? Path.Combine(Environment.CurrentDirectory, "cache", "shaders")
            : Path.Combine(Path.GetTempPath(), appName);""")
replace_once(fs_helper,
    '        using (var temporaryFileStream = File.OpenWrite(temporaryFilePath))',
"""        using (var temporaryFileStream = OperatingSystem.IsAndroid()
            ? File.Create(temporaryFilePath)
            : File.OpenWrite(temporaryFilePath))""")
# The optional radial-gradient XNB shader may target DesktopGL and fail
# to deserialize on Android. A missing shader must not prevent login/map from
# starting; Intersect's lighting code already checks GetShader() != null.
shader_loader = root / "Intersect.Client.Core" / "MonoGame" / "File Management" / "MonoContentManager.cs"
replace_once(shader_loader,
    '            mShaderDict.Add(shaderName, Core.Graphics.Renderer.LoadShader(resourceFullName));',
"""            // Runtime guard, not a compilation-symbol-only guard: client
            // dependencies may be built for net8.0 without the ANDROID define.
            // Embedded desktop XNB effects cannot be assumed valid for GLES.
            if (OperatingSystem.IsAndroid())
            {
#if ANDROID
                Intersect.Client.Core.AndroidBridge.Report(
                    "ANDROID_DESKTOP_SHADER_SKIPPED: " + shaderName);
#endif
                continue;
            }
            mShaderDict.Add(shaderName, Core.Graphics.Renderer.LoadShader(resourceFullName));""")
# Give a missing embedded shader a precise exception instead of a null stream
# reaching the filesystem helper.
mono_shader = root / "Intersect.Client.Core" / "MonoGame" / "Graphics" / "MonoShader.cs"
replace_once(mono_shader,
    '            var extractedPath = FileSystemHelper.WriteToTemporaryFolder(shaderName, resourceStream);',
    """            if (resourceStream == null)
                throw new FileNotFoundException("KABRA_SHADER_NOT_EMBEDDED: " + shaderName, shaderName);
            var extractedPath = FileSystemHelper.WriteToTemporaryFolder(shaderName, resourceStream);""")
game = root / "Intersect.Client.Core" / "MonoGame" / "IntersectGame.cs"
replace_once(game, 'Window.IsBorderless = Context.StartupOptions.BorderlessWindow;',
"""#if !ANDROID
        Window.IsBorderless = Context.StartupOptions.BorderlessWindow;
#endif""")
replace_once(game, 'Window.Position = new Microsoft.Xna.Framework.Point(',
"""#if !ANDROID
        Window.Position = new Microsoft.Xna.Framework.Point(""")
replace_once(game, 'Window.AllowAltF4 = false;',
"""Window.AllowAltF4 = false;
#endif""")
replace_once(game, 'if (Steam.SteamDeck)', 'if (!OperatingSystem.IsAndroid() && Steam.SteamDeck)')
replace_once(game, 'using var game = new IntersectGame(context, postStartupAction);\n            game.Run();',
"""#if ANDROID
            // Android MonoGame requires the Activity UI thread for Game constructor,
            // View binding and Game.Run. Bootstrapper itself may start on a worker.
            // Android Game.Run is asynchronous: retain the Game through AndroidBridge.
            Intersect.Client.Core.AndroidBridge.RunGameOnUiThread(() =>
            {
                Intersect.Client.Core.AndroidBridge.Report("CREATING_INTERSECT_GAME");
                var game = new IntersectGame(context, postStartupAction);
                Intersect.Client.Core.AndroidBridge.Report("INTERSECT_GAME_CREATED");
                Intersect.Client.Core.AndroidBridge.AttachGame(game);
                Intersect.Client.Core.AndroidBridge.Report("STARTING_GAME_RUN");
                game.Run();
                // AndroidGamePlatform.BeforeRun starts its worker but returns false.
                // The Activity was resumed before this late LAN launch, so the
                // game never received AndroidGameActivity.Resumed. Wake its GL view.
                Intersect.Client.Core.AndroidBridge.Report("GAME_RUN_RETURNED_ASYNC");
                Intersect.Client.Core.AndroidBridge.ResumeGameView(game);
            });
#else
            using var game = new IntersectGame(context, postStartupAction);
            game.Run();
#endif""")
# Android's AOT/linker must not remove a platform runner instantiated only via reflection.
client_context = root / "Intersect.Client.Core" / "Core" / "ClientContext.cs"
replace_once(client_context,
    'PlatformRunner = typeof(ClientContext).Assembly.CreateInstanceOf<IPlatformRunner>();',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("CREATING_PLATFORM_RUNNER");
        PlatformRunner = new Intersect.Client.MonoGame.IntersectGame.MonoGameRunner();
#else
        PlatformRunner = typeof(ClientContext).Assembly.CreateInstanceOf<IPlatformRunner>();
#endif""")
# Bootstrap stage markers identify where the native start gets stuck.
bootstrap = root / "Intersect.Client.Core" / "Core" / "Bootstrapper.cs"
replace_once(bootstrap, 'var clientConfiguration = ClientConfiguration.LoadAndSave();',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("LOADING_CLIENT_CONFIG");
#endif
        var clientConfiguration = ClientConfiguration.LoadAndSave();""")
replace_once(bootstrap, 'context.Start();',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("STARTING_CLIENT_CONTEXT");
#endif
        context.Start();""")
replace_once(game, 'Strings.Load();',
"""#if ANDROID
            Intersect.Client.Core.AndroidBridge.Report("LOADING_STRINGS");
#endif
            Strings.Load();""")
replace_once(game, 'mGraphics = new GraphicsDeviceManager(this)',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("CREATING_GRAPHICS_MANAGER");
#endif
        mGraphics = new GraphicsDeviceManager(this)""")
# Desktop requests MSAA x8; some GLES Android devices don't expose that sample count.
# Keep Windows rendering untouched and start with supported no-MSAA Android defaults.
replace_once(game, 'PreferMultiSampling = true,',
"""#if ANDROID
            PreferMultiSampling = false,
#else
            PreferMultiSampling = true,
#endif""")
replace_once(game, 'args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = 8;',
"""#if ANDROID
            args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = 0;
#else
            args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = 8;
#endif""")
replace_once(game, 'Globals.ContentManager = new MonoContentManager();',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("CREATING_CONTENT_MANAGER");
#endif
        Globals.ContentManager = new MonoContentManager();""")
# ClientContext uses AsyncLocal<IApplicationContext>. Android's UI/GL events may
# run on a different ExecutionContext from the Bootstrapper worker.
replace_once(game, '        Context = context;\n        PostStartupAction = postStartupAction;',
"""        Context = context;
        PostStartupAction = postStartupAction;
#if ANDROID
        ApplicationContext.Context.Value = context;
        Intersect.Client.Core.AndroidBridge.Report("ANDROID_CLIENT_CONTEXT_UI_BOUND");
#endif""")
replace_once(game, 'Globals.Database.LoadPreferences();',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("LOADING_PREFERENCES");
#endif
        Globals.Database.LoadPreferences();
#if ANDROID
        // Desktop radialgradient shader is deliberately absent on GLES.
        // Disable legacy lighting so the light queue cannot grow endlessly.
        Globals.Database.EnableLighting = false;
        // Cap Android to 30 FPS to avoid unnecessary heat and battery drain.
        Globals.Database.TargetFps = 1;
        Intersect.Client.Core.AndroidBridge.Report("ANDROID_LEGACY_LIGHTING_DISABLED_30FPS");
#endif""")
replace_once(game, 'protected override void Initialize()\n    {\n        base.Initialize();',
"""protected override void Initialize()
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
        Intersect.Client.Core.AndroidBridge.Report("GAME_INITIALIZE");
#endif
        base.Initialize();""")
# Set per-thread context before UI/GL callbacks, without modifying Windows behavior.
replace_once(game, '    protected override void Update(GameTime gameTime)\n    {',
"""    protected override void Update(GameTime gameTime)
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
        Intersect.Client.Core.AndroidBridge.DrainQueuedGameInput();
#endif""")
replace_once(game, '    protected override void Draw(GameTime gameTime)\n    {',
"""    protected override void Draw(GameTime gameTime)
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
#endif""")
replace_once(game, '    protected override void LoadContent()\n    {',
"""    protected override void LoadContent()
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
#endif""")
replace_once(game, 'private void IntersectInit()\n    {',
"""private void IntersectInit()
    {
#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("INTERSECT_INIT");
#endif""")
replace_once(game, 'mInitialized = true;',
"""mInitialized = true;
#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("INTERSECT_INITIALIZED");
#endif""")
# Black-screen troubleshooting: determine if MonoGame actually starts callbacks,
# creates the menu and submits a successful first graphical render.
replace_once(game, '    private bool mInitialized;',
"""    private bool mInitialized;
#if ANDROID
    private bool _androidLoggedFirstUpdate;
    private bool _androidLoggedFirstDraw;
    private bool _androidLoggedFirstRender;
#endif""")
replace_once(game, '    protected override void LoadContent()\n    {\n#if ANDROID\n        ApplicationContext.Context.Value = Context;\n#endif',
"""    protected override void LoadContent()
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
        Intersect.Client.Core.AndroidBridge.Report("GAME_LOAD_CONTENT_BEGIN");
#endif""")
replace_once(game, '        base.LoadContent();',
"""        base.LoadContent();
#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("GAME_LOAD_CONTENT_DONE");
#endif""")
replace_once(game, '        Intersect.Client.Core.AndroidBridge.DrainQueuedGameInput();',
"""        Intersect.Client.Core.AndroidBridge.DrainQueuedGameInput();
        Intersect.Client.Core.AndroidBridge.UpdateMobileControls(
            Globals.GameState == GameStates.InGame);
        if (!_androidLoggedFirstUpdate)
        {
            _androidLoggedFirstUpdate = true;
            Intersect.Client.Core.AndroidBridge.Report("GAME_FIRST_UPDATE");
        }""")
replace_once(game, '    protected override void Draw(GameTime gameTime)\n    {\n#if ANDROID\n        ApplicationContext.Context.Value = Context;\n#endif',
"""    protected override void Draw(GameTime gameTime)
    {
#if ANDROID
        ApplicationContext.Context.Value = Context;
        if (!_androidLoggedFirstDraw)
        {
            _androidLoggedFirstDraw = true;
            Intersect.Client.Core.AndroidBridge.Report("GAME_FIRST_DRAW");
        }
#endif""")
replace_once(game, '        Main.Start(Context);',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("MAIN_START_BEGIN");
#endif
        Main.Start(Context);
#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("MAIN_START_DONE");
#endif""")
replace_once(game, '                    Core.Graphics.Render(gameTime.ElapsedGameTime, gameTime.TotalGameTime);',
"""                    Core.Graphics.Render(gameTime.ElapsedGameTime, gameTime.TotalGameTime);
#if ANDROID
                    if (!_androidLoggedFirstRender)
                    {
                        _androidLoggedFirstRender = true;
                        Intersect.Client.Core.AndroidBridge.Report("GAME_FIRST_RENDER_SUCCESS");
                    }
#endif""")
# Crash diagnostics: MonoGame's Android frame dispatcher can swallow exceptions
# on its own GL worker, so persist exceptions at the actual game callbacks.
# Keep all guards Android-only, preserving the pinned Windows client behavior.
replace_once(game, '        base.Initialize();\n\n        if (mUpdater != null)',
"""#if ANDROID
        try
        {
#endif
        base.Initialize();

        if (mUpdater != null)""")
replace_once(game, '        mGraphics.ApplyChanges();\n    }\n\n    private void IntersectInit()',
"""        mGraphics.ApplyChanges();
#if ANDROID
        }
        catch (Exception ex)
        {
            Intersect.Client.Core.AndroidBridge.ReportFatal("GAME_INITIALIZE_FAILED", ex);
            throw;
        }
#endif
    }

    private void IntersectInit()""")
replace_once(game, '        if (mUpdater != null)\n        {\n            if (mUpdater.CheckUpdaterContentLoaded())',
"""#if ANDROID
        try
        {
#endif
        if (mUpdater != null)
        {
            if (mUpdater.CheckUpdaterContentLoaded())""")
replace_once(game, '        base.Update(gameTime);\n    }\n\n    protected override void LoadContent()',
"""        base.Update(gameTime);
#if ANDROID
        }
        catch (Exception ex)
        {
            Intersect.Client.Core.AndroidBridge.ReportFatal("GAME_UPDATE_FAILED", ex);
            throw;
        }
#endif
    }

    protected override void LoadContent()""")
replace_once(game, '        base.LoadContent();\n#if ANDROID\n        Intersect.Client.Core.AndroidBridge.Report("GAME_LOAD_CONTENT_DONE");\n#endif',
"""#if ANDROID
        try
        {
#endif
        base.LoadContent();
#if ANDROID
        Intersect.Client.Core.AndroidBridge.Report("GAME_LOAD_CONTENT_DONE");
#endif""")
replace_once(game, '            LoadUpdaterContent();\n        }\n    }\n\n    /// <summary>\n    ///     This is called when the game should draw itself.',
"""            LoadUpdaterContent();
        }
#if ANDROID
        }
        catch (Exception ex)
        {
            Intersect.Client.Core.AndroidBridge.ReportFatal("GAME_LOAD_CONTENT_FAILED", ex);
            throw;
        }
#endif
    }

    /// <summary>
    ///     This is called when the game should draw itself.""")
replace_once(game, '        GraphicsDevice.BlendState = BlendState.NonPremultiplied;',
"""#if ANDROID
        try
        {
#endif
        GraphicsDevice.BlendState = BlendState.NonPremultiplied;""")
replace_once(game, '        base.Draw(gameTime);\n    }\n\n    protected override void OnExiting',
"""        base.Draw(gameTime);
#if ANDROID
        }
        catch (Exception ex)
        {
            Intersect.Client.Core.AndroidBridge.ReportFatal("GAME_DRAW_FAILED", ex);
            throw;
        }
#endif
    }

    protected override void OnExiting""")
# Avoid desktop SDL completely on Android: the previous patch only hid the
# Window.Position assignment, yet still called Sdl2.GetDisplayBounds(),
# which requires SDL and can crash when the renderer initializes.
renderer = root / "Intersect.Client.Core" / "MonoGame" / "Graphics" / "MonoRenderer.cs"
replace_once(renderer, '        if (fsChanged || initial)\n        {\n            var displayBounds = Sdl2.GetDisplayBounds();',
"""#if !ANDROID
        if (fsChanged || initial)
        {
            var displayBounds = Sdl2.GetDisplayBounds();""")
replace_once(renderer, '                currentDisplayBounds.y + (currentDisplayBounds.h - mScreenHeight) / 2\n            );\n        }\n\n        mOldDisplayMode',
"""                currentDisplayBounds.y + (currentDisplayBounds.h - mScreenHeight) / 2
            );
        }
#endif

        mOldDisplayMode""")
# Android must use actual landscape framebuffer pixels. The previous fixed
# 1024x600 mode rendered into only part of a 2460x1080 phone surface.
replace_once(renderer, '    public Resolution[] GetAllowedResolutions()\n    {\n        var allowedResolutions =',
"""    public Resolution[] GetAllowedResolutions()
    {
#if ANDROID
        var metrics = Android.App.Application.Context.Resources?.DisplayMetrics;
        var deviceW = metrics?.WidthPixels ?? 1280;
        var deviceH = metrics?.HeightPixels ?? 720;
        var nativeW = Math.Max(800, Math.Max(deviceW, deviceH));
        var nativeH = Math.Max(480, Math.Min(deviceW, deviceH));
        Intersect.Client.Core.AndroidBridge.Report("ANDROID_NATIVE_FRAMEBUFFER_" + nativeW + "x" + nativeH);
        return new[] { new Resolution(nativeW, nativeH) };
#endif
        var allowedResolutions =""")
replace_once(renderer, '        _validVideoModes = new List<string>();\n\n        var allowedResolutions = GetAllowedResolutions();',
"""#if ANDROID
        // Android display-mode listings can be portrait even in a landscape Activity.
        // Use our measured mobile framebuffer and do not apply desktop mode filters.
        _validVideoModes = new List<string> { GetAllowedResolutions()[0].ToString() };
        return _validVideoModes;
#endif
        _validVideoModes = new List<string>();

        var allowedResolutions = GetAllowedResolutions();""")
input_cs = root / "Intersect.Client.Core" / "MonoGame" / "Input" / "MonoInput.cs"
# Intersect login and registration invoke the inputHandler overload; desktop
# Steam Deck keyboard is not available on Android.
replace_once(input_cs,
    '        if (!Steam.SteamDeck)\n        {\n            return;\n        }',
"""#if ANDROID
        Intersect.Client.Core.AndroidBridge.OpenNativeKeyboard(
            description, text, keyboardType == KeyboardType.Password, maxLength, inputHandler);
        return;
#else
        if (!Steam.SteamDeck)
        {
            return;
        }
#endif""")
replace_once(input_cs, 'myGame.Window.TextInput += Window_TextInput;',
"""#if !ANDROID
        myGame.Window.TextInput += Window_TextInput;
#endif""")
replace_once(input_cs, 'var mouseState = Mouse.GetState();\n\n            if (mouseState.X',
"""var mouseState = Mouse.GetState();
#if ANDROID
            var touches = Microsoft.Xna.Framework.Input.Touch.TouchPanel.GetState();
            var viewport = mMyGame.GraphicsDevice.Viewport;
            mouseState = AndroidTouchInput.ApplyPointer(
                mouseState, touches, viewport.Width, viewport.Height,
                Globals.GameState == GameStates.InGame);
            keyboardState = AndroidTouchInput.ApplyMovement(
                keyboardState, touches, viewport.Width, viewport.Height,
                Globals.GameState == GameStates.InGame);
            foreach (var text in AndroidTouchInput.DrainText())
                foreach (var character in text)
                    Interface.Interface.GwenInput.ProcessMessage(
                        new GwenInputMessage(
                            IntersectInput.InputEvent.TextEntered, GetMousePosition(),
                            (int)MouseButtons.None, Keys.Alt,
                            false, false, false, character.ToString()));
#endif

            if (mouseState.X""")
# GWEN is designed in desktop logical pixels. Scale its root canvases on
# Android rather than simply enlarging JSON fonts: rendering and hit testing
# must use the same transform.
ui = root / "Intersect.Client.Core" / "Interface" / "Interface.cs"
replace_once(ui, '            Scale = 1f //(GameGraphics.Renderer.GetScreenWidth()/1920f);',
"""            Scale = OperatingSystem.IsAndroid()
                ? Math.Clamp(Math.Min(Graphics.Renderer.GetScreenWidth() / 1280f,
                                      Graphics.Renderer.GetScreenHeight() / 720f), 1f, 2f)
                : 1f
""".rstrip())
replace_once(ui, '        sGameCanvas = new Canvas(Skin, "InGame");',
"""        sGameCanvas = new Canvas(Skin, "InGame")
        {
            Scale = OperatingSystem.IsAndroid()
                ? Math.Clamp(Math.Min(Graphics.Renderer.GetScreenWidth() / 1280f,
                                      Graphics.Renderer.GetScreenHeight() / 720f), 1f, 2f)
                : 1f
        };""")

# Surface Intersect alerts above the native Android UI (the Gwen dialog is
# otherwise hidden behind the Android window).
replace_once(ui,
    '        _errorMessages.Enqueue(new KeyValuePair<string, string>(header ?? string.Empty, message));',
    '''        _errorMessages.Enqueue(new KeyValuePair<string, string>(header ?? string.Empty, message));
#if ANDROID
        Intersect.Client.Core.AndroidBridge.NativeAlert(message, header);
#endif''')

# Intersect's background diagnostic Ping task can crash an Android process when
# DNS/ICMP is unavailable, even before the player is connected.
network = root / "Intersect.Network" / "ClientNetwork.cs"
replace_once(network,
    '            var reply = new Ping().Send(Configuration.Host, 5000, [], new PingOptions(64, true));\n\n            // Return the roundtrip time in milliseconds (ms) as an integer value (no decimals).\n            return reply?.Status == IPStatus.Success ? (int)reply.RoundtripTime : 999999;',
"""            if (OperatingSystem.IsAndroid() && (!IsConnected || string.IsNullOrWhiteSpace(Configuration.Host)))
                return 999999;
            try
            {
                var reply = new Ping().Send(Configuration.Host, 1000, [], new PingOptions(64, true));
                return reply?.Status == IPStatus.Success ? (int)reply.RoundtripTime : 999999;
            }
            catch (Exception) when (OperatingSystem.IsAndroid())
            {
                // ICMP permission and DNS failures are not fatal to LiteNetLib UDP.
                return 999999;
            }""")


# Android MonoGame does not accept absolute file paths through its default
# TitleContainer XNB loader. These fonts were silently failing with LogTrace,
# explaining a visible login window with EMPTY labels, fields and buttons.
font_src = root / "Intersect.Client.Core" / "MonoGame" / "Graphics" / "MonoFont.cs"
replace_once(font_src,
    '            mFont = contentManager.Load<SpriteFont>(resolvedFileName);',
"""#if ANDROID
            // Android's default ContentManager only knows packaged asset names,
            // but Kabra fonts were extracted to this app's private directory.
            var onDiskDirectory = Path.GetDirectoryName(resolvedFileName)
                ?? throw new InvalidOperationException("ANDROID_FONT_DIRECTORY_MISSING");
            var androidFonts = new AndroidLocalFontContentManager(
                contentManager.ServiceProvider, onDiskDirectory);
            mFont = androidFonts.Load<SpriteFont>(Path.GetFileNameWithoutExtension(resolvedFileName));
            Intersect.Client.Core.AndroidBridge.Report("ANDROID_FONT_READY: " + fontName + "_" + fontSize);
#else
            mFont = contentManager.Load<SpriteFont>(resolvedFileName);
#endif""")
replace_once(font_src,
    '        catch (Exception ex)\n        {\n            ApplicationContext.Context.Value?.Logger.LogTrace(',
"""        catch (Exception ex)
        {
#if ANDROID
            Intersect.Client.Core.AndroidBridge.Report(
                "ANDROID_FONT_FAILED: " + fontName + "_" + fontSize + ": " +
                ex.GetType().Name + ": " + ex.Message);
#endif
            ApplicationContext.Context.Value?.Logger.LogTrace(""")
with font_src.open("a", encoding="utf-8") as output:
    output.write("""
#if ANDROID
/// <summary>
/// Reads already-extracted .xnb fonts from the game's private data folder.
/// MonoGame Android's default OpenStream assumes APK asset paths and silently
/// rejects absolute disk paths; this override fixes ONLY that case.
/// </summary>
internal sealed class AndroidLocalFontContentManager : ContentManager
{
    private readonly string _fontDirectory;

    public AndroidLocalFontContentManager(IServiceProvider services, string fontDirectory)
        : base(services)
    {
        _fontDirectory = Path.GetFullPath(fontDirectory);
    }

    protected override Stream OpenStream(string assetName)
    {
        // Names come from Directory.GetFiles(resources/fonts), not user input.
        var safeName = Path.GetFileName(assetName);
        var fileName = Path.Combine(_fontDirectory, safeName + ".xnb");
        if (!File.Exists(fileName))
        {
            // Android filesystem is case-sensitive: Onyx_10.xnb and
            // onyx_10.xnb are different names (unlike Windows).
            fileName = Directory.EnumerateFiles(_fontDirectory, "*.xnb")
                .FirstOrDefault(f => string.Equals(
                    Path.GetFileNameWithoutExtension(f), safeName,
                    StringComparison.OrdinalIgnoreCase))
                ?? fileName;
        }
        if (!File.Exists(fileName))
            throw new FileNotFoundException("ANDROID_FONT_XNB_NOT_FOUND: " + safeName);
        return File.OpenRead(fileName);
    }
}
#endif
""")

# A touch on the actual chat input must open the native Android keyboard and
# invoke Intersect's normal send routine. A separate overlay chat button uses
# the same routine and respects existing server chat rate limits.
chat_src = root / "Intersect.Client.Core" / "Interface" / "Game" / "Chat" / "Chatbox.cs"
replace_once(chat_src, '    public void SetChatboxText(string msg)\n    {',
"""#if ANDROID
    public void SubmitAndroidChat(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        mChatboxInput.Text = text;
        TrySendMessage();
    }
#endif

    public void SetChatboxText(string msg)
    {""")
replace_once(chat_src,
    '    void ChatboxInput_Clicked(Base sender, ClickedEventArgs arguments)\n    {',
"""    void ChatboxInput_Clicked(Base sender, ClickedEventArgs arguments)
    {
#if ANDROID
        var previous = mChatboxInput.Text == GetDefaultInputText()
            ? string.Empty : mChatboxInput.Text;
        Intersect.Client.Core.AndroidBridge.OpenNativeKeyboard(
            "CHAT KABRA", previous, false, 255,
            value => SubmitAndroidChat(value ?? string.Empty));
        return;
#endif""")
game_ui = root / "Intersect.Client.Core" / "Interface" / "Game" / "GameInterface.cs"
replace_once(game_ui,'    //Chatbox\n    public void SetChatboxText(string msg)',
"""#if ANDROID
    public void SubmitAndroidChat(string text) => mChatBox?.SubmitAndroidChat(text);
#endif
    //Chatbox
    public void SetChatboxText(string msg)""")

# Android-native login and account registration call the SAME Intersect
# validation, password hashing and network packet routines as Windows.
login_src = root / "Intersect.Client.Core" / "Interface" / "Menu" / "LoginWindow.cs"
replace_once(login_src,'    private void TryLogin()\n    {',
"""#if ANDROID
    public void SubmitAndroidLogin() => TryLogin();

    public void AndroidSetCredentials(string name, string password, bool remember)
    {
        _txtUsername.Text = name;
        _txtPassword.Text = password;
        _chkSavePass.IsChecked = remember;
        _useSavedPass = false;
        _savedPass = string.Empty;
    }
#endif

    private void TryLogin()
    {""")
main_menu_src = root / "Intersect.Client.Core" / "Interface" / "Menu" / "MainMenu.cs"
replace_once(main_menu_src,'    private readonly LoginWindow _loginWindow;',
"""    private readonly LoginWindow _loginWindow;
#if ANDROID
    private string? _androidPendingUser;
    private string? _androidPendingPassword;
    private string? _androidPendingEmail;
    private bool _androidRemember;

    public void SubmitAndroidLogin() => _loginWindow.SubmitAndroidLogin();

    public void AndroidNativeLogin(string username, string password, bool remember)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            AndroidBridge.NativeNotify("Completá usuario y contraseña.");
            return;
        }

        _androidPendingUser = username;
        _androidPendingPassword = password;
        _androidPendingEmail = null;
        _androidRemember = remember;
        AndroidConnectNative();
    }

    public void AndroidNativeRegister(string username, string email, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email)
            || string.IsNullOrWhiteSpace(password))
        {
            AndroidBridge.NativeNotify("Completá todos los datos.");
            return;
        }

        _androidPendingUser = username;
        _androidPendingPassword = password;
        _androidPendingEmail = email;
        _androidRemember = false;
        AndroidConnectNative();
    }

    private void AndroidConnectNative()
    {
        try
        {
            if (Intersect.Client.Networking.Network.IsConnected)
            {
                AndroidSubmitAfterConfiguration();
                return;
            }

            ReceivedConfiguration -= AndroidNativeConfigured;
            ReceivedConfiguration += AndroidNativeConfigured;
            AndroidBridge.NativeNotify("Contactando al servidor de Kabra...");
            Intersect.Client.Networking.Network.TryConnect();
        }
        catch (Exception ex)
        {
            ReceivedConfiguration -= AndroidNativeConfigured;
            AndroidBridge.Report("ANDROID_LOGIN_CONNECTION_FAILED: " + ex.GetType().Name);
            AndroidBridge.NativeNotify("No se pudo conectar con el servidor de Kabra.");
        }
    }

    private void AndroidNativeConfigured(object? sender, EventArgs args)
    {
        ReceivedConfiguration -= AndroidNativeConfigured;
        AndroidBridge.QueueNativeGameAction(AndroidSubmitAfterConfiguration);
    }

    private void AndroidSubmitAfterConfiguration()
    {
        var user = _androidPendingUser;
        var pass = _androidPendingPassword;
        var email = _androidPendingEmail;
        var remember = _androidRemember;
        _androidPendingUser = null;
        _androidPendingPassword = null;
        _androidPendingEmail = null;
        _androidRemember = false;
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)) return;

        if (!Intersect.Client.Networking.Network.IsConnected)
        {
            AndroidBridge.NativeNotify("No hay conexión con el servidor.");
            return;
        }
        if (!Intersect.Utilities.FieldChecking.IsValidUsername(
                user, Intersect.Client.Localization.Strings.Regex.Username) ||
            !Intersect.Utilities.FieldChecking.IsValidPassword(
                pass, Intersect.Client.Localization.Strings.Regex.Password))
        {
            AndroidBridge.NativeNotify("Usuario o contraseña no válidos.");
            return;
        }
        if (email != null)
        {
            if (!Intersect.Utilities.FieldChecking.IsWellformedEmailAddress(
                    email, Intersect.Client.Localization.Strings.Regex.Email))
            {
                AndroidBridge.NativeNotify("El correo electrónico no es válido.");
                return;
            }
            if (Intersect.Client.General.Globals.WaitingOnServer)
            {
                AndroidBridge.NativeNotify("Esperando respuesta del servidor...");
                return;
            }
            Intersect.Client.Networking.PacketSender.SendCreateAccount(
                user, Intersect.Security.PasswordUtils.ComputePasswordHash(pass.Trim()), email);
            Intersect.Client.General.Globals.WaitingOnServer = true;
            AndroidBridge.NativeNotify("Solicitud de cuenta enviada al servidor.");
            return;
        }

        _mainMenuWindow.Hide();
        _loginWindow.AndroidSetCredentials(user, pass, remember);
        _loginWindow.Show();
        _loginWindow.SubmitAndroidLogin();
        AndroidBridge.NativeNotify("Validando inicio de sesión...");
    }

    public void AndroidPlayCharacter(int index)
    {
        var slots = SelectCharacterWindow.Characters;
        if (Intersect.Client.General.Globals.WaitingOnServer || slots == null ||
            index < 0 || index >= slots.Length || slots[index] == null)
            return;
        SelectCharacterWindow.mSelectedChar = index;
        SelectCharacterWindow.ButtonPlay_Clicked(null, null);
        AndroidBridge.NativeNotify("Cargando el mundo...");
    }

    public void AndroidRequestNewCharacter()
    {
        if (Intersect.Client.General.Globals.WaitingOnServer) return;
        Intersect.Client.Networking.PacketSender.SendNewCharacter();
        Intersect.Client.General.Globals.WaitingOnServer = true;
    }

    public void AndroidCreateCharacter(string name, string className, bool female)
    {
        if (Intersect.Client.General.Globals.WaitingOnServer) return;
        if (!Intersect.Utilities.FieldChecking.IsValidUsername(
                name, Intersect.Client.Localization.Strings.Regex.Username))
        {
            AndroidBridge.NativeNotify("El nombre del personaje no es válido.");
            return;
        }
        var cls = Intersect.GameObjects.ClassBase.Lookup.Values
            .OfType<Intersect.GameObjects.ClassBase>()
            .FirstOrDefault(item => !item.Locked &&
                string.Equals(item.Name, className, StringComparison.Ordinal));
        if (cls == null)
        {
            AndroidBridge.NativeNotify("Clase no disponible.");
            return;
        }
        var spriteIndex = -1;
        for (var i = 0; i < cls.Sprites.Count; ++i)
        {
            if ((int)cls.Sprites[i].Gender == (female ? 1 : 0))
            {
                spriteIndex = i;
                break;
            }
        }
        if (spriteIndex < 0)
        {
            AndroidBridge.NativeNotify("La clase no tiene apariencia para ese género.");
            return;
        }
        Intersect.Client.Networking.PacketSender.SendCreateCharacter(
            name, cls.Id, spriteIndex);
        Intersect.Client.General.Globals.WaitingOnServer = true;
        AndroidBridge.NativeNotify("Creando personaje...");
    }

    public void AndroidReturnToCharacters()
    {
        _createCharacterWindow.Hide();
        SelectCharacterWindow.Hide();
        AndroidBridge.NativeShowCharacters(
            (SelectCharacterWindow.Characters ?? Array.Empty<Character>())
            .Select((ch, i) => (
                index: i,
                name: ch?.Name ?? "",
                level: ch?.Level ?? 0,
                className: ch?.Class ?? "",
                face: ch?.Face ?? ""
            )).ToArray());
    }
#endif""")
replace_once(main_menu_src,
    '        _mainMenuWindow.Reset();\n    }\n\n    public void Show()',
    '''        _mainMenuWindow.Reset();
#if ANDROID
        AndroidBridge.NativeShowLogin();
#endif
    }

    public void Show()''')
replace_once(main_menu_src,
    '        mShouldOpenCharacterSelection = false;\n    }\n\n    public void NotifyOpenCharacterCreation()',
    '''        mShouldOpenCharacterSelection = false;
#if ANDROID
        SelectCharacterWindow.Hide();
        AndroidBridge.NativeShowCharacters(
            (SelectCharacterWindow.Characters ?? Array.Empty<Character>())
            .Select((ch, i) => (
                index: i,
                name: ch?.Name ?? "",
                level: ch?.Level ?? 0,
                className: ch?.Class ?? "",
                face: ch?.Face ?? ""
            )).ToArray());
#endif
    }

    public void NotifyOpenCharacterCreation()''')
replace_once(main_menu_src,
    '        _createCharacterWindow.Init();\n        mShouldOpenCharacterCreation = false;',
    '''        _createCharacterWindow.Init();
#if ANDROID
        AndroidBridge.NativeShowCreation(
            Intersect.GameObjects.ClassBase.Lookup.Values
                .OfType<Intersect.GameObjects.ClassBase>()
                .Where(cls => !cls.Locked)
                .Select(cls => cls.Name)
                .ToArray());
#endif
        mShouldOpenCharacterCreation = false;''')

# Hide the original desktop PlayerBox on every game tick, not only via layout
# JSON. EntityBox.Update() can make the legacy Gwen panel visible again.
game_interface_src = root / "Intersect.Client.Core" / "Interface" / "Game" / "GameInterface.cs"
replace_once(game_interface_src, "        PlayerBox?.Update();",
    """        PlayerBox?.Update();
#if ANDROID
        // Native Android HUD is authoritative. Do not draw duplicate old PlayerBox.
        PlayerBox?.Hide();
#endif""")

# Android.Resource shadows the entity type in PacketHandler; force Intersect's full name.
packet_handler = root / "Intersect.Client.Core" / "Networking" / "PacketHandler.cs"
replace_once(packet_handler, 'var entity = new Resource(packet.EntityId, packet);',
"""var entity = new Intersect.Client.Entities.Resource(packet.EntityId, packet);""")
# Dispatch the Kabra V2 game-server notices before they're printed to chat.
replace_once(packet_handler,
    '''    public void HandlePacket(IPacketSender packetSender, Intersect.Network.Packets.Server.ChatMsgPacket packet)
    {
        ChatboxMsg.AddMessage(''',
    '''    public void HandlePacket(IPacketSender packetSender, Intersect.Network.Packets.Server.ChatMsgPacket packet)
    {
#if ANDROID
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveSoulNotice(packet)) return;
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveHousingPacket(packet)) return;
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveBestiary(packet)) return;
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveWantedPacket(packet)) return;
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveProfessionNotice(packet)) return;
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveServerNotice(packet)) return;
#endif
        ChatboxMsg.AddMessage(''')
# Route Subastas through its private event packet before ordinary NPC dialogs.
replace_once(packet_handler,
    '''    public void HandlePacket(IPacketSender packetSender, EventDialogPacket packet)
    {''',
    '''    public void HandlePacket(IPacketSender packetSender, EventDialogPacket packet)
    {
#if ANDROID
        if (Intersect.Client.Core.AndroidBridge.KabraReceiveMarketPacket(packet)) return;
#endif''')

# The native Android movement predictor must match the *accepted* server run
# mode; no speed change is made until the original Kabra RUN packet arrives.
entity_src = root / "Intersect.Client.Core" / "Entities" / "Entity.cs"
replace_once(entity_src, '        return Math.Min(1000f, time);',
    '''#if ANDROID
        return Intersect.Client.Core.AndroidBridge.KabraScaleMovementTime(
            Math.Min(1000f, time), this);
#else
        return Math.Min(1000f, time);
#endif''')

replace_once(entity_src, "        if (!AnimatedTextures.TryGetValue(SpriteAnimation, out var texture))",
    """#if ANDROID
        if (AndroidBridge.KabraDrawSoulOrb(this)) return;
#endif
        if (!AnimatedTextures.TryGetValue(SpriteAnimation, out var texture))""")

for sprite, indent in (("texture", 16), ("paperdollTex", 8)):
    padding = " " * indent
    draw = f"{padding}Graphics.DrawGameTexture({sprite}, srcRectangle, destRectangle, renderColor);"
    replace_once(entity_src, draw, f"""#if ANDROID
{padding}var androidSource = srcRectangle;
{padding}var androidDestination = destRectangle;
{padding}AndroidBridge.KabraAdjustPlayerSprite(this, ref androidSource, ref androidDestination);
{padding}Graphics.DrawGameTexture({sprite}, androidSource, androidDestination, renderColor);
#else
{draw}
#endif""")

player_src = root / "Intersect.Client.Core" / "Entities" / "Player.cs"
replace_once(player_src, "            HandleInput();",
    """#if ANDROID
            if (AndroidBridge.KabraSoulBlocksInput())
                MoveDir = Direction.None;
            else
            {
                HandleInput();
                AndroidBridge.KabraApplyWaterInput(this);
            }
#else
            HandleInput();
#endif""")
replace_once(player_src, "        var enableCrossingDiagonalBlocks = Options.Instance.Map.EnableCrossingDiagonalBlocks;",
    """        var enableCrossingDiagonalBlocks = Options.Instance.Map.EnableCrossingDiagonalBlocks;
        int KabraCheckMovement(Point tile, ref IEntity? occupant)
        {
#if ANDROID
            if (AndroidBridge.KabraHousingSolid(this, tile)) return -2;
            return AndroidBridge.KabraEvaluateWaterMove(this, tile, ref occupant);
#else
            return IsTileBlocked(tile, Z, MapId, ref occupant);
#endif
        }""")
for tile in ("target", "componentTarget"):
    replace_once(player_src, f"IsTileBlocked({tile}, Z, MapId, ref blockedBy)",
                 f"KabraCheckMovement({tile}, ref blockedBy)")

graphics_src = root / "Intersect.Client.Core" / "Core" / "Graphics.cs"
graphics_text = graphics_src.read_text(encoding="utf-8")
world_scale = "Globals.Database.WorldZoom"
world_default = "(Globals.Database?.WorldZoom ?? 1)"
assert world_scale in graphics_text and world_default in graphics_text
graphics_text = graphics_text.replace(world_scale, "KabraWorldScale").replace(world_default, "KabraWorldScale")
graphics_text = graphics_text.replace("    public static FloatRect WorldViewport",
    """    private static float KabraWorldScale
    {
        get
        {
            var baseline = Globals.Database?.WorldZoom ?? 1;
#if ANDROID
            return AndroidBridge.KabraCameraScale(baseline);
#else
            return baseline;
#endif
        }
    }

    public static FloatRect WorldViewport""", 1)
graphics_src.write_text(graphics_text, encoding="utf-8")
replace_once(player_src, "        TargetBox?.Update();", """        TargetBox?.Update();
#if ANDROID
        if (Globals.Me == this) TargetBox?.Hide();
#endif""")
for draw_state, decor in (("GroundLayers", "false"), ("AbovePlayer", "true")):
    hook = f"        Globals.OnGameDraw(DrawStates.{draw_state}, deltaTime);"
    replace_once(graphics_src, hook, f"""#if ANDROID
        AndroidBridge.KabraDrawHousing(decor: {decor});
#endif
{hook}""")

replace_once(graphics_src, "        Globals.OnGameDraw(DrawStates.AbovePlayer, deltaTime);",
    """#if ANDROID
        AndroidBridge.KabraDrawSoulEffects();
#endif
        Globals.OnGameDraw(DrawStates.AbovePlayer, deltaTime);""")

audio_src = root / "Intersect.Client.Core" / "Core" / "Audio.cs"
replace_once(audio_src,
    "    public static void PlayMusic(string filename, int fadeout = 0, int fadein = 0, bool loop = false)\n    {",
    """#if ANDROID
    public static (string, bool) KabraCurrentMusic() => (sCurrentSong ?? "", sMyMusic?.IsLooping ?? true);
#endif

    public static void PlayMusic(string filename, int fadeout = 0, int fadein = 0, bool loop = false)
    {
#if ANDROID
        if (AndroidBridge.KabraDeferSoulMusic(filename, loop)) return;
#endif""")

# Map the unmodified core's assembly access via a bridge inside Client.Core.
for name, dest in [
    ("AndroidBridge.cs", root / "Intersect.Client.Core" / "Core" / "AndroidBridge.cs"),
    ("AndroidRevival.cs", root / "Intersect.Client.Core" / "Core" / "AndroidRevival.cs"),
    ("AndroidMobileHud.cs", root / "Intersect.Client.Core" / "Core" / "AndroidMobileHud.cs"),
    ("AndroidHudVitals.cs", root / "Intersect.Client.Core" / "Core" / "AndroidHudVitals.cs"),
    ("AndroidKabraV56Mechanics.cs", root / "Intersect.Client.Core" / "Core" / "AndroidKabraV56Mechanics.cs"),
    ("AndroidMapV57.cs", root / "Intersect.Client.Core" / "Core" / "AndroidMapV57.cs"),
    ("AndroidEconomyV57.cs", root / "Intersect.Client.Core" / "Core" / "AndroidEconomyV57.cs"),
    ("AndroidNativePagesV57.cs", root / "Intersect.Client.Core" / "Core" / "AndroidNativePagesV57.cs"),
    ("AndroidMarketV58.cs", root / "Intersect.Client.Core" / "Core" / "AndroidMarketV58.cs"),
    ("AndroidHousingV58.cs", root / "Intersect.Client.Core" / "Core" / "AndroidHousingV58.cs"),
    ("AndroidJournalV58.cs", root / "Intersect.Client.Core" / "Core" / "AndroidJournalV58.cs"),
    ("AndroidLooksV59.cs", root / "Intersect.Client.Core" / "Core" / "AndroidLooksV59.cs"),
    ("AndroidBestiaryV59.cs", root / "Intersect.Client.Core" / "Core" / "AndroidBestiaryV59.cs"),
    ("AndroidNativeUi.cs", root / "Intersect.Client.Core" / "Core" / "AndroidNativeUi.cs"),
    ("AndroidTouchInput.cs", root / "Intersect.Client.Core" / "MonoGame" / "Input" / "AndroidTouchInput.cs"),
    ("AndroidGlobalAliases.cs", root / "Intersect.Client.Core" / "Core" / "AndroidGlobalAliases.cs"),
]:
    dest.write_bytes((base / name).read_bytes())
print("ANDROID_SOURCE_PATCH_APPLIED", root)


