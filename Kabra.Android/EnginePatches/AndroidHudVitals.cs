using System;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Generic;
using Android.Views;
using Android.Widget;
using Android.Graphics;

using Microsoft.Xna.Framework;
using MobileColor = Android.Graphics.Color;
using MobileCanvas = Android.Graphics.Canvas;
using MobilePaint = Android.Graphics.Paint;
using MobilePaintFlags = Android.Graphics.PaintFlags;

namespace Intersect.Client.Core;

/// <summary>
/// Android-specific, truly data-bound player vitals, readable chat and compact
/// navigational radar. Survival status appears as unavailable until corresponding
/// server-side custom packets are ported; the UI never invents percentages.
/// </summary>
public static partial class AndroidBridge
{
    private static TextView? _kabraPlayerTitle;
    private static TextView? _kabraHpText;
    private static TextView? _kabraMpText;
    private static TextView? _kabraExperienceText;
    private static ProgressBar? _kabraHpBar;
    private static ProgressBar? _kabraMpBar;
    private static ProgressBar? _kabraStaminaBar;
    private static TextView? _kabraStaminaText;
    private static readonly Dictionary<string, TextView> KabraStatusReadouts = new();
    private static long _kabraUiNextRefresh;
    private static TextView? _kabraChatMessages;
    private static TextView? _kabraRadarMapLabel;
    private static KabraNativeRadarView? _kabraRadarView;
    private static LinearLayout? _kabraStatusDrawer;
    private static string _kabraLastMapName = "";
    private static int _kabraLastX;
    private static int _kabraLastY;

    private static void InstallKabraNativeInfo(AndroidGameActivity activity, FrameLayout hud)
    {
        int D(int value) => Dp(activity, value);

        // PlayerBox: real vitals sourced from Intersect.Client.General.Globals.Me.
        var player = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        player.SetPadding(D(10), D(6), D(10), D(6));
        player.Background = NativeBackground(activity);
        _kabraPlayerTitle = NativeText(activity, "KABRA · CARGANDO PERSONAJE", 12,
            MobileColor.Rgb(242, 206, 147), true);
        player.AddView(_kabraPlayerTitle, new LinearLayout.LayoutParams(-1, D(26)));
        var hpRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _kabraHpText = NativeText(activity, "HP  — / —", 11, MobileColor.Rgb(251, 213, 208), true);
        hpRow.AddView(_kabraHpText, new LinearLayout.LayoutParams(-1, D(19)));
        player.AddView(hpRow);
        _kabraHpBar = MakeKabraVitalBar(activity, MobileColor.Rgb(221, 72, 79));
        player.AddView(_kabraHpBar, new LinearLayout.LayoutParams(-1, D(7)));
        _kabraMpText = NativeText(activity, "MP  — / —", 11, MobileColor.Rgb(205, 227, 252), true);
        player.AddView(_kabraMpText, new LinearLayout.LayoutParams(-1, D(19)));
        _kabraMpBar = MakeKabraVitalBar(activity, MobileColor.Rgb(69, 148, 235));
        player.AddView(_kabraMpBar, new LinearLayout.LayoutParams(-1, D(7)));
        _kabraStaminaText = NativeText(activity, "AGUANTE  —  ·  servidor", 10,
            MobileColor.Rgb(242, 200, 140), true);
        player.AddView(_kabraStaminaText, new LinearLayout.LayoutParams(-1, D(19)));
        _kabraStaminaBar = MakeKabraVitalBar(activity, MobileColor.Rgb(235, 165, 71));
        player.AddView(_kabraStaminaBar, new LinearLayout.LayoutParams(-1, D(8)));
        _kabraExperienceText = NativeText(activity, "EXP —  ·  B / P / O: consultar inventario",
            9, MobileColor.Rgb(204, 196, 178));
        player.AddView(_kabraExperienceText, new LinearLayout.LayoutParams(-1, D(18)));
        var pParams = new FrameLayout.LayoutParams(D(278), D(140),
            GravityFlags.Left | GravityFlags.Top);
        pParams.LeftMargin = D(8);
        pParams.TopMargin = D(8);
        hud.AddView(player, pParams);

        // Chat is legible even when desktop XNB fonts have older type readers.
        var chat = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        chat.Background = NativeBackground(activity);
        chat.SetPadding(D(7), D(4), D(7), D(4));
        var chatTitle = NativeText(activity, "CHAT  ·  TODOS LOS CANALES", 10,
            MobileColor.Rgb(225, 199, 148), true);
        chatTitle.Click += (_, _) => NativeOpenChat();
        chat.AddView(chatTitle, new LinearLayout.LayoutParams(-1, D(20)));
        _kabraChatMessages = NativeText(activity, "", 10, MobileColor.Rgb(243, 235, 216));
        _kabraChatMessages.Gravity = GravityFlags.Top;
        _kabraChatMessages.SetMaxLines(4);
        chat.AddView(_kabraChatMessages, new LinearLayout.LayoutParams(-1, 0, 1f));
        var chatSend = MobileAction(activity, "ESCRIBIR MENSAJE", NativeOpenChat);
        chat.AddView(chatSend, new LinearLayout.LayoutParams(-1, D(27)));
        var chatParams = new FrameLayout.LayoutParams(D(286), D(124),
            GravityFlags.Left | GravityFlags.Bottom);
        chatParams.LeftMargin = D(8);
        chatParams.BottomMargin = D(167);
        hud.AddView(chat, chatParams);

        // Native circular compass/radar. Position comes from the actual player.
        // This is not a fabricated terrain map; a full tile minimap requires
        // porting Kabra's custom map renderer from the modified Windows EXE.
        var radarPanel = new FrameLayout(activity);
        _kabraRadarView = new KabraNativeRadarView(activity);
        radarPanel.AddView(_kabraRadarView,
            new FrameLayout.LayoutParams(D(142), D(142), GravityFlags.Top | GravityFlags.CenterHorizontal));
        _kabraRadarMapLabel = NativeText(activity, "CARGANDO MAPA", 10,
            MobileColor.Rgb(241, 208, 168), true);
        _kabraRadarMapLabel.Gravity = GravityFlags.Center;
        var radarNameParams = new FrameLayout.LayoutParams(D(142), D(24),
            GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        radarPanel.AddView(_kabraRadarMapLabel, radarNameParams);
        radarPanel.Clickable = true;
        radarPanel.Click += (_, _) =>
        {
            var dialog = new global::Android.App.AlertDialog.Builder(activity);
            dialog.SetTitle("Ubicación en Kabra");
            dialog.SetMessage($"{_kabraLastMapName}\nCoordenadas: {_kabraLastX}, {_kabraLastY}\n" +
                "Radar móvil simplificado; el mapa completo de Windows requiere portar su renderizador.");
            dialog.SetPositiveButton("ACEPTAR", (_, _) => {});
            dialog.Show();
        };
        var radarParams = new FrameLayout.LayoutParams(D(150), D(169),
            GravityFlags.Right | GravityFlags.Top);
        radarParams.RightMargin = D(6);
        radarParams.TopMargin = D(5);
        hud.AddView(radarPanel, radarParams);

        // Status widgets reflect the actual server notices parsed by
        // AndroidKabraV56Mechanics. Three icons come from the updated V2 assets.
        KabraStatusReadouts.Clear();
        var stateStrip = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        stateStrip.SetGravity(GravityFlags.Center);
        var statuses = new (string Symbol, string Name, string Image)[]
        {
            ("🍖", "Hambre", ""),
            ("💧", "Sed", ""),
            ("🩸", "Hemorragia", ""),
            ("💤", "Sueño", "gui/kabra_694_sueno.png"),
            ("⚡", "Aguante", "gui/kabra_stamina_run.png"),
            ("🌙", "Cansancio", "gui/kabra_696_cansancio.png"),
            ("🫧", "Oxígeno", "")
        };
        foreach (var (symbol, name, asset) in statuses)
        {
            var tile = new FrameLayout(activity);
            tile.Background = NativeBackground(activity);
            tile.Clickable = true;
            tile.ContentDescription = name + ": esperando estado del servidor";
            var bitmap = string.IsNullOrEmpty(asset) ? null : MobileBitmap(asset);
            if (bitmap != null)
            {
                var icon = new ImageView(activity);
                icon.SetScaleType(ImageView.ScaleType.FitCenter);
                icon.SetImageBitmap(bitmap);
                tile.AddView(icon, new FrameLayout.LayoutParams(D(23), D(23),
                    GravityFlags.CenterHorizontal | GravityFlags.Top));
            }
            else
            {
                var emoji = NativeText(activity, symbol, 15);
                emoji.Gravity = GravityFlags.Center;
                tile.AddView(emoji, new FrameLayout.LayoutParams(-1, D(24),
                    GravityFlags.Top));
            }
            var number = NativeText(activity, "—", 9,
                MobileColor.Rgb(242, 225, 195), true);
            number.Gravity = GravityFlags.Center;
            tile.AddView(number, new FrameLayout.LayoutParams(-1, D(17),
                GravityFlags.Bottom));
            KabraStatusReadouts[name] = number;
            tile.Click += (_, _) =>
            {
                new global::Android.App.AlertDialog.Builder(activity)
                    .SetTitle(name)
                    .SetMessage(KabraStatusDescriptionFor(name))
                    .SetPositiveButton("CERRAR", (_, _) => { })
                    .Show();
            };
            var lp = new LinearLayout.LayoutParams(D(37), D(41));
            lp.LeftMargin = D(2);
            stateStrip.AddView(tile, lp);
        }
        var stateParams = new FrameLayout.LayoutParams(D(280), D(43),
            GravityFlags.Top | GravityFlags.Right);
        stateParams.TopMargin = D(10);
        stateParams.RightMargin = D(164);
        hud.AddView(stateStrip, stateParams);
        Report("KABRA_NATIVE_HP_MP_CHAT_AND_STATUS_READY");
    }

    private static ProgressBar MakeKabraVitalBar(AndroidGameActivity activity,
        MobileColor color)
    {
        var progress = new ProgressBar(activity, null,
            global::Android.Resource.Attribute.ProgressBarStyleHorizontal);
        progress.Max = 1000;
        progress.Progress = 0;
        progress.ProgressTintList = global::Android.Content.Res.ColorStateList.ValueOf(color);
        return progress;
    }

    private readonly record struct KabraNativeVitalsSnapshot(
        string Name, int Level, long Hp, long MaxHp, long Mp, long MaxMp,
        long Experience, string Map, int X, int Y, string Chat);

    private static void RefreshKabraNativeInfo()
    {
        var activity = _nativeActivity;
        if (activity == null || !_mobileHudVisible) return;
        if (Environment.TickCount64 < _kabraUiNextRefresh) return;
        _kabraUiNextRefresh = Environment.TickCount64 + 240;
        var me = Intersect.Client.General.Globals.Me;
        if (me == null) return;
        var hp = (int)global::Intersect.Enums.Vital.Health;
        var mp = (int)global::Intersect.Enums.Vital.Mana;
        if (me.Vital.Length <= Math.Max(hp, mp) ||
            me.MaxVital.Length <= Math.Max(hp, mp)) return;

        var mapName = Intersect.Client.Maps.MapInstance.Get(me.MapId)?.Name ?? "Mapa desconocido";
        var messages = Intersect.Client.Interface.Game.Chat.ChatboxMsg.GetMessages();
        var last = string.Join("\n", messages.TakeLast(3)
            .Select(x => x.Message ?? "").Where(x => !string.IsNullOrWhiteSpace(x)));
        var snapshot = new KabraNativeVitalsSnapshot(
            me.Name ?? "", me.Level, me.Vital[hp], me.MaxVital[hp],
            me.Vital[mp], me.MaxVital[mp], me.Experience,
            mapName, me.X, me.Y, last);
        var kabraState = KabraGetSnapshot();
        activity.RunOnUiThread(() =>
        {
            if (_kabraPlayerTitle == null) return;
            _kabraPlayerTitle.Text = snapshot.Name + "  ·  NIVEL " + snapshot.Level;
            _kabraHpText!.Text = $"HP  {snapshot.Hp:N0} / {snapshot.MaxHp:N0}";
            _kabraMpText!.Text = $"MP  {snapshot.Mp:N0} / {snapshot.MaxMp:N0}";
            _kabraHpBar!.Progress = PercentKabra(snapshot.Hp, snapshot.MaxHp);
            _kabraMpBar!.Progress = PercentKabra(snapshot.Mp, snapshot.MaxMp);
            if (_kabraStaminaBar != null && _kabraStaminaText != null)
            {
                if (kabraState.MaxStamina > 0)
                {
                    _kabraStaminaText.Text = $"AGUANTE  {kabraState.Stamina} / {kabraState.MaxStamina}" +
                        (kabraState.Exhausted ? " · AGOTADO" : kabraState.Running ? " · CORRIENDO" : "");
                    _kabraStaminaBar.Progress =
                        PercentKabra(kabraState.Stamina, kabraState.MaxStamina);
                }
                else
                {
                    _kabraStaminaText.Text = "AGUANTE  —  ·  esperando servidor";
                    _kabraStaminaBar.Progress = 0;
                }
            }
            KabraRefreshStatusIndicators(kabraState);
            _kabraExperienceText!.Text = $"EXP {snapshot.Experience:N0}  ·  Monedero: dentro del inventario";
            _kabraChatMessages!.Text = snapshot.Chat;
            _kabraRadarMapLabel!.Text = snapshot.Map;
            _kabraLastMapName = snapshot.Map;
            _kabraLastX = snapshot.X;
            _kabraLastY = snapshot.Y;
            _kabraRadarView?.SetPosition(snapshot.X, snapshot.Y);
        });
    }

    private static void KabraRefreshStatusIndicators(KabraServerSnapshot s)
    {
        void Set(string name, string value, bool warning = false)
        {
            if (!KabraStatusReadouts.TryGetValue(name, out var view)) return;
            view.Text = value;
            view.SetTextColor(warning ? MobileColor.Rgb(252, 115, 97)
                : MobileColor.Rgb(239, 217, 180));
        }
        Set("Hambre", s.Hunger >= 0 ? s.Hunger + "%" : "—",
            s.Hunger >= 0 && s.Hunger <= 25);
        Set("Sed", s.Thirst >= 0 ? s.Thirst + "%" : "—",
            s.Thirst >= 0 && s.Thirst <= 25);
        Set("Hemorragia", s.Bleeding.HasValue ?
            (s.Bleeding.Value ? "!" : "OK") : "—", s.Bleeding == true);
        Set("Sueño", s.SleepMode < 0 ? "—" : s.SleepMode switch {
            1 => "Zzz", 2 => "Zzz", 3 => "OK", 4 => "!", _ => "OK" },
            s.SleepMode is 1 or 4);
        int staminaPercent = s.MaxStamina > 0
            ? (int)Math.Round(100.0 * s.Stamina / s.MaxStamina) : -1;
        Set("Aguante", staminaPercent >= 0 ? staminaPercent + "%" : "—",
            s.Exhausted || staminaPercent is >= 0 and <= 25);
        Set("Cansancio", s.Energy >= 0 ? s.Energy + "%" : "—",
            s.Energy is >= 0 and <= 25);
        int oxygenPercent = s.OxygenUsed >= 0
            ? (int)Math.Clamp(100d * (12000 - s.OxygenUsed) / 12000, 0, 100) : -1;
        Set("Oxígeno", oxygenPercent >= 0 ? oxygenPercent + "%" : "—",
            oxygenPercent is >= 0 and <= 25);
    }

    private static int PercentKabra(long value, long max)
        => max <= 0 ? 0 : (int)Math.Clamp(1000d * value / max, 0, 1000);

    private static void StopKabraNativeInfo()
    {
        _kabraPlayerTitle = null;
        _kabraHpText = null;
        _kabraMpText = null;
        _kabraExperienceText = null;
        _kabraHpBar = null;
        _kabraMpBar = null;
        _kabraStaminaBar = null;
        _kabraStaminaText = null;
        KabraStatusReadouts.Clear();
        _kabraUiNextRefresh = 0;
        _kabraChatMessages = null;
        _kabraRadarMapLabel = null;
        _kabraRadarView = null;
        _kabraStatusDrawer = null;
        _kabraLastMapName = "";
        _kabraLastX = 0;
        _kabraLastY = 0;
    }
}

/// <summary>
/// Compact live position radar; does NOT pretend to know undisclosed map tiles.
/// </summary>
internal sealed class KabraNativeRadarView : Android.Views.View
{
    private readonly MobilePaint _paint = new(MobilePaintFlags.AntiAlias);
    private int _x, _y;

    public KabraNativeRadarView(Android.Content.Context context) : base(context)
    {
        Clickable = false;
    }

    public void SetPosition(int x, int y)
    {
        if (_x == x && _y == y) return;
        _x = x;
        _y = y;
        Invalidate();
    }

    protected override void OnDraw(MobileCanvas? canvas)
    {
        base.OnDraw(canvas);
        if (canvas == null) return;
        var cx = Width / 2f;
        var cy = Height / 2f;
        var radius = Math.Min(Width, Height) * .48f;
        _paint.SetStyle(MobilePaint.Style.Fill);
        _paint.Color = MobileColor.Argb(232, 13, 28, 34);
        canvas.DrawCircle(cx, cy, radius, _paint);
        _paint.SetStyle(MobilePaint.Style.Stroke);
        _paint.StrokeWidth = Math.Max(2f, radius * .04f);
        _paint.Color = MobileColor.Rgb(208, 169, 106);
        canvas.DrawCircle(cx, cy, radius - 2f, _paint);
        _paint.StrokeWidth = 1f;
        _paint.Color = MobileColor.Argb(135, 151, 184, 178);
        canvas.DrawLine(cx - radius * .8f, cy, cx + radius * .8f, cy, _paint);
        canvas.DrawLine(cx, cy - radius * .8f, cx, cy + radius * .8f, _paint);
        canvas.DrawCircle(cx, cy, radius * .52f, _paint);
        _paint.SetStyle(MobilePaint.Style.Fill);
        _paint.Color = MobileColor.Rgb(255, 222, 164);
        _paint.TextSize = radius * .25f;
        _paint.TextAlign = Paint.Align.Center;
        canvas.DrawText("N", cx, cy - radius * .73f, _paint);
        _paint.Color = MobileColor.Rgb(77, 201, 249);
        canvas.DrawCircle(cx, cy, radius * .12f, _paint);
        _paint.Color = MobileColor.White;
        _paint.TextSize = radius * .21f;
        canvas.DrawText(_x + " , " + _y, cx, cy + radius * .53f, _paint);
    }
}
