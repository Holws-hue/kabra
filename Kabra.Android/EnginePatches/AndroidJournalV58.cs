using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Intersect.Client.General;
using Intersect.Enums;
using Intersect.Network.Packets.Client;
using ChatMsgPacket = Intersect.Network.Packets.Server.ChatMsgPacket;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private sealed record JournalWelcome(string Title, string Subtitle, string[] Paragraphs, string Action);
    private sealed record JournalTab(string Id, string Title, string[] Paragraphs);
    private sealed record JournalEntry(string Id, string Region, string Title, string Body);
    private sealed record JournalCatalog(string Title, JournalWelcome Welcome, JournalTab[] Tabs, JournalEntry[] News);

    private static JournalCatalog? _journalCatalog;
    private static global::Android.App.AlertDialog? _journalDialog;
    private static LinearLayout? _journalBody;
    private static int _journalPage;
    private static string _journalSection = "";
    private static readonly string[] JournalPictures = { "torres", "aldea", "ruta" };
    private static string JournalMarker => Path.Combine(Environment.CurrentDirectory,
        "resources", "kabra-local", "v54-prologo-v1.seen");

    private static string KabraReadJournalFile(string name, int limit)
    {
        try
        {
            var path = Path.Combine(Environment.CurrentDirectory, "resources", name);
            var file = new FileInfo(path);
            return file.Exists && file.Length <= limit ? File.ReadAllText(path).Trim() : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report("KABRA_V58_DIARY_FILE_UNAVAILABLE: " + ex.GetType().Name);
            return "";
        }
    }

    private static void KabraOpenJournal()
    {
        var activity = _nativeActivity;
        if (activity == null || _journalDialog?.IsShowing == true) return;
        try
        {
            _journalCatalog ??= JsonSerializer.Deserialize<JournalCatalog>(
                KabraReadJournalFile("kabra-v58-diario.json", 1024 * 1024),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            Report("KABRA_V58_DIARY_CATALOG_INVALID");
        }
        var catalog = _journalCatalog;
        if (catalog == null || catalog.Tabs.Length == 0 || catalog.News.Length == 0)
        {
            new global::Android.App.AlertDialog.Builder(activity)
                .SetTitle("Diario de Kabra")
                .SetMessage("El catálogo del Diario no está disponible.")
                .SetPositiveButton("Cerrar", (_, _) => { }).Show();
            return;
        }

        if (_journalSection.Length == 0 && File.Exists(JournalMarker))
            _journalSection = catalog.Tabs.FirstOrDefault(tab => tab.Id == "noticias")?.Id ?? catalog.Tabs[0].Id;
        var root = KabraPanel(activity);
        var title = KabraText(activity, catalog.Title, 17, true);
        title.Gravity = GravityFlags.Center;
        root.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 35)));
        var scroll = new HorizontalScrollView(activity) { HorizontalScrollBarEnabled = false };
        var tabs = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var tab in catalog.Tabs)
        {
            var go = NativeButton(activity, tab.Title);
            go.Click += (_, _) =>
            {
                JournalMarkSeen();
                _journalSection = tab.Id;
                _journalPage = 0;
                JournalPaint(activity);
                if (tab.Id == "se-busca")
                    GameInputQueue.Enqueue(() => WantedSend("state"));
            };
            tabs.AddView(go, new LinearLayout.LayoutParams(Dp(activity, 112), Dp(activity, 40)));
        }
        scroll.AddView(tabs);
        root.AddView(scroll);
        _journalBody = KabraPanel(activity);
        var screen = activity.Resources?.DisplayMetrics;
        var height = (int)((screen?.HeightPixels ?? 900) / (screen?.Density ?? 1f));
        root.AddView(KabraScroll(activity, _journalBody, Math.Clamp(height - 145, 110, 320)));
        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetView(root).SetNegativeButton("Cerrar", (_, _) => { }).Create();
        _journalDialog = dialog;
        dialog.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(_journalDialog, dialog)) return;
            _journalDialog = null;
            _journalBody = null;
        };
        dialog.Show();
        JournalEnableDrag(title, dialog);
        JournalPaint(activity);
    }

    private static void JournalMarkSeen()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(JournalMarker)!);
            using var marker = File.Open(JournalMarker, FileMode.OpenOrCreate);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report("KABRA_V58_DIARY_MARKER_FAILED: " + ex.GetType().Name);
        }
    }

    private static void JournalPaint(AndroidGameActivity activity, WantedBoard? board = null,
        string? wantedStatus = null, bool waiting = false)
    {
        var body = _journalBody;
        var catalog = _journalCatalog;
        if (body == null || catalog == null) return;
        body.RemoveAllViews();
        var section = catalog.Tabs.FirstOrDefault(tab => tab.Id == _journalSection);
        var picture = JournalPictures[section?.Id == "noticias" ? _journalPage % JournalPictures.Length :
            section?.Id == "guia" ? 2 : 0];
        var art = KabraImage(activity, "gui/kabra54_diario_" + picture + ".png");
        if (art.Drawable != null)
            body.AddView(art, new LinearLayout.LayoutParams(-1, Dp(activity, 86)));
        if (section == null)
        {
            AddContents(catalog.Welcome.Title, catalog.Welcome.Subtitle, catalog.Welcome.Paragraphs);
            HousingButton(activity, body, catalog.Welcome.Action, () =>
            {
                JournalMarkSeen();
                _journalSection = catalog.Tabs.FirstOrDefault(tab => tab.Id == "noticias")?.Id ?? catalog.Tabs[0].Id;
                JournalPaint(activity);
            });
            return;
        }
        if (section.Id == "se-busca")
        {
            AddContents(section.Title, "", section.Paragraphs);
            WantedRender(activity, body, board, wantedStatus, waiting);
            return;
        }
        if (section.Id == "noticias")
        {
            _journalPage = Math.Clamp(_journalPage, 0, catalog.News.Length - 1);
            var entry = catalog.News[_journalPage];
            AddContents(entry.Title, entry.Region, new[] { entry.Body });
            var pages = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            foreach (var offset in new[] { -1, 1 })
            {
                var index = _journalPage + offset;
                var nav = NativeButton(activity, offset < 0 ? "Anterior" : "Siguiente");
                nav.Enabled = index >= 0 && index < catalog.News.Length;
                nav.Click += (_, _) =>
                {
                    _journalPage = index;
                    JournalPaint(activity);
                };
                pages.AddView(nav, new LinearLayout.LayoutParams(0, Dp(activity, 40), 1f));
            }
            body.AddView(pages);
            return;
        }
        AddContents(section.Title, "", section.Paragraphs);
        if (section.Id == "guia")
        {
            var invite = KabraReadJournalFile("kabra_discord.txt", 512);
            if (!invite.Contains("://", StringComparison.Ordinal)) invite = "https://" + invite;
            if (Uri.TryCreate(invite, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
                uri.IsDefaultPort && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
                uri.UserInfo.Length == 0 && (uri.Host == "discord.gg" && uri.AbsolutePath.Length > 1 ||
                    uri.Host == "discord.com" && uri.AbsolutePath.StartsWith("/invite/", StringComparison.Ordinal)))
                HousingButton(activity, body, "Discord de Kabra", () =>
                {
                    try
                    {
                        activity.StartActivity(new global::Android.Content.Intent(global::Android.Content.Intent.ActionView,
                            global::Android.Net.Uri.Parse(uri.AbsoluteUri)));
                    }
                    catch (global::Android.Content.ActivityNotFoundException)
                    {
                        Report("KABRA_V58_DISCORD_NO_BROWSER");
                    }
                });
            var announcements = KabraReadJournalFile("kabra_novedades.txt", 4096);
            if (announcements.Length > 0)
                AddContents("Avisos oficiales", "", announcements.Split('\n',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(8));
        }

        void AddContents(string title, string subtitle, IEnumerable<string> paragraphs)
        {
            body.AddView(KabraText(activity, title, 15, true));
            if (!string.IsNullOrWhiteSpace(subtitle))
                body.AddView(KabraText(activity, subtitle, 11, true));
            foreach (var paragraph in paragraphs)
            {
                var line = KabraText(activity, paragraph, 13);
                line.SetPadding(0, Dp(activity, 5), 0, Dp(activity, 5));
                body.AddView(line);
            }
        }
    }

    private static void JournalEnableDrag(TextView title, global::Android.App.AlertDialog dialog)
    {
        var window = dialog.Window;
        if (window == null) return;
        float startX = 0, startY = 0;
        int initialX = 0, initialY = 0;
        title.Touch += (_, args) =>
        {
            if (args.Event is not { } pointer || window.Attributes is not { } size) return;
            if (pointer.ActionMasked == MotionEventActions.Down)
            {
                startX = pointer.RawX;
                startY = pointer.RawY;
                initialX = size.X;
                initialY = size.Y;
            }
            else if (pointer.ActionMasked == MotionEventActions.Move)
            {
                var parent = window.DecorView;
                var screen = title.Resources?.DisplayMetrics;
                var xLimit = Math.Max(0, ((screen?.WidthPixels ?? parent.Width) - parent.Width) / 2);
                var yLimit = Math.Max(0, ((screen?.HeightPixels ?? parent.Height) - parent.Height) / 2);
                size.X = Math.Clamp(initialX + (int)(pointer.RawX - startX), -xLimit, xLimit);
                size.Y = Math.Clamp(initialY + (int)(pointer.RawY - startY), -yLimit, yLimit);
                window.Attributes = size;
            }
            args.Handled = true;
        };
    }

    private static readonly Guid WantedWire = new("589cfbf3-a824-4e1e-be96-328d658bb3d6");
    private const string WantedPrefix = "KABRA_BOUNTY56_V1:";
    private sealed record WantedListing(Guid Id, string Name, int Level, long ExpiresUtc, long Bronze);
    private sealed record WantedBoard(string Status, int Level, int RequiredLevel, bool Enabled,
        bool OptedIn, long Pending, WantedListing[] Rows);
    private static Guid _wantedActor;
    private static Guid _wantedPending;
    private static long _wantedDeadline, _wantedRetry, _wantedFreshUntil;
    private static WantedBoard? _wantedBoard;

    private static void WantedSend(string operation)
    {
        var player = Globals.Me;
        var now = Environment.TickCount64;
        if (player == null || player.IsDisposed || Globals.ConnectionLost || Globals.GameState != GameStates.InGame) return;
        WantedTick();
        if (_wantedPending != Guid.Empty || now < _wantedRetry) return;
        var board = _wantedBoard;
        if (operation != "state" && (board == null || now >= _wantedFreshUntil ||
            operation == "opt-in" && (!board.Enabled || board.OptedIn || board.Level < board.RequiredLevel) ||
            operation == "opt-out" && !board.OptedIn ||
            operation == "claim" && (!board.Enabled || board.Pending <= 0))) return;
        _wantedActor = player.Id;
        _wantedPending = Guid.NewGuid();
        _wantedDeadline = now + 8500;
        _wantedRetry = now + 1350;
        try
        {
            var value = JsonSerializer.Serialize(new { op = operation, nonce = _wantedPending.ToString("N") });
            Intersect.Client.Networking.Network.SendPacket(new EventInputVariablePacket(WantedWire, false, 0, value));
            WantedPaint(board, "Esperando respuesta del tablón…", waiting: true);
        }
        catch (Exception ex)
        {
            _wantedPending = Guid.Empty;
            Report("KABRA_V58_WANTED_SEND_FAILED: " + ex.GetType().Name);
            WantedPaint(board, "No se pudo consultar el tablón.");
        }
    }

    internal static bool KabraReceiveWantedPacket(ChatMsgPacket packet)
    {
        if (packet.Type != ChatMessageType.Notice || packet.Target != "KABRA_BOUNTY56" ||
            packet.Message?.StartsWith(WantedPrefix, StringComparison.Ordinal) != true) return false;
        if (packet.Message.Length <= 12000)
            GameInputQueue.Enqueue(() => WantedApply(packet.Message));
        return true;
    }

    private static void WantedApply(string payload)
    {
        var now = Environment.TickCount64;
        if (_wantedPending == Guid.Empty || _wantedActor != Globals.Me?.Id ||
            Globals.ConnectionLost || now >= _wantedDeadline) return;
        try
        {
            using var json = JsonDocument.Parse(payload.AsMemory(WantedPrefix.Length),
                new JsonDocumentOptions { MaxDepth = 8 });
            var reply = json.RootElement;
            if (reply.GetProperty("nonce").GetString() != _wantedPending.ToString("N")) return;
            var status = reply.GetProperty("status").GetString() ?? "";
            if (status.Length > 240 || status.Any(char.IsControl)) return;
            var retry = reply.TryGetProperty("retryAfterMs", out var delay) ? delay.GetInt32() : 0;
            if (retry is < 0 or > 60000) return;
            if (retry > 0)
            {
                _wantedRetry = Math.Max(_wantedRetry, now + retry);
                _wantedPending = Guid.Empty;
                WantedPaint(_wantedBoard, status);
                return;
            }
            var rows = reply.GetProperty("rows");
            if (rows.GetArrayLength() > 3) return;
            var listings = new List<WantedListing>();
            var ids = new HashSet<Guid>();
            foreach (var row in rows.EnumerateArray())
            {
                var id = Guid.ParseExact(row.GetProperty("id").GetString() ?? "", "N");
                var name = row.GetProperty("name").GetString() ?? "";
                var level = row.GetProperty("level").GetInt32();
                var expiry = row.GetProperty("expiresUtc").GetInt64();
                var price = row.GetProperty("bronze").GetInt64();
                if (id == Guid.Empty || !ids.Add(id) || name.Length is 0 or > 64 ||
                    name.Any(char.IsControl) || level < 1 || expiry <= 0 || price <= 0) return;
                listings.Add(new(id, name, level, expiry, price));
            }
            var result = new WantedBoard(status, reply.GetProperty("level").GetInt32(),
                reply.GetProperty("requiredLevel").GetInt32(), reply.GetProperty("enabled").GetBoolean(),
                reply.GetProperty("optedIn").GetBoolean(), reply.GetProperty("pending").GetInt64(), listings.ToArray());
            if (result.Level < 0 || result.RequiredLevel < 0 || result.Pending < 0) return;
            _wantedPending = Guid.Empty;
            _wantedBoard = result;
            _wantedFreshUntil = now + 65000;
            WantedPaint(result, status);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or
            KeyNotFoundException or FormatException or OverflowException)
        {
            Report("KABRA_V58_WANTED_REPLY_INVALID: " + ex.GetType().Name);
        }
    }

    private static void WantedTick()
    {
        if (_wantedActor == Guid.Empty) return;
        if (Globals.ConnectionLost || Globals.GameState != GameStates.InGame || _wantedActor != Globals.Me?.Id)
        {
            _wantedActor = _wantedPending = Guid.Empty;
            _wantedBoard = null;
            _wantedDeadline = _wantedRetry = _wantedFreshUntil = 0;
            WantedPaint(null, "Entrá con un personaje para consultar el tablón.");
            return;
        }
        var now = Environment.TickCount64;
        if (_wantedPending != Guid.Empty && now >= _wantedDeadline)
        {
            _wantedPending = Guid.Empty;
            _wantedBoard = null;
            WantedPaint(null, "El servidor no respondió. Volvé a consultar.");
        }
        else if (_wantedPending == Guid.Empty && _wantedBoard != null && now >= _wantedFreshUntil)
        {
            _wantedBoard = null;
            WantedPaint(null, "Actualizá el tablón para ver los carteles vigentes.");
        }
    }

    private static void WantedPaint(WantedBoard? board, string status, bool waiting = false)
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            if (_journalDialog?.IsShowing != true || _journalSection != "se-busca") return;
            JournalPaint(activity, board, status, waiting);
        });
    }

    private static void WantedRender(AndroidGameActivity activity, LinearLayout body,
        WantedBoard? board, string? status, bool waiting)
    {
        body.AddView(KabraText(activity, status ?? board?.Status ?? "Consultá el tablón para ver los carteles del servidor."));
        if (board != null)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var item in board.Rows.Where(item => item.ExpiresUtc > now))
                body.AddView(KabraText(activity, $"{item.Name} · Nivel {item.Level} · {item.Bronze:N0} Bronce"));
            if (!waiting && board.Enabled && board.Level >= board.RequiredLevel)
                HousingButton(activity, body, board.OptedIn ? "Dejar de participar" : "Participar",
                    () => HousingConfirm(activity, board.OptedIn ? "¿Dejar de participar?" :
                        "¿Participar? Otros jugadores podrán encontrarte en sus carteles.",
                        () => WantedSend(board.OptedIn ? "opt-out" : "opt-in")));
            if (!waiting && board.Enabled && board.Pending > 0)
                HousingButton(activity, body, $"Cobrar {board.Pending:N0} Bronce",
                    () => HousingConfirm(activity, "¿Cobrar la recompensa pendiente?", () => WantedSend("claim")));
        }
        if (!waiting)
            HousingButton(activity, body, "Consultar tablón", () => GameInputQueue.Enqueue(() => WantedSend("state")));
    }
}
