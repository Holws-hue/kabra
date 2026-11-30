using Android.Views;
using System.Collections.Concurrent;
using Microsoft.Xna.Framework;

namespace Intersect.Client.Core;

/// <summary>
/// Android-specific bridge for the real Intersect client. Non-UI bootstrap work
/// may run in a worker, but MonoGame Game creation, view attachment and Run()
/// MUST execute on the Android UI thread.
/// </summary>
public static partial class AndroidBridge
{
    private static readonly object Sync = new();
    private static readonly ConcurrentQueue<Action> GameInputQueue = new();
    private static AndroidGameActivity? _activity;
    private static Game? _game;
    private static string? _logPath;
    private static string? _logRoot;
    private static string? _sessionMarker;
    private static Action<string>? _status;
    private static global::Android.Widget.TextView? _overlayStatus;
    private static global::Android.Widget.LinearLayout? _mobileControls;
    private static global::Android.Widget.Button? _loginControl;
    private static global::Android.Widget.Button? _chatControl;
    private static bool _mobileControlsDisplayed;
    private static bool _mobileControlsExpanded;


    public static Action<string>? StageChanged { get; set; }
    public static bool ViewAttached { get; private set; }
    private static int _firstUpdateSeen;
    private static int _firstDrawSeen;
    private static int _firstRenderSeen;
    public static bool FirstUpdateSeen => Volatile.Read(ref _firstUpdateSeen) != 0;
    public static bool FirstDrawSeen => Volatile.Read(ref _firstDrawSeen) != 0;
    public static bool FirstRenderSeen => Volatile.Read(ref _firstRenderSeen) != 0;


    /// <summary>Register logs without clearing evidence from the previous run.</summary>
    public static void ConfigureDiagnosticStorage(string root)
    {
        Directory.CreateDirectory(root);
        lock (Sync)
        {
            _logRoot = root;
            _logPath = Path.Combine(root, "kabra_android_boot.log");
            _sessionMarker = Path.Combine(root, "kabra_session_active.flag");
        }
    }

    public static string GetDiagnosticReport()
    {
        string? root;
        lock (Sync) root = _logRoot;
        if (root == null) return "No existe un directorio de registros.";
        var report = new System.Text.StringBuilder();
        foreach (var name in new[] {
            "last_crash.log", "kabra_previous_session.log", "kabra_android_boot.log", "last_exit_unknown.log"
        })
        {
            var path = Path.Combine(root, name);
            if (!File.Exists(path)) continue;
            report.AppendLine("---- " + name + " ----");
            try
            {
                report.AppendLine(string.Join(Environment.NewLine, File.ReadLines(path).TakeLast(100)));
            }
            catch (Exception ex) { report.AppendLine("READ_ERROR: " + ex.Message); }
        }
        if (report.Length == 0)
            report.AppendLine("Todavia no hay registros. Inicia Kabra al menos una vez.");
        return report.ToString();
    }

    public static bool PreviousSessionInterrupted
    {
        get
        {
            string? root;
            lock (Sync) root = _logRoot;
            return root != null && File.Exists(Path.Combine(root, "kabra_session_active.flag"));
        }
    }

    /// <summary>
    /// Save logs before overwriting them. A native SIGSEGV/driver crash may not
    /// invoke managed exception handlers; preserve the last stage independently.
    /// An unfinished marker means an unclean exit, not proof of a managed crash.
    /// </summary>
    public static void BeginDiagnostics(string writableGameRoot)
    {
        ConfigureDiagnosticStorage(writableGameRoot);
        lock (Sync)
        {
            if (_logPath == null || _sessionMarker == null) return;
            try
            {
                if (File.Exists(_logPath))
                {
                    File.Copy(_logPath, Path.Combine(writableGameRoot, "kabra_previous_session.log"), true);
                }
                if (File.Exists(_sessionMarker))
                {
                    File.WriteAllText(Path.Combine(writableGameRoot, "last_exit_unknown.log"),
                        DateTime.UtcNow.ToString("O") +
                        " | La ejecucion anterior termino sin cierre confirmado. Posible cierre forzado, " +
                        "error nativo o proceso eliminado por Android; leer kabra_previous_session.log." +
                        Environment.NewLine);
                }
                File.WriteAllText(_sessionMarker, DateTime.UtcNow.ToString("O"));
                File.WriteAllText(_logPath,
                    DateTime.UtcNow.ToString("O") + " | KABRA_ANDROID_LOG_STARTED" + Environment.NewLine);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("KabraBootstrap", "BOOT_HISTORY_WRITE_FAILED: " + ex);
            }
        }
        global::Android.Util.Log.Info("KabraBootstrap", "KABRA_ANDROID_LOG_STARTED");
    }

    public static void ReportFatal(string source, Exception exception)
    {
        var detail = source + ": " + exception;
        Persist("FATAL_MANAGED_EXCEPTION: " + detail);
        string? root;
        lock (Sync) root = _logRoot;
        if (root == null) return;
        try
        {
            File.AppendAllText(Path.Combine(root, "last_crash.log"),
                DateTime.UtcNow.ToString("O") + " | " + detail + Environment.NewLine);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("KabraBootstrap", "CRASH_LOG_FAILED: " + ex);
        }
    }

    /// <summary>Mark graceful stop. An unmarked stop leaves the diagnostic marker.</summary>
    public static void ReportCleanExit()
    {
        string? marker;
        lock (Sync) marker = _sessionMarker;
        try
        {
            if (marker != null && File.Exists(marker)) File.Delete(marker);
        }
        catch (Exception ex) { global::Android.Util.Log.Warn("KabraBootstrap", ex.ToString()); }
    }

    private static void Persist(string stage)
    {
        global::Android.Util.Log.Info("KabraBootstrap", stage);
        lock (Sync)
        {
            if (_logPath == null) return;
            try
            {
                File.AppendAllText(_logPath,
                    DateTime.UtcNow.ToString("O") + " | " + stage + Environment.NewLine);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("KabraBootstrap", "BOOT_LOG_WRITE_FAILED: " + ex);
            }
        }
    }

    public static void Report(string stage)
    {
        if (stage == "GAME_FIRST_UPDATE") Volatile.Write(ref _firstUpdateSeen, 1);
        if (stage == "GAME_FIRST_DRAW") Volatile.Write(ref _firstDrawSeen, 1);
        if (stage == "GAME_FIRST_RENDER_SUCCESS") Volatile.Write(ref _firstRenderSeen, 1);
        Persist(stage);
        AndroidGameActivity? activity;
        global::Android.Widget.TextView? label;
        lock (Sync) { activity = _activity; label = _overlayStatus; }
        if (activity != null && label != null)
        {
            activity.RunOnUiThread(() => label.Text = "KABRA: " + stage);
        }
        Action<string>? callback;
        lock (Sync) callback = _status;
        try { callback?.Invoke(stage); }
        catch (Exception ex) { Persist("BOOT_STATUS_CALLBACK_FAILED: " + ex.Message); }
        try { StageChanged?.Invoke(stage); }
        catch (Exception ex) { Persist("BOOT_STAGE_CALLBACK_FAILED: " + ex.Message); }
    }

    public static Task StartAsync(AndroidGameActivity activity, string writableGameRoot, Action<string> status)
    {
        if (activity == null) throw new ArgumentNullException(nameof(activity));
        if (status == null) throw new ArgumentNullException(nameof(status));
        lock (Sync)
        {
            _activity = activity;
            _status = status;
            _game = null;
            Volatile.Write(ref _firstUpdateSeen, 0);
            Volatile.Write(ref _firstDrawSeen, 0);
            Volatile.Write(ref _firstRenderSeen, 0);
            ViewAttached = false;
        }
        if (_logPath == null) BeginDiagnostics(writableGameRoot);
        return Task.Run(() =>
        {
            try
            {
                Report("ANDROID_BOOTSTRAP_BEGIN");
                Environment.CurrentDirectory = writableGameRoot;
                Report("ANDROID_BOOTSTRAP_WORKDIR_OK");
                Bootstrapper.Start();
                if (!ViewAttached)
                {
                    Report("ANDROID_BOOTSTRAP_RETURNED_WITHOUT_GAME_VIEW");
                    throw new InvalidOperationException(
                        "INTERSECT_STARTUP_RETURNED_WITHOUT_GAME_VIEW: inspect prior boot stages");
                }
                Report("ANDROID_BOOTSTRAP_RETURNED_GAME_ATTACHED");
            }
            catch (Exception ex)
            {
                ReportFatal("ANDROID_BOOTSTRAP_EXCEPTION", ex);
                Report("ANDROID_BOOTSTRAP_FAILED: " + ex.GetType().Name + ": " + ex.Message);
                throw;
            }
        });
    }

    /// <summary>
    /// Called by the Android-only patch inside IntersectGame.MonoGameRunner.Start.
    /// Do not create the Game in Task.Run: Android's MonoGame GamePlatform and
    /// GL view depend on the Activity's main looper.
    /// </summary>
    public static void RunGameOnUiThread(Action createAttachAndRun)
    {
        if (createAttachAndRun == null) throw new ArgumentNullException(nameof(createAttachAndRun));
        AndroidGameActivity activity;
        lock (Sync)
            activity = _activity ?? throw new InvalidOperationException("ANDROID_ACTIVITY_NOT_READY");

        if (global::Android.OS.Looper.MyLooper() == global::Android.OS.Looper.MainLooper)
        {
            Report("ANDROID_GAME_UI_THREAD_CONFIRMED");
            createAttachAndRun();
            return;
        }

        Report("ANDROID_GAME_UI_DISPATCH_QUEUED");
        using var completed = new ManualResetEventSlim(false);
        Exception? failure = null;
        activity.RunOnUiThread(() =>
        {
            try
            {
                Report("ANDROID_GAME_UI_THREAD_CONFIRMED");
                createAttachAndRun();
            }
            catch (Exception ex)
            {
                failure = ex;
                ReportFatal("ANDROID_GAME_UI_EXCEPTION", ex);
            }
            finally
            {
                completed.Set();
            }
        });

        if (!completed.Wait(TimeSpan.FromSeconds(45)))
        {
            Persist("ANDROID_GAME_UI_DISPATCH_TIMEOUT");
            throw new TimeoutException("ANDROID_GAME_UI_DISPATCH_TIMEOUT");
        }
        if (failure != null)
            throw new InvalidOperationException("ANDROID_GAME_UI_INIT_FAILED: " + failure.Message, failure);
    }

    internal static void AttachGame(Game game)
    {
        AndroidGameActivity activity;
        lock (Sync)
            activity = _activity ?? throw new InvalidOperationException("ANDROID_ACTIVITY_NOT_READY");

        Report("ANDROID_GAME_ATTACH_BEGIN");
        if (global::Android.OS.Looper.MyLooper() != global::Android.OS.Looper.MainLooper)
            throw new InvalidOperationException("ANDROID_GAME_ATTACH_WRONG_THREAD");

        var view = game.Services.GetService(typeof(View)) as View;
        if (view == null)
            throw new InvalidOperationException("KABRA_ANDROID_GAME_VIEW_MISSING");

        // SurfaceView and its diagnostics must remain in the Activity together.
        // The previous implementation replaced the whole LAN UI, hiding the log button
        // precisely when a black screen occurred.
        var frame = new global::Android.Widget.FrameLayout(activity);
        frame.AddView(view, new global::Android.Widget.FrameLayout.LayoutParams(
            global::Android.Views.ViewGroup.LayoutParams.MatchParent,
            global::Android.Views.ViewGroup.LayoutParams.MatchParent));

        // Small log control: the former diagnostic panel obscured the desktop menu.
        var panel = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical
        };
        var status = new global::Android.Widget.TextView(activity)
        {
            Text = "",
            Visibility = ViewStates.Gone
        };
        var diagnostics = new global::Android.Widget.Button(activity)
        {
            Text = "LOG",
            TextSize = 11
        };
        diagnostics.SetTextColor(global::Android.Graphics.Color.White);
        diagnostics.SetBackgroundColor(global::Android.Graphics.Color.Argb(145, 0, 0, 0));
        diagnostics.Click += (_, _) => ShowDiagnostics(activity);
        panel.AddView(diagnostics, new global::Android.Widget.LinearLayout.LayoutParams(
            Dp(activity, 54), Dp(activity, 40)));
        frame.AddView(panel, new global::Android.Widget.FrameLayout.LayoutParams(
            Dp(activity, 72), Dp(activity, 80),
            global::Android.Views.GravityFlags.Top | global::Android.Views.GravityFlags.Right));

        // Compact landscape HUD. It is only shown after the real Intersect
        // game enters GameStates.InGame, never over the login or selection UI.
        var mobileControls = CreateMobileControls(activity);
        frame.AddView(mobileControls,
            new global::Android.Widget.FrameLayout.LayoutParams(
                global::Android.Views.ViewGroup.LayoutParams.MatchParent,
                global::Android.Views.ViewGroup.LayoutParams.WrapContent,
                global::Android.Views.GravityFlags.Bottom));
        // Keep original GWEN menu and HUD unobstructed. Optional native controls are hidden.
        mobileControls.Visibility = ViewStates.Gone;
        var controlsToggle = new global::Android.Widget.Button(activity)
        {
            Text = "MANDO", TextSize = 11
        };
        controlsToggle.SetTextColor(global::Android.Graphics.Color.White);
        controlsToggle.SetBackgroundColor(global::Android.Graphics.Color.Argb(145, 0, 0, 0));
        controlsToggle.Click += (_, _) =>
        {
            bool show;
            lock (Sync)
            {
                _mobileControlsExpanded = !_mobileControlsExpanded;
                show = _mobileControlsExpanded;
            }
            mobileControls.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
            Report(show ? "ANDROID_CONTROLS_EXPANDED" : "ANDROID_CONTROLS_COLLAPSED");
        };
        panel.AddView(controlsToggle, new global::Android.Widget.LinearLayout.LayoutParams(
            Dp(activity, 72), Dp(activity, 38)));
        InstallNativeKabraUi(activity, frame);
        panel.BringToFront();
        activity.SetContentView(frame);
        lock (Sync)
        {
            _game = game; // Retain while Android runs the asynchronous game loop.
            _overlayStatus = status;
            _mobileControls = mobileControls;
            _mobileControlsDisplayed = false;
            ViewAttached = true;
        }
        Report("ANDROID_GAME_ATTACH_DONE");
    }

    private static int Dp(AndroidGameActivity activity, int dp) =>
        (int)(dp * (activity.Resources?.DisplayMetrics?.Density ?? 1f));

    private static global::Android.Widget.Button VirtualButton(
        AndroidGameActivity activity, string label, Microsoft.Xna.Framework.Input.Keys key)
    {
        var button = new global::Android.Widget.Button(activity)
        {
            Text = label,
            TextSize = 13
        };
        button.SetTextColor(global::Android.Graphics.Color.White);
        button.SetBackgroundColor(global::Android.Graphics.Color.Argb(185, 70, 23, 29));
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            switch (e.Event.ActionMasked)
            {
                case MotionEventActions.Down:
                case MotionEventActions.PointerDown:
                    Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, true);
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.PointerUp:
                case MotionEventActions.Cancel:
                    Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, false);
                    break;
            }
            e.Handled = true;
        };
        return button;
    }


    private static global::Android.Widget.Button MouseButton(
        AndroidGameActivity activity, string label, bool right)
    {
        var button = new global::Android.Widget.Button(activity) { Text = label, TextSize = 13 };
        button.SetTextColor(global::Android.Graphics.Color.White);
        button.SetBackgroundColor(global::Android.Graphics.Color.Argb(208, 40, 42, 57));
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            if (e.Event.ActionMasked == MotionEventActions.Down ||
                e.Event.ActionMasked == MotionEventActions.PointerDown)
                Intersect.Client.MonoGame.Input.AndroidTouchInput.SetMouseButton(right, true);
            if (e.Event.ActionMasked == MotionEventActions.Up ||
                e.Event.ActionMasked == MotionEventActions.PointerUp ||
                e.Event.ActionMasked == MotionEventActions.Cancel)
                Intersect.Client.MonoGame.Input.AndroidTouchInput.SetMouseButton(right, false);
            e.Handled = true;
        };
        return button;
    }

    private static global::Android.Widget.TextView MousePad(AndroidGameActivity activity)
    {
        var pad = new global::Android.Widget.TextView(activity)
        {
            Text = "MOUSE  •  DESLIZAR",
            TextSize = 12,
            Gravity = GravityFlags.Center
        };
        pad.SetTextColor(global::Android.Graphics.Color.White);
        pad.SetBackgroundColor(global::Android.Graphics.Color.Argb(140, 28, 32, 45));
        float lastX = 0, lastY = 0;
        pad.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            switch (e.Event.ActionMasked)
            {
                case MotionEventActions.Down:
                case MotionEventActions.PointerDown:
                    lastX = e.Event.GetX(); lastY = e.Event.GetY();
                    break;
                case MotionEventActions.Move:
                    var x = e.Event.GetX(); var y = e.Event.GetY();
                    var display = activity.Resources?.DisplayMetrics;
                    Intersect.Client.MonoGame.Input.AndroidTouchInput.MoveVirtualPointer(
                        x-lastX, y-lastY, display?.WidthPixels ?? 1280, display?.HeightPixels ?? 720);
                    lastX = x; lastY = y;
                    break;
            }
            e.Handled = true;
        };
        return pad;
    }

    private static global::Android.Widget.LinearLayout CreateMobileControls(AndroidGameActivity activity)
    {
        var row = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        row.SetGravity(GravityFlags.Bottom);
        row.SetPadding(Dp(activity, 6), 0, Dp(activity, 6), Dp(activity, 6));

        var nav = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical
        };
        var top = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        top.AddView(new global::Android.Widget.Space(activity),
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 45), Dp(activity, 43)));
        top.AddView(VirtualButton(activity, "W", Microsoft.Xna.Framework.Input.Keys.W),
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 45), Dp(activity, 43)));
        nav.AddView(top);

        var bottom = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        foreach (var (label, key) in new[] {
            ("A", Microsoft.Xna.Framework.Input.Keys.A),
            ("S", Microsoft.Xna.Framework.Input.Keys.S),
            ("D", Microsoft.Xna.Framework.Input.Keys.D)
        })
            bottom.AddView(VirtualButton(activity, label, key),
                new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 45), Dp(activity, 43)));
        nav.AddView(bottom);
        row.AddView(nav);

        row.AddView(new global::Android.Widget.Space(activity),
            new global::Android.Widget.LinearLayout.LayoutParams(0, 1, 1f));

        var actions = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Vertical
        };
        actions.SetGravity(GravityFlags.Right);
        actions.AddView(MousePad(activity),
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 254), Dp(activity, 48)));

        var mouseButtons = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        mouseButtons.AddView(MouseButton(activity, "CLICK 1", false),
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 127), Dp(activity, 42)));
        mouseButtons.AddView(MouseButton(activity, "CLICK 2", true),
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 127), Dp(activity, 42)));
        actions.AddView(mouseButtons);

        var shortcuts = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        foreach (var (label, key) in new[] {
            ("ATQ", Microsoft.Xna.Framework.Input.Keys.E),
            ("TOMAR", Microsoft.Xna.Framework.Input.Keys.Space),
            ("BOL", Microsoft.Xna.Framework.Input.Keys.I),
            ("MIS", Microsoft.Xna.Framework.Input.Keys.L)
        })
            shortcuts.AddView(VirtualButton(activity, label, key),
                new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 63), Dp(activity, 42)));
        actions.AddView(shortcuts);

        var hotbar = new global::Android.Widget.LinearLayout(activity)
        {
            Orientation = global::Android.Widget.Orientation.Horizontal
        };
        foreach (var (label, key) in new[] {
            ("1", Microsoft.Xna.Framework.Input.Keys.D1),
            ("2", Microsoft.Xna.Framework.Input.Keys.D2),
            ("3", Microsoft.Xna.Framework.Input.Keys.D3),
            ("4", Microsoft.Xna.Framework.Input.Keys.D4)
        })
            hotbar.AddView(VirtualButton(activity, label, key),
                new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 48), Dp(activity, 42)));

        var keyboard = new global::Android.Widget.Button(activity) { Text = "ABC", TextSize = 13 };
        keyboard.SetTextColor(global::Android.Graphics.Color.White);
        keyboard.SetBackgroundColor(global::Android.Graphics.Color.Argb(205, 40, 42, 57));
        keyboard.Click += (_, _) => OpenNativeKeyboard(
            "Teclado KabraGames", "", false, 255,
            value => Intersect.Client.MonoGame.Input.AndroidTouchInput.QueueText(value ?? ""));
        hotbar.AddView(keyboard,
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 62), Dp(activity, 42)));

        _loginControl = new global::Android.Widget.Button(activity)
        {
            Text = "INICIAR SESION", TextSize = 12
        };
        _loginControl.SetTextColor(global::Android.Graphics.Color.White);
        _loginControl.SetBackgroundColor(global::Android.Graphics.Color.Argb(224, 113, 43, 48));
        _loginControl.Click += (_, _) => GameInputQueue.Enqueue(() =>
        {
            try
            {
                Intersect.Client.Interface.Interface.MenuUi?.MainMenu?.SubmitAndroidLogin();
                Report("ANDROID_LOGIN_BUTTON_TAPPED");
            }
            catch (Exception ex) { ReportFatal("ANDROID_LOGIN_BUTTON_FAILED", ex); }
        });
        hotbar.AddView(_loginControl,
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 146), Dp(activity, 42)));

        _chatControl = new global::Android.Widget.Button(activity)
        {
            Text = "CHAT", TextSize = 13, Visibility = ViewStates.Gone
        };
        _chatControl.SetTextColor(global::Android.Graphics.Color.White);
        _chatControl.SetBackgroundColor(global::Android.Graphics.Color.Argb(225, 28, 58, 75));
        _chatControl.Click += (_, _) => OpenNativeKeyboard("CHAT KABRA", "",
            false, 255, msg =>
            {
                if (!string.IsNullOrWhiteSpace(msg))
                    Intersect.Client.Interface.Interface.GameUi?.SubmitAndroidChat(msg);
            });
        hotbar.AddView(_chatControl,
            new global::Android.Widget.LinearLayout.LayoutParams(Dp(activity, 88), Dp(activity, 42)));
        actions.AddView(hotbar);
        row.AddView(actions);
        return row;
    }

    public static void UpdateMobileControls(bool inGame)
    {
        AndroidGameActivity? activity;
        global::Android.Widget.LinearLayout? panel;
        bool changed;
        lock (Sync)
        {
            activity = _activity;
            panel = _mobileControls;
            changed = _mobileControlsDisplayed != inGame;
            if (changed) _mobileControlsDisplayed = inGame;
        }
        if (!changed || activity == null || panel == null) return;
        UpdateNativeKabraUi(inGame);
        if (!inGame) Intersect.Client.MonoGame.Input.AndroidTouchInput.ReleaseAll();
        activity.RunOnUiThread(() =>
        {
            // Menu needs mouse and keyboard too. Keep overlay accessible before login.
            panel.Visibility = _mobileControlsExpanded ? ViewStates.Visible : ViewStates.Gone;
            if (_loginControl != null) _loginControl.Visibility = inGame ? ViewStates.Gone : ViewStates.Visible;
            if (_chatControl != null) _chatControl.Visibility = inGame ? ViewStates.Visible : ViewStates.Gone;
        });
        Report(inGame ? "ANDROID_TOUCH_CONTROLS_GAME_MODE" : "ANDROID_TOUCH_CONTROLS_MENU_MODE");
    }

    private static void ShowDiagnostics(AndroidGameActivity activity)
    {
        try
        {
            var details = GetDiagnosticReport();
            var builder = new global::Android.App.AlertDialog.Builder(activity);
            builder.SetTitle("Kabra Android - registro");
            builder.SetMessage(details);
            builder.SetPositiveButton("COPIAR", (_, _) =>
            {
                var clipboard = activity.GetSystemService(global::Android.Content.Context.ClipboardService)
                    as global::Android.Content.ClipboardManager;
                if (clipboard == null) return;
                clipboard.PrimaryClip = global::Android.Content.ClipData.NewPlainText(
                    "Kabra Android log", details);
                global::Android.Util.Log.Info("KabraBootstrap", "Boot report copied to clipboard");
            });
            builder.SetNegativeButton("CERRAR", (_, _) => { });
            builder.Show();
        }
        catch (Exception ex)
        {
            Persist("ANDROID_DIAGNOSTIC_OVERLAY_FAILED: " + ex);
        }
    }

    /// <summary>
    /// The game is created AFTER Activity.OnResume, when the user submits the LAN
    /// address. MonoGame's AndroidGamePlatform.BeforeRun starts a worker and
    /// returns without calling StartRunLoop. Its game-view worker stays dormant
    /// until Resume() is signalled. The normal Activity.Resumed event already
    /// happened before Game existed, so explicitly resume this game view once.
    /// </summary>
    public static void ResumeGameView(Game game)
    {
        if (game == null) throw new ArgumentNullException(nameof(game));
        if (global::Android.OS.Looper.MyLooper() != global::Android.OS.Looper.MainLooper)
            throw new InvalidOperationException("ANDROID_GAME_RESUME_WRONG_THREAD");

        var view = game.Services.GetService(typeof(View)) as MonoGameAndroidGameView;
        if (view == null)
        {
            Report("ANDROID_GAME_RESUME_VIEW_MISSING");
            throw new InvalidOperationException("ANDROID_GAME_RESUME_VIEW_MISSING");
        }
        // The AndroidGamePlatform subscribes to AndroidGameActivity.Resumed
        // during Game creation. With this late LAN launch, that event has
        // already fired, so Platform.IsActive remains false (its default).
        // The view checks that flag before calling game.Tick(). Set it using
        // MonoGame's own property setter and fail visibly if API layout differs.
        if (!game.IsActive)
        {
            Report("ANDROID_GAME_PLATFORM_ACTIVATING");
            var platformField = typeof(Game).GetField("Platform",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
            var platform = platformField?.GetValue(game) ??
                throw new InvalidOperationException("MONOGAME_PLATFORM_FIELD_NOT_FOUND");
            var activeProperty = platform.GetType().GetProperty("IsActive",
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance);
            var setActive = activeProperty?.GetSetMethod(nonPublic: true) ??
                throw new InvalidOperationException("MONOGAME_ACTIVE_SETTER_NOT_FOUND");
            setActive.Invoke(platform, new object[] { true });
        }
        if (!game.IsActive)
            throw new InvalidOperationException("MONOGAME_ACTIVITY_STILL_INACTIVE");

        Report("ANDROID_GAME_PLATFORM_ACTIVE");
        Report("ANDROID_GAME_VIEW_RESUME_BEGIN");
        view.Resume();
        Report("ANDROID_GAME_VIEW_RESUME_SIGNALLED");
    }

    /// <summary>
    /// The Intersect login Gwen input calls MonoInput.OpenKeyboard. Show an
    /// Android-native text/password dialog; never log the entered credentials.
    /// The resulting textbox callback is drained by IntersectGame.Update.
    /// </summary>
    public static void OpenNativeKeyboard(
        string title, string existingText, bool password, uint maxLength, Action<string?> inputHandler)
    {
        if (inputHandler == null) throw new ArgumentNullException(nameof(inputHandler));
        AndroidGameActivity activity;
        lock (Sync)
            activity = _activity ?? throw new InvalidOperationException("ANDROID_KEYBOARD_ACTIVITY_NOT_READY");

        Report("ANDROID_KEYBOARD_REQUESTED");
        activity.RunOnUiThread(() =>
        {
            try
            {
                var edit = new global::Android.Widget.EditText(activity)
                {
                    Text = existingText ?? string.Empty,
                    InputType = password
                        ? global::Android.Text.InputTypes.ClassText |
                          global::Android.Text.InputTypes.TextVariationPassword
                        : global::Android.Text.InputTypes.ClassText
                };
                var builder = new global::Android.App.AlertDialog.Builder(activity);
                builder.SetTitle(title ?? "Ingresar texto");
                builder.SetView(edit);
                builder.SetPositiveButton("Aceptar", (_, _) =>
                {
                    var value = edit.Text ?? string.Empty;
                    var length = (int)Math.Min(maxLength, 4096u);
                    if (value.Length > length) value = value[..length];
                    GameInputQueue.Enqueue(() => inputHandler(value));
                    Report("ANDROID_KEYBOARD_SUBMITTED");
                });
                builder.SetNegativeButton("Cancelar", (_, _) => Report("ANDROID_KEYBOARD_CANCELLED"));
                builder.Show();
                Report("ANDROID_KEYBOARD_VISIBLE");
            }
            catch (Exception ex)
            {
                Persist("ANDROID_KEYBOARD_FAILED: " + ex);
            }
        });
    }

    public static void QueueNativeGameAction(Action action)
    {
        if (action != null) GameInputQueue.Enqueue(action);
    }

    public static void DrainQueuedGameInput()
    {
        while (GameInputQueue.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { ReportFatal("ANDROID_KEYBOARD_INPUT_CALLBACK_FAILED", ex); }
        }
    }

    public static void Stop()
    {
        Game? game;
        AndroidGameActivity? activity;
        lock (Sync)
        {
            game = _game;
            activity = _activity;
            _game = null;
            _activity = null;
            _status = null;
            _overlayStatus = null;
            _mobileControls = null;
            _loginControl = null;
            _chatControl = null;
            _mobileControlsDisplayed = false;
            ViewAttached = false;
        }
        Report("ANDROID_BRIDGE_STOP");
        Intersect.Client.MonoGame.Input.AndroidTouchInput.ReleaseAll();
        StopNativeKabraUi();
        ReportCleanExit();
        if (game == null || activity == null) return;
        activity.RunOnUiThread(() =>
        {
            try { game.Exit(); }
            catch (Exception ex) { Persist("ANDROID_GAME_EXIT_FAILED: " + ex); }
        });
    }
}
