using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Android.Views;
using Android.Widget;
using Android.Graphics;
using Android.Graphics.Drawables;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using MobileColor = Android.Graphics.Color;
using MobileButton = Android.Widget.Button;
using MobileCanvas = Android.Graphics.Canvas;
using MobilePaint = Android.Graphics.Paint;
using MobilePaintFlags = Android.Graphics.PaintFlags;
using MobileView = Android.Views.View;
using FilePath = System.IO.Path;

namespace Intersect.Client.Core;

/// <summary>
/// Android-only input layer. No simulated server stats or gameplay logic:
/// all hotbar actions and assignments call the existing Intersect player.
/// </summary>
public static partial class AndroidBridge
{
    private static readonly List<FrameLayout> MobileSlots = new();
    private static readonly List<ImageView> MobileSlotIcons = new();
    private static readonly List<TextView> MobileSlotNumbers = new();
    private static readonly Dictionary<string, Bitmap?> MobileBitmaps = new(StringComparer.OrdinalIgnoreCase);
    private static int _mobileSelectedSlot;
    private static int _mobileSwapSource = -1;
    private static long _mobileNextRefresh;
    private static bool _mobileHudVisible;
    private static MobileButton? _mobileUseButton;
    private static TextView? _mobileSelectionLabel;
    private static FrameLayout? _mobileQuickMenu;
    private static MobileJoystickView? _mobileJoystick;
    private static string[] _mobileSlotNames = Array.Empty<string>();

    private static FrameLayout CreateKabraTouchHud(AndroidGameActivity activity)
    {
        var root = new FrameLayout(activity)
        {
            Clickable = false,
            Focusable = false
        };
        var density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
        var widthPixels = activity.Resources?.DisplayMetrics?.WidthPixels ?? 1280;
        var heightPixels = activity.Resources?.DisplayMetrics?.HeightPixels ?? 720;
        var availableDp = Math.Max(widthPixels, heightPixels) / density;
        int D(int x) => Dp(activity, x);
        var bottomMargin = D(22);

        // Left: a real draggable analog stick that supports diagonal directions.
        var joystick = new MobileJoystickView(activity);
        _mobileJoystick = joystick;
        var joyParams = new FrameLayout.LayoutParams(D(122), D(122),
            GravityFlags.Left | GravityFlags.Bottom);
        joyParams.LeftMargin = D(9);
        joyParams.BottomMargin = bottomMargin;
        root.AddView(joystick, joyParams);

        // Right: combat and interaction buttons, kept clear of the central hotbar.
        var actions = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        actions.SetGravity(GravityFlags.Right);
        var first = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        first.AddView(MobileAction(activity, "ATACAR", () =>
            Intersect.Client.MonoGame.Input.AndroidTouchInput.TapVirtualKey(Keys.E), true),
            new LinearLayout.LayoutParams(D(78), D(43)));
        first.AddView(MobileAction(activity, "USAR", NativeUseSelectedSlot, true),
            new LinearLayout.LayoutParams(D(74), D(43)));
        actions.AddView(first);
        var second = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        second.AddView(MobileAction(activity, "TOMAR", () =>
            Intersect.Client.MonoGame.Input.AndroidTouchInput.TapVirtualKey(Keys.Space)),
            new LinearLayout.LayoutParams(D(78), D(39)));
        second.AddView(MobileAction(activity, "CHAT", NativeOpenChat),
            new LinearLayout.LayoutParams(D(74), D(39)));
        actions.AddView(second);
        var third = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        // Direct server-authorized sprint, not a simulated Windows J key.
        third.AddView(KabraRunButton(activity),
            new LinearLayout.LayoutParams(D(78), D(36)));
        third.AddView(MobileAction(activity, "ESTADO", () =>
        {
            var dialog = new global::Android.App.AlertDialog.Builder(activity);
            dialog.SetTitle("Estado del personaje");
            dialog.SetMessage(KabraStatusDescription());
            dialog.SetPositiveButton("CERRAR", (_, _) => {});
            dialog.Show();
        }),
            new LinearLayout.LayoutParams(D(74), D(36)));
        actions.AddView(third);
        var fourth = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        fourth.AddView(MobileAction(activity, "SALTAR", KabraRequestJump, true),
            new LinearLayout.LayoutParams(D(78), D(36)));
        fourth.AddView(MobileAction(activity, "MAPA (M)", KabraShowFullMap),
            new LinearLayout.LayoutParams(D(74), D(36)));
        actions.AddView(fourth);
        var rightParams = new FrameLayout.LayoutParams(D(154), D(154),
            GravityFlags.Right | GravityFlags.Bottom);
        rightParams.RightMargin = D(7);
        rightParams.BottomMargin = bottomMargin;
        root.AddView(actions, rightParams);

        // Center: ten actual Intersect slots. Tap to select; USAR activates;
        // long press a slot then touch another to send HotbarSwap to server.
        MobileSlots.Clear();
        MobileSlotIcons.Clear();
        MobileSlotNumbers.Clear();
        var centerWidth = Math.Max(220, Math.Min(390, (int)availableDp - 304));
        var hotbar = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        hotbar.SetGravity(GravityFlags.CenterHorizontal);
        _mobileSelectionLabel = NativeText(activity, "ACCESOS RÁPIDOS · TOCÁ PARA ELEGIR", 9,
            MobileColor.Rgb(228, 199, 156));
        _mobileSelectionLabel.Gravity = GravityFlags.Center;
        hotbar.AddView(_mobileSelectionLabel,
            new LinearLayout.LayoutParams(-1, D(17)));
        var scroll = new HorizontalScrollView(activity)
        {
            HorizontalScrollBarEnabled = false,
            FillViewport = false
        };
        var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        for (var i = 0; i < 10; i++)
        {
            var index = i;
            var tile = new FrameLayout(activity);
            tile.Background = MobileSlotBackground(activity, index == 0);
            tile.Clickable = true;
            tile.Focusable = true;
            var icon = new ImageView(activity);
            icon.SetScaleType(ImageView.ScaleType.FitCenter);
            var iconParams = new FrameLayout.LayoutParams(D(27), D(27), GravityFlags.Center);
            tile.AddView(icon, iconParams);
            var number = NativeText(activity, (i == 9 ? "0" : (i + 1).ToString()), 9,
                MobileColor.Rgb(246, 226, 190), true);
            number.Gravity = GravityFlags.Bottom | GravityFlags.Right;
            var numParams = new FrameLayout.LayoutParams(D(32), D(31), GravityFlags.Center);
            tile.AddView(number, numParams);
            tile.Click += (_, _) =>
            {
                if (_mobileSwapSource >= 0 && _mobileSwapSource != index)
                {
                    var from = _mobileSwapSource;
                    _mobileSwapSource = -1;
                    GameInputQueue.Enqueue(() =>
                    {
                        var me = Intersect.Client.General.Globals.Me;
                        if (me?.Hotbar == null || from < 0 ||
                            from >= me.Hotbar.Length || index >= me.Hotbar.Length) return;
                        me.HotbarSwap(from, index);
                    });
                    NativeSelectHotbar(index, activity, "Casilleros intercambiados");
                    return;
                }
                _mobileSwapSource = -1;
                NativeSelectHotbar(index, activity, null);
            };
            tile.LongClick += (_, e) =>
            {
                _mobileSwapSource = index;
                var name = index < _mobileSlotNames.Length ? _mobileSlotNames[index] : "";
                _mobileSelectionLabel!.Text = string.IsNullOrEmpty(name)
                    ? $"CASILLERO {index + 1}: tocá el destino para moverlo"
                    : $"{name} · tocá otro casillero para intercambiar";
                tile.PerformHapticFeedback(FeedbackConstants.LongPress);
                e.Handled = true;
            };
            row.AddView(tile, new LinearLayout.LayoutParams(D(36), D(36)));
            MobileSlots.Add(tile);
            MobileSlotIcons.Add(icon);
            MobileSlotNumbers.Add(number);
        }
        scroll.AddView(row);
        hotbar.AddView(scroll, new LinearLayout.LayoutParams(-1, D(38)));
        var hotbarParams = new FrameLayout.LayoutParams(D(centerWidth), D(58),
            GravityFlags.CenterHorizontal | GravityFlags.Bottom);
        hotbarParams.BottomMargin = D(23);
        root.AddView(hotbar, hotbarParams);

        // Foldable shortcuts; no fake button for economy/camping/survival systems
        // until their custom Windows code is present in the Android engine.
        var menus = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var toggle = MobileAction(activity, "☰ MENÚ", () =>
        {
            if (_mobileQuickMenu != null)
                _mobileQuickMenu.Visibility =
                    _mobileQuickMenu.Visibility == ViewStates.Visible
                        ? ViewStates.Gone : ViewStates.Visible;
        });
        menus.AddView(toggle, new LinearLayout.LayoutParams(D(110), D(37)));
        var menuAnchor = new FrameLayout.LayoutParams(D(112), D(37),
            GravityFlags.Top | GravityFlags.Right);
        menuAnchor.TopMargin = D(104);
        menuAnchor.RightMargin = D(164);
        root.AddView(menus, menuAnchor);
        _mobileQuickMenu = new FrameLayout(activity)
        {
            Visibility = ViewStates.Gone
        };
        _mobileQuickMenu.Background = NativeBackground(activity);
        var shortcuts = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var choices = new (string Label, Action Action)[]
        {
            ("INVENTARIO", KabraOpenNativeInventory),
            ("PERSONAJE", () => KabraOpenNativeCharacter("Ficha")),
            ("PROFESIONES", () => KabraOpenNativeCharacter("Profesiones")),
            ("VESTUARIO", () => KabraOpenSkinShop(false)),
            ("DISEÑOS HUD", () => KabraOpenSkinShop(false)),
            ("MAPA (M)", KabraShowFullMap),
            ("DIARIO", KabraOpenJournal),
            ("SUBASTAS", KabraOpenMarket),
            ("PARCELAS", KabraOpenHousing),
            ("HECHIZOS", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.GameMenu?.ToggleSpellsWindow())),
            ("MISIONES", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.GameMenu?.ToggleQuestsWindow())),
            ("AMIGOS", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.GameMenu?.ToggleFriendsWindow())),
            ("GRUPO", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.GameMenu?.TogglePartyWindow())),
            ("CLAN", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.GameMenu?.ToggleGuildWindow())),
            ("AJUSTES", () => GameInputQueue.Enqueue(() =>
                Intersect.Client.Interface.Interface.GameUi?.EscapeMenu?.OpenSettingsWindow()))
        };
        for (var i = 0; i < choices.Length; i += 2)
        {
            var pair = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            foreach (var (label, action) in choices.Skip(i).Take(2))
            {
                pair.AddView(MobileAction(activity, label, () =>
                {
                    action();
                    if (_mobileQuickMenu != null)
                        _mobileQuickMenu.Visibility = ViewStates.Gone;
                }), new LinearLayout.LayoutParams(D(107), D(36)));
            }
            shortcuts.AddView(pair);
        }
        var scrollMenu = new ScrollView(activity)
        {
            VerticalScrollBarEnabled = true,
            FillViewport = false
        };
        scrollMenu.AddView(shortcuts);
        _mobileQuickMenu.AddView(scrollMenu,
            new FrameLayout.LayoutParams(D(218), D(225)));
        var menuParams = new FrameLayout.LayoutParams(D(220), D(228),
            GravityFlags.Right | GravityFlags.Top);
        menuParams.RightMargin = D(164);
        menuParams.TopMargin = D(142);
        root.AddView(_mobileQuickMenu, menuParams);

        // Personalise both the native player HUD and genuine Gwen TargetBox.
        var brushes = MobileAction(activity, "🎨 DISEÑOS",
            () => KabraOpenSkinShop(false));
        var brushParams = new FrameLayout.LayoutParams(D(116), D(31),
            GravityFlags.Top | GravityFlags.CenterHorizontal);
        brushParams.TopMargin = D(74);
        root.AddView(brushes, brushParams);
        root.Clickable = false;
        InstallKabraNativeInfo(activity, root);
        _mobileHudVisible = true;
        Report("KABRA_ANDROID_V55_PLAYER_AND_STATUS_READY");
        return root;
    }

    private static GradientDrawable MobileSlotBackground(AndroidGameActivity activity, bool active)
    {
        var drawable = new GradientDrawable();
        drawable.SetColor(active
            ? MobileColor.Argb(244, 95, 43, 51)
            : MobileColor.Argb(220, 17, 23, 38));
        drawable.SetCornerRadius(Dp(activity, 8));
        drawable.SetStroke(Dp(activity, 2), active
            ? MobileColor.Rgb(242, 207, 126)
            : MobileColor.Argb(205, 175, 132, 81));
        return drawable;
    }

    private static MobileButton MobileAction(AndroidGameActivity activity,
        string caption, Action action, bool important = false)
    {
        var button = NativeButton(activity, caption, important);
        button.TextSize = caption.Length > 8 ? 10 : 12;
        button.Click += (_, _) =>
        {
            button.PerformHapticFeedback(FeedbackConstants.VirtualKey);
            action();
        };
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            if (e.Event.ActionMasked == MotionEventActions.Down)
                button.Animate()?.ScaleX(.93f)?.ScaleY(.93f)?.SetDuration(75)?.Start();
            else if (e.Event.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
                button.Animate()?.ScaleX(1f)?.ScaleY(1f)?.SetDuration(100)?.Start();
            e.Handled = false;
        };
        return button;
    }

    private static MobileButton MobileHoldKey(AndroidGameActivity activity, string text, Keys key)
    {
        var button = NativeButton(activity, text);
        button.TextSize = 11;
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            if (e.Event.ActionMasked == MotionEventActions.Down)
            {
                Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, true);
                button.Alpha = .7f;
            }
            else if (e.Event.ActionMasked is MotionEventActions.Up or MotionEventActions.Cancel)
            {
                Intersect.Client.MonoGame.Input.AndroidTouchInput.SetVirtualKey(key, false);
                button.Alpha = 1f;
            }
            e.Handled = true;
        };
        return button;
    }

    private static void NativeSelectHotbar(int index, AndroidGameActivity activity, string? message)
    {
        _mobileSelectedSlot = Math.Clamp(index, 0, Math.Max(0, MobileSlots.Count - 1));
        for (var i = 0; i < MobileSlots.Count; i++)
            MobileSlots[i].Background = MobileSlotBackground(activity, i == _mobileSelectedSlot);
        var display = _mobileSelectedSlot < _mobileSlotNames.Length
            ? _mobileSlotNames[_mobileSelectedSlot] : "";
        if (_mobileSelectionLabel != null)
            _mobileSelectionLabel.Text = message ??
                (string.IsNullOrWhiteSpace(display) ? $"CASILLERO {_mobileSelectedSlot + 1}"
                    : $"SELECCIONADO: {display}");
    }

    private static void NativeUseSelectedSlot()
    {
        var index = _mobileSelectedSlot;
        GameInputQueue.Enqueue(() =>
        {
            var slots = Intersect.Client.Interface.Interface.GameUi?.Hotbar?.Items;
            if (slots != null && index >= 0 && index < slots.Count)
                slots[index].Activate();
        });
    }

    private static void NativeOpenChat()
    {
        OpenNativeKeyboard("Chat de Kabra", "", false, 255, value =>
        {
            if (!string.IsNullOrWhiteSpace(value))
                Intersect.Client.Interface.Interface.GameUi?.SubmitAndroidChat(value);
        });
    }

    private readonly record struct MobileSlotSnapshot(string Name, string IconPath, string Count,
        bool Cooldown);

    // Must be called from the Intersect game thread.
    private static void RefreshKabraMobileHud()
    {
        if (!_mobileHudVisible) return;
        var current = Environment.TickCount64;
        if (current < _mobileNextRefresh) return;
        _mobileNextRefresh = current + 500;
        var me = Intersect.Client.General.Globals.Me;
        if (me?.Hotbar == null) return;
        var snapshots = new MobileSlotSnapshot[Math.Min(10, me.Hotbar.Length)];
        for (var i = 0; i < snapshots.Length; i++)
        {
            try
            {
                var slot = me.Hotbar[i];
                var item = Intersect.GameObjects.ItemBase.Get(slot.ItemOrSpellId);
                var spell = Intersect.GameObjects.SpellBase.Get(slot.ItemOrSpellId);
                var icon = item?.Icon ?? spell?.Icon ?? "";
                var path = item != null ? "items" : spell != null ? "spells" : "";
                string count = "";
                bool cooldown = false;
                if (item != null)
                {
                    var q = me.GetQuantityOfItemInInventory(item.Id);
                    count = q > 1 ? q.ToString() : "";
                }
                if (spell != null)
                    cooldown = me.GetSpellCooldown(spell.Id) >
                        Intersect.Utilities.Timing.Global.Milliseconds;
                snapshots[i] = new MobileSlotSnapshot(item?.Name ?? spell?.Name ?? "",
                    string.IsNullOrWhiteSpace(path) ? "" : path + "/" + icon, count, cooldown);
            }
            catch (Exception ex)
            {
                if (i == 0) Report("ANDROID_HOTBAR_SLOT_DATA: " + ex.GetType().Name);
            }
        }
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            var names = snapshots.Select(x => x.Name).ToArray();
            _mobileSlotNames = names;
            for (var i = 0; i < snapshots.Length && i < MobileSlotIcons.Count; i++)
            {
                var slot = snapshots[i];
                var icon = MobileSlotIcons[i];
                var candidate = slot.IconPath;
                var bmp = MobileBitmap(candidate);
                icon.SetImageBitmap(bmp);
                MobileSlotNumbers[i].Text = slot.Cooldown
                    ? "⏳" : !string.IsNullOrWhiteSpace(slot.Count)
                        ? slot.Count : (i == 9 ? "0" : (i + 1).ToString());
                icon.Alpha = slot.Cooldown ? .55f : 1f;
            }
        });
    }

    internal static Bitmap? MobileBitmap(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (MobileBitmaps.TryGetValue(path, out var cached)) return cached;
        try
        {
            var root = Environment.CurrentDirectory;
            var normalized = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? path : path + ".png";
            var absolute = FilePath.Combine(root, "resources",
                normalized.Replace('/', FilePath.DirectorySeparatorChar));
            var bitmap = File.Exists(absolute) ? BitmapFactory.DecodeFile(absolute) : null;
            if (MobileBitmaps.Count > 100)
            {
                foreach (var prev in MobileBitmaps.Values) prev?.Dispose();
                MobileBitmaps.Clear();
            }
            MobileBitmaps[path] = bitmap;
            return bitmap;
        }
        catch { MobileBitmaps[path] = null; return null; }
    }

    private static void StopKabraMobileHud()
    {
        _mobileHudVisible = false;
        KabraSetRunPressed(false);
        KabraCloseNativePages();
        StopKabraNativeInfo();
        _mobileJoystick?.ResetDirection();
        _mobileJoystick = null;
        _mobileQuickMenu = null;
        MobileSlots.Clear();
        MobileSlotIcons.Clear();
        MobileSlotNumbers.Clear();
        _mobileSlotNames = Array.Empty<string>();
        _mobileSwapSource = -1;
        _mobileNextRefresh = 0;
        foreach (var bitmap in MobileBitmaps.Values) bitmap?.Dispose();
        MobileBitmaps.Clear();
    }
}

/// <summary>Anti-deadzone, 8-direction joystick with visible moving thumb.</summary>
internal sealed class MobileJoystickView : MobileView
{
    private float _x;
    private float _y;
    private int _pointer = -1;
    private readonly MobilePaint _paint = new(MobilePaintFlags.AntiAlias);

    public MobileJoystickView(Android.Content.Context context) : base(context)
    {
        Clickable = true;
        Focusable = false;
    }

    protected override void OnDraw(MobileCanvas? canvas)
    {
        base.OnDraw(canvas);
        if (canvas == null) return;
        var cx = Width / 2f;
        var cy = Height / 2f;
        var radius = Math.Min(Width, Height) * .45f;
        _paint.SetStyle(Android.Graphics.Paint.Style.Fill);
        _paint.Color = MobileColor.Argb(105, 15, 25, 42);
        canvas.DrawCircle(cx, cy, radius, _paint);
        _paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
        _paint.StrokeWidth = radius * .06f;
        _paint.Color = MobileColor.Argb(225, 202, 157, 93);
        canvas.DrawCircle(cx, cy, radius * .86f, _paint);
        _paint.StrokeWidth = radius * .022f;
        _paint.Color = MobileColor.Argb(115, 203, 181, 148);
        canvas.DrawCircle(cx, cy, radius * .61f, _paint);
        _paint.SetStyle(Android.Graphics.Paint.Style.Fill);
        var thumbX = cx + _x * radius * .64f;
        var thumbY = cy + _y * radius * .64f;
        _paint.Color = MobileColor.Argb(245, 100, 35, 46);
        canvas.DrawCircle(thumbX, thumbY, radius * .34f, _paint);
        _paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
        _paint.StrokeWidth = radius * .035f;
        _paint.Color = MobileColor.Rgb(248, 210, 136);
        canvas.DrawCircle(thumbX, thumbY, radius * .34f, _paint);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
                if (_pointer != -1) break;
                _pointer = e.GetPointerId(e.ActionIndex);
                PerformHapticFeedback(FeedbackConstants.VirtualKey);
                goto case MotionEventActions.Move;
            case MotionEventActions.Move:
                var idx = e.FindPointerIndex(_pointer);
                if (idx < 0) break;
                var r = Math.Max(1f, Math.Min(Width, Height) * .37f);
                var dx = (e.GetX(idx) - Width / 2f) / r;
                var dy = (e.GetY(idx) - Height / 2f) / r;
                var mag = MathF.Sqrt(dx * dx + dy * dy);
                if (mag > 1f) { dx /= mag; dy /= mag; }
                _x = Math.Abs(dx) < .11f ? 0f : dx;
                _y = Math.Abs(dy) < .11f ? 0f : dy;
                Intersect.Client.MonoGame.Input.AndroidTouchInput.SetAnalogDirection(_x, _y);
                Invalidate();
                break;
            case MotionEventActions.PointerUp:
                if (e.GetPointerId(e.ActionIndex) == _pointer)
                    ResetDirection();
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                ResetDirection();
                break;
        }
        return true;
    }

    public void ResetDirection()
    {
        _pointer = -1;
        _x = 0;
        _y = 0;
        Intersect.Client.MonoGame.Input.AndroidTouchInput.SetAnalogDirection(0, 0);
        Invalidate();
    }
}

