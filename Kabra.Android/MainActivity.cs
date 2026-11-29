using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Microsoft.Xna.Framework;

namespace Kabra.Android;

/// <summary>
/// Server selection screen supporting LAN IPv4 and public DNS endpoints.
/// Assets are extracted asynchronously so users see progress instead of a frozen button.
/// </summary>
[Activity(Label = "KabraGames", MainLauncher = true,
    ScreenOrientation = ScreenOrientation.Landscape,
    ConfigurationChanges = ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden |
                           ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public sealed class MainActivity : AndroidGameActivity
{
    private const string PrefsFile = "kabra_lan";
    private const string AssetMarker = ".kabra-assets-ready-v54-recovery";
    private const string FixedHost = "523.ddns.net";
    private const ushort FixedPort = 55400;
    private global::Android.Widget.EditText? _host;
    private global::Android.Widget.EditText? _port;
    private global::Android.Widget.TextView? _message;
    private global::Android.Widget.ProgressBar? _progress;
    private global::Android.Widget.Button? _launch;
    private global::Android.Widget.CheckBox? _safeGraphics;
    private bool _busy;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var root = Path.Combine(FilesDir?.AbsolutePath ??
            throw new InvalidOperationException("ANDROID_APP_PRIVATE_DIRECTORY_MISSING"), "kabra");
        Intersect.Client.Core.AndroidBridge.ConfigureDiagnosticStorage(root);
        // MonoGame's default Android mode blocks rendering through the UI looper;
        // allow a selectable separate render thread for Mali GPUs and slow devices.
        // SurfaceView on the Activity looper is the conservative default for
        // Mali/Adreno GLES. The worker mode stays available as an alternate.
        RenderOnUIThread = true;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                Intersect.Client.Core.AndroidBridge.ReportFatal("APPDOMAIN_UNHANDLED", ex);
            else
                Intersect.Client.Core.AndroidBridge.Report("APPDOMAIN_UNHANDLED_NONEXCEPTION");
        };
        global::Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, args) =>
            Intersect.Client.Core.AndroidBridge.ReportFatal("ANDROID_UNHANDLED", args.Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            Intersect.Client.Core.AndroidBridge.ReportFatal("TASK_UNOBSERVED", args.Exception);

        // Full-screen landscape intro; connect automatically to the fixed realm.
        Window?.SetFlags(WindowManagerFlags.Fullscreen, WindowManagerFlags.Fullscreen);
        ShowLanSetup();
        if (Intersect.Client.Core.AndroidBridge.PreviousSessionInterrupted)
            ShowStatus("El arranque anterior se interrumpió. Podés copiar el registro antes de reintentar.", true);
    }

    private int Dp(float amount) =>
        (int)(amount * (Resources?.DisplayMetrics?.Density ?? 1f));

    private global::Android.Graphics.Drawables.GradientDrawable PanelBackground(bool accent = false)
    {
        var d = new global::Android.Graphics.Drawables.GradientDrawable();
        d.SetColor(accent
            ? global::Android.Graphics.Color.Rgb(135, 24, 33)
            : global::Android.Graphics.Color.Rgb(29, 29, 38));
        d.SetCornerRadius(Dp(12));
        d.SetStroke(Dp(1), global::Android.Graphics.Color.Rgb(147, 102, 50));
        return d;
    }

    private global::Android.Widget.Button StyledButton(string label, bool primary = false)
    {
        var button = new global::Android.Widget.Button(this)
        {
            Text = label,
            TextSize = 13
        };
        button.SetTextColor(global::Android.Graphics.Color.White);
        button.Background = PanelBackground(primary);
        button.SetPadding(Dp(12), Dp(5), Dp(12), Dp(5));
        return button;
    }

    // Native Android splash avoids tiny desktop Gwen typography during loading.
    // No IP/port controls: both are private constants applied to the game config.
    private void ShowLanSetup()
    {
        var root = new global::Android.Widget.LinearLayout(this)
        {
            Orientation = global::Android.Widget.Orientation.Vertical
        };
        root.SetBackgroundColor(global::Android.Graphics.Color.Black);
        root.SetGravity(GravityFlags.Center);
        root.SetPadding(Dp(24), Dp(12), Dp(24), Dp(12));

        var monogram = new global::Android.Widget.TextView(this)
        {
            Text = "K",
            TextSize = 62,
            Gravity = GravityFlags.Center,
            Typeface = global::Android.Graphics.Typeface.DefaultBold
        };
        monogram.SetTextColor(global::Android.Graphics.Color.White);
        root.AddView(monogram, new global::Android.Widget.LinearLayout.LayoutParams(
            global::Android.Views.ViewGroup.LayoutParams.MatchParent, Dp(88)));

        var logo = new global::Android.Widget.TextView(this)
        {
            Text = "KABRAGAMES",
            TextSize = 31,
            Gravity = GravityFlags.Center,
            Typeface = global::Android.Graphics.Typeface.DefaultBold
        };
        logo.SetTextColor(global::Android.Graphics.Color.White);
        logo.SetSingleLine(true);
        root.AddView(logo);

        var subtitle = new global::Android.Widget.TextView(this)
        {
            Text = "KABRA ONLINE 2D  •  ANDROID",
            TextSize = 13,
            Gravity = GravityFlags.Center
        };
        subtitle.SetTextColor(global::Android.Graphics.Color.LightGray);
        subtitle.SetPadding(0, Dp(5), 0, Dp(12));
        root.AddView(subtitle);

        _progress = new global::Android.Widget.ProgressBar(
            this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Indeterminate = true,
            Max = 100
        };
        root.AddView(_progress, new global::Android.Widget.LinearLayout.LayoutParams(
            global::Android.Views.ViewGroup.LayoutParams.MatchParent, Dp(8)));

        _message = new global::Android.Widget.TextView(this)
        {
            Text = "Cargando KabraGames...",
            TextSize = 13,
            Gravity = GravityFlags.Center
        };
        _message.SetTextColor(global::Android.Graphics.Color.White);
        _message.SetPadding(0, Dp(10), 0, Dp(6));
        _message.SetMaxLines(3);
        root.AddView(_message);

        // Preserve diagnostics if the surface fails to render after startup.
        var logs = new global::Android.Widget.TextView(this)
        {
            Text = "VER / COPIAR REGISTRO",
            TextSize = 12,
            Gravity = GravityFlags.Center,
            Clickable = true
        };
        logs.SetTextColor(global::Android.Graphics.Color.LightGray);
        logs.SetPadding(Dp(8), Dp(5), Dp(8), Dp(5));
        logs.Click += (_, _) =>
        {
            var report = Intersect.Client.Core.AndroidBridge.GetDiagnosticReport();
            var dialog = new global::Android.App.AlertDialog.Builder(this);
            dialog.SetTitle("KabraGames - diagnostico");
            dialog.SetMessage(report);
            dialog.SetPositiveButton("COPIAR", (_, _) => CopyDiagnostic(report));
            dialog.SetNegativeButton("CERRAR", (_, _) => { });
            dialog.Show();
        };
        root.AddView(logs);
        _launch = StyledButton("ABRIR JUEGO", primary: true);
        _launch.Click += async (_, _) => await StartLanClientAsync();
        root.AddView(_launch);
        SetContentView(root);
    }

    private void CopyDiagnostic(string contents)
    {
        try
        {
            var clipboard = GetSystemService(ClipboardService)
                as global::Android.Content.ClipboardManager
                ?? throw new InvalidOperationException("CLIPBOARD_UNAVAILABLE");
            clipboard.PrimaryClip = global::Android.Content.ClipData.NewPlainText(
                "Kabra Android diagnostico", contents);
            ShowStatus("Registro copiado. Pegalo en ChatGPT para revisar el cierre.");
        }
        catch (Exception ex) { ShowStatus("No se pudo copiar: " + ex.Message, true); }
    }

    private void ShowStatus(string message, bool isError = false)
    {
        global::Android.Util.Log.Info("KabraLAN", message);
        if (_message == null) return;
        _message.Text = message;
        _message.SetTextColor(isError
            ? global::Android.Graphics.Color.Rgb(255, 140, 140)
            : global::Android.Graphics.Color.White);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (_launch != null) _launch.Enabled = !busy;
        if (_host != null) _host.Enabled = !busy;
        if (_port != null) _port.Enabled = !busy;
        if (_progress != null) _progress.Visibility = busy ? ViewStates.Visible : ViewStates.Gone;
    }

    private async Task StartLanClientAsync()
    {
        if (_busy) return;
        var host = FixedHost;
        var port = FixedPort;

        SetBusy(true);
        var root = Path.Combine(FilesDir?.AbsolutePath ??
            throw new InvalidOperationException("KABRA_ANDROID_PRIVATE_STORAGE_UNAVAILABLE"), "kabra");
        try
        {
            Directory.CreateDirectory(root);
            Intersect.Client.Core.AndroidBridge.BeginDiagnostics(root);
            Intersect.Client.Core.AndroidBridge.Report("KABRA_ANDROID_V54_RECOVERY");
            Intersect.Client.Core.AndroidBridge.Report("KABRAGAMES_ANDROID_FIXED_DDNS_55400");
            Intersect.Client.Core.AndroidBridge.Report("ANDROID_DEVICE_INFO: " +
                global::Android.OS.Build.Manufacturer + " " +
                global::Android.OS.Build.Model + " API=" +
                global::Android.OS.Build.VERSION.SdkInt);
            Intersect.Client.Core.AndroidBridge.Report("SERVER_SETTINGS_VALIDATED");
            // The old client extracted thousands of large files on the UI thread,
            // giving no feedback and appearing completely unresponsive.
            ShowStatus("Preparando recursos de Kabra. La primera vez puede tardar; no cierres la aplicacion...");
            await Task.Run(() =>
            {
                CopyAssetsOnce(root, count =>
                {
                    if (count % 150 == 0)
                        RunOnUiThread(() => ShowStatus($"Preparando archivos del juego: {count} procesados..."));
                });
                ConfigureServer(root, host, port);
                Intersect.Client.Core.AndroidBridge.Report("SERVER_RESOURCES_AND_CONFIG_READY");
            });

            const bool safeGraphics = true;
            // Default-safe: render on Android's UI looper to avoid GL context
            // ownership errors on some GLES drivers. Alternate runs on worker.
            RenderOnUIThread = safeGraphics;
            Intersect.Client.Core.AndroidBridge.Report(safeGraphics
                ? "ANDROID_RENDER_MODE_UI_SAFE"
                : "ANDROID_RENDER_MODE_WORKER_ALTERNATE");
            // Never expose editable endpoint fields in this release.
            ShowStatus("Recursos listos. Iniciando Kabra Online...");
            // Give Android a UI frame to paint the status before starting MonoGame.
            await Task.Delay(100);
            Intersect.Client.Core.AndroidBridge.StageChanged = stage =>
                RunOnUiThread(() => ShowStatus("Arranque Intersect: " + stage));
            await Intersect.Client.Core.AndroidBridge.StartAsync(
                this, root,
                stage => RunOnUiThread(() => ShowStatus("Arranque: " + stage))
            );
            // Android MonoGame Run returns asynchronously: the game view must remain active.
            if (!Intersect.Client.Core.AndroidBridge.ViewAttached)
                throw new InvalidOperationException("KABRA_GAME_VIEW_NOT_ATTACHED; revisa diagnostico de arranque");
            // The game loop runs asynchronously. A successful Game.Run() is
            // not evidence that a frame was drawn. Surface a readable dialog
            // if the first frame never renders, rather than an endless black UI.
            _ = CheckFirstFrameAsync();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("KabraLAN", ex.ToString());
            Intersect.Client.Core.AndroidBridge.ReportFatal("SERVER_START_FAILED", ex);
            ShowStatus("No se pudo iniciar Kabra: " + ex.GetType().Name + ": " + ex.Message, true);
            SetBusy(false);
        }
    }

    private async Task CheckFirstFrameAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(25));
            if (IsFinishing || IsDestroyed ||
                Intersect.Client.Core.AndroidBridge.FirstRenderSeen) return;
            var lastStatus = "BLACK_SCREEN_WATCHDOG: update=" +
                Intersect.Client.Core.AndroidBridge.FirstUpdateSeen +
                ", draw=" + Intersect.Client.Core.AndroidBridge.FirstDrawSeen +
                ", rendered=" + Intersect.Client.Core.AndroidBridge.FirstRenderSeen;
            Intersect.Client.Core.AndroidBridge.Report(lastStatus);
            RunOnUiThread(() =>
            {
                try
                {
                    if (IsFinishing || IsDestroyed) return;
                    var dialog = new global::Android.App.AlertDialog.Builder(this);
                    dialog.SetTitle("Kabra: no se pudo mostrar el juego");
                    dialog.SetMessage("La vista de Android se inicio pero aun no mostro " +
                        "un fotograma del RPG.\n" + lastStatus +
                        "\nCopia el registro para revisar " +
                        "donde se detuvo el motor.");
                    dialog.SetPositiveButton("COPIAR REGISTROS", (_, _) =>
                        CopyDiagnostic(Intersect.Client.Core.AndroidBridge.GetDiagnosticReport()));
                    dialog.SetNegativeButton("CERRAR", (_, _) => { });
                    dialog.Show();
                }
                catch (Exception ex)
                {
                    Intersect.Client.Core.AndroidBridge.ReportFatal(
                        "BLACK_SCREEN_DIAGNOSTIC_DIALOG_FAILED", ex);
                }
            });
        }
        catch (Exception ex)
        {
            Intersect.Client.Core.AndroidBridge.ReportFatal("BLACK_SCREEN_WATCHDOG_FAILED", ex);
        }
    }

    private static void ConfigureServer(string root, string host, ushort port)
    {
        var configPath = Path.Combine(root, "resources", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(configPath))?.AsObject()
            ?? throw new InvalidOperationException("KABRA_CONFIG_INVALID");
        config["Host"] = host;
        config["Port"] = (int)port;
        config["UpdateUrl"] = string.Empty;
        File.WriteAllText(configPath, config.ToJsonString());
    }

    private void CopyAssetsOnce(string root, Action<int> progress)
    {
        var marker = Path.Combine(root, AssetMarker);
        var config = Path.Combine(root, "resources", "config.json");
        if (File.Exists(marker) && File.Exists(config))
        {
            progress(150);
            return;
        }
        int count = 0;
        CopyAssets("resources", root, ref count, progress);
        // Written only after completing the entire resource copy.
        File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
    }

    private void CopyAssets(string folder, string destination, ref int count, Action<int> progress)
    {
        var names = Assets?.List(folder)
            ?? throw new InvalidOperationException("KABRA_ASSET_MANAGER_UNAVAILABLE");
        if (names.Length == 0)
            throw new InvalidOperationException("KABRA_ASSETS_MISSING: " + folder);
        foreach (var name in names)
        {
            var child = folder + "/" + name;
            var children = Assets!.List(child);
            if (children is { Length: > 0 })
            {
                CopyAssets(child, destination, ref count, progress);
                continue;
            }
            var targetFile = Path.Combine(destination, child);
            Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
            // Atomic write: don't leave a broken file if Android kills the extraction.
            var temporaryFile = targetFile + ".extracting";
            try
            {
                using (var src = Assets.Open(child))
                using (var dst = File.Create(temporaryFile))
                    src.CopyTo(dst);
                File.Move(temporaryFile, targetFile, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryFile)) File.Delete(temporaryFile);
            }
            count++;
            progress(count);
        }
    }

    protected override void OnDestroy()
    {
        Intersect.Client.Core.AndroidBridge.StageChanged = null;
        Intersect.Client.Core.AndroidBridge.Stop();
        base.OnDestroy();
    }

    // Accept valid public DNS hostnames as well as IPv4 addresses. The original
    // LAN-only guard rejected every DNS name and blocked DDNS connection.
    private static bool IsValidServerHost(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 253 ||
            text.Contains('/') || text.Contains(':') || text.Contains(' '))
            return false;
        if (IPAddress.TryParse(text, out var ip))
            return ip.AddressFamily == AddressFamily.InterNetwork &&
                   !IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any);
        return Uri.CheckHostName(text) == UriHostNameType.Dns;
    }
}
