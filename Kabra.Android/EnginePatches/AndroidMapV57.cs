using System;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Intersect.Client.General;
using Intersect.Configuration;
using MobileColor = Android.Graphics.Color;
using MobileCanvas = Android.Graphics.Canvas;
using MobilePaint = Android.Graphics.Paint;
using MobilePaintFlags = Android.Graphics.PaintFlags;

namespace Intersect.Client.Core;

/// <summary>
/// Native Android rendering of the ORIGINAL Kabra top-down map PNGs,
/// named resources/gui/kradar_{MapId:D}.png. Not placeholder terrain.
/// M or a press on the radar opens the same map enlarged.
/// </summary>
public static partial class AndroidBridge
{
    private static long _kabraLastMapKey;
    private static AlertDialog? _kabraFullMapDialog;
    private static KabraMobileMapSurface? _kabraFullMapSurface;

    public static void KabraShowFullMap()
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        GameInputQueue.Enqueue(() =>
        {
            var me = Globals.Me;
            if (me == null || me.IsDisposed) return;
            var id = me.MapId;
            var x = me.X;
            var y = me.Y;
            var name = Intersect.Client.Maps.MapInstance.Get(id)?.Name ?? "Mapa";
            var mw = Math.Max(1, Options.Instance.Map.MapWidth);
            var mh = Math.Max(1, Options.Instance.Map.MapHeight);
            activity.RunOnUiThread(() =>
            {
                _kabraFullMapDialog?.Dismiss();
                var root = new LinearLayout(activity)
                {
                    Orientation = Orientation.Vertical
                };
                root.SetPadding(Dp(activity, 10), Dp(activity, 6),
                    Dp(activity, 10), Dp(activity, 6));
                root.Background = NativeBackground(activity);
                var title = NativeText(activity,
                    $"MAPA · {name}    ({x}, {y})", 14,
                    MobileColor.Rgb(251, 218, 168), true);
                title.Gravity = GravityFlags.Center;
                root.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 33)));

                var map = new KabraMobileMapSurface(activity, fullSize: true);
                _kabraFullMapSurface = map;
                map.SetMap(id, x, y, mw, mh);
                var screenHeight = activity.Resources?.DisplayMetrics?.HeightPixels ?? 780;
                var preferredHeight = Math.Max(Dp(activity, 130),
                    Math.Min(Dp(activity, 352), screenHeight - Dp(activity, 155)));
                root.AddView(map, new LinearLayout.LayoutParams(-1, preferredHeight));

                var buttons = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                var minus = NativeButton(activity, "ALEJAR −");
                var plus = NativeButton(activity, "ACERCAR +");
                var close = NativeButton(activity, "CERRAR");
                minus.Click += (_, _) => map.ChangeZoom(.80f);
                plus.Click += (_, _) => map.ChangeZoom(1.25f);
                close.Click += (_, _) => _kabraFullMapDialog?.Dismiss();
                buttons.AddView(minus, new LinearLayout.LayoutParams(0, Dp(activity, 38), 1f));
                buttons.AddView(plus, new LinearLayout.LayoutParams(0, Dp(activity, 38), 1f));
                buttons.AddView(close, new LinearLayout.LayoutParams(0, Dp(activity, 38), 1f));
                root.AddView(buttons);
                var help = NativeText(activity,
                    "Mapa original de KABRA · tocá y arrastrá para explorar", 10,
                    MobileColor.Rgb(201, 196, 176));
                help.Gravity = GravityFlags.Center;
                root.AddView(help, new LinearLayout.LayoutParams(-1, Dp(activity, 22)));

                _kabraFullMapDialog = new AlertDialog.Builder(activity)
                    .SetView(root).Create();
                _kabraFullMapDialog.DismissEvent += (_, _) =>
                {
                    _kabraFullMapSurface = null;
                    _kabraFullMapDialog = null;
                };
                _kabraFullMapDialog.Show();
                _kabraFullMapDialog.Window?.SetLayout(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.WrapContent);
                Report("KABRA_V57_REAL_MAP_OPENED: " + id.ToString("D"));
            });
        });
    }

    internal static void KabraMapKeyPressed()
    {
        if (Environment.TickCount64 < _kabraLastMapKey) return;
        _kabraLastMapKey = Environment.TickCount64 + 400;
        KabraShowFullMap();
    }

    private static void KabraCloseFullMap()
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() => _kabraFullMapDialog?.Dismiss());
    }
}

/// <summary>
/// Native bitmap view: correct MapId-based original Kabra image, normalised
/// player marker and optional pan/zoom. Missing atlas never invents map terrain.
/// </summary>
internal class KabraMobileMapSurface : Android.Views.View
{
    private readonly bool _fullSize;
    private readonly MobilePaint _paint = new(MobilePaintFlags.AntiAlias | MobilePaintFlags.FilterBitmap);
    private Bitmap? _map;
    private Guid _mapId;
    private int _tileX, _tileY, _mapWidth = 32, _mapHeight = 26;
    private float _zoom = 1f, _dragX, _dragY, _lastX, _lastY;
    private bool _dragging;

    public KabraMobileMapSurface(Context context, bool fullSize) : base(context)
    {
        _fullSize = fullSize;
        Clickable = true;
    }

    public void SetMap(Guid mapId, int x, int y, int mapWidth, int mapHeight)
    {
        if (_mapId != mapId)
        {
            _mapId = mapId;
            // Each "kradar_GUID.png" is shipped with user's actual V2 Windows
            // client and staged unchanged in the signed Android APK.
            _map = AndroidBridge.MobileBitmap("gui/kradar_" + mapId.ToString("D") + ".png");
            _dragX = _dragY = 0f;
            _zoom = 1f;
        }
        if (_tileX == x && _tileY == y && _mapWidth == mapWidth &&
            _mapHeight == mapHeight) return;
        _tileX = x;
        _tileY = y;
        _mapWidth = Math.Max(1, mapWidth);
        _mapHeight = Math.Max(1, mapHeight);
        Invalidate();
    }

    public void ChangeZoom(float factor)
    {
        _zoom = Math.Clamp(_zoom * factor, 1f, 5f);
        Invalidate();
    }

    public bool HasOriginalMap => _map != null;

    protected override void OnDraw(MobileCanvas? canvas)
    {
        base.OnDraw(canvas);
        if (canvas == null) return;
        var w = Width;
        var h = Height;
        if (w <= 0 || h <= 0) return;
        var cx = w * .5f;
        var cy = h * .5f;
        float rad = Math.Min(w, h) * .47f;
        _paint.SetStyle(MobilePaint.Style.Fill);
        _paint.Color = MobileColor.Rgb(15, 28, 38);
        canvas.DrawColor(MobileColor.Argb(238, 16, 28, 39));

        var save = canvas.Save();
        if (!_fullSize)
        {
            var circle = new Android.Graphics.Path();
            circle.AddCircle(cx, cy, rad, Android.Graphics.Path.Direction.Cw);
            canvas.ClipPath(circle);
        }
        if (_map != null)
        {
            // The original atlas is scaled to the server's real map dimensions.
            // Player location is in those same map-tile coordinates.
            var fit = Math.Min(w / (float)_map.Width, h / (float)_map.Height);
            var scale = fit * (_fullSize ? _zoom : 2.9f);
            var dw = _map.Width * scale;
            var dh = _map.Height * scale;
            var px = Math.Clamp((_tileX + .5f) / _mapWidth, 0, 1);
            var py = Math.Clamp((_tileY + .5f) / _mapHeight, 0, 1);
            var left = _fullSize ? (w - dw) / 2 + _dragX : cx - dw * px;
            var top = _fullSize ? (h - dh) / 2 + _dragY : cy - dh * py;
            _paint.Color = MobileColor.White;
            canvas.DrawBitmap(_map, null, new RectF(left, top, left + dw, top + dh), _paint);
            if (_fullSize)
            {
                var markerX = left + px * dw;
                var markerY = top + py * dh;
                _paint.Color = MobileColor.Argb(210, 10, 35, 55);
                canvas.DrawCircle(markerX, markerY, 14f, _paint);
                _paint.Color = MobileColor.Rgb(247, 222, 137);
                canvas.DrawCircle(markerX, markerY, 8f, _paint);
                _paint.SetStyle(MobilePaint.Style.Stroke);
                _paint.StrokeWidth = 2f;
                canvas.DrawCircle(markerX, markerY, 13f, _paint);
                _paint.SetStyle(MobilePaint.Style.Fill);
            }
        }
        else
        {
            _paint.Color = MobileColor.Rgb(233, 201, 164);
            _paint.TextAlign = Paint.Align.Center;
            _paint.TextSize = Math.Min(17f, h / 10f);
            canvas.DrawText("Sin imagen de este mapa", cx, cy, _paint);
            canvas.DrawText(_mapId.ToString("D")[..8], cx, cy + 25f, _paint);
        }
        canvas.RestoreToCount(save);

        if (!_fullSize)
        {
            _paint.SetStyle(MobilePaint.Style.Stroke);
            _paint.StrokeWidth = 3f;
            _paint.Color = MobileColor.Rgb(223, 172, 104);
            canvas.DrawCircle(cx, cy, rad, _paint);
            _paint.SetStyle(MobilePaint.Style.Fill);
            _paint.Color = MobileColor.Rgb(245, 219, 140);
            canvas.DrawCircle(cx, cy, rad * .105f, _paint);
            _paint.Color = MobileColor.Rgb(255, 238, 209);
            _paint.TextAlign = Paint.Align.Center;
            _paint.TextSize = rad * .25f;
            canvas.DrawText("N", cx, cy - rad * .70f, _paint);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (!_fullSize || e == null) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _lastX = e.GetX();
                _lastY = e.GetY();
                _dragging = true;
                break;
            case MotionEventActions.Move:
                if (_dragging)
                {
                    _dragX += e.GetX() - _lastX;
                    _dragY += e.GetY() - _lastY;
                    _lastX = e.GetX();
                    _lastY = e.GetY();
                    Invalidate();
                }
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                _dragging = false;
                break;
        }
        return true;
    }
}
