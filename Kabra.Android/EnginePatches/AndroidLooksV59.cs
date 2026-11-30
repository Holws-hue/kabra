using System;
using System.Linq;
using Android.Views;
using Android.Widget;
using Android.Graphics.Drawables;
using Microsoft.Xna.Framework;
using MobileColor = Android.Graphics.Color;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private static global::Android.Content.ISharedPreferences? KabraMobilePreferences(AndroidGameActivity activity) =>
        activity.GetSharedPreferences("kabra_mobile", global::Android.Content.FileCreationMode.Private);

    private readonly record struct MobileLooks(int Player, int Target, int Theme);

    private static readonly (int Id, string Name)[] MobileLooksCatalog =
    {
        (0, "Clásico"),
        (1, "Rosa de Roi"),
        (2, "Lavanda de Medianoche"),
        (3, "Tierra del Herrero"),
        (4, "Agua del Muelle"),
        (5, "Pradera de Serica"),
        (6, "Torre de Marfil"),
        (7, "Caballo de Obsidiana"),
        (8, "Huella de Zorro"),
        (9, "Lobo de Escarcha"),
        (10, "Gata Lunar"),
        (11, "Sakura Ilustrada"),
        (12, "Cometa Celeste"),
        (13, "Forja Ardiente"),
        (14, "Abismo Violeta"),
        (15, "Marea Real"),
        (16, "Bosque Esmeralda"),
        (17, "Dragón Carmesí"),
        (18, "Corte de Ajedrez"),
        (19, "Cromado Arcano"),
        (20, "Oro Solar"),
        (21, "Eclipse de Kabra"),
        (22, "Corona Astral"),
        (23, "Fénix de Ceniza"),
        (24, "Ballena de Niebla"),
        (25, "Búho del Oráculo"),
        (26, "Guardián de Cobre"),
        (27, "Koi del Dragón"),
        (28, "Reloj del Vacío"),
        (100, "Clásico de Kabra"),
        (101, "Bosque encantado"),
        (102, "Salón de Ajedrez"),
        (103, "Acuario de Roi"),
        (104, "Taller Astral"),
        (105, "Corte Carmesí"),
        (106, "Palacio del Eclipse"),
    };

    private static global::Android.App.AlertDialog? _kabraLooksDialog;
    private static Guid _mobileLooksOwner;
    private static MobileLooks _currentMobileLooks;
    private static bool _mobileLooksApplied;

    private static MobileLooks ReadMobileLooks(AndroidGameActivity activity, Guid owner)
    {
        var prefs = KabraMobilePreferences(activity);
        string id = owner.ToString("N");
        return new(prefs?.GetInt(id + "_player", 0) ?? 0,
            prefs?.GetInt(id + "_target", 0) ?? 0,
            prefs?.GetInt(id + "_theme", 100) ?? 100);
    }

    private static void SaveMobileLook(AndroidGameActivity activity, Guid owner, string part, int value)
    {
        KabraMobilePreferences(activity)?.Edit()?.PutInt(owner.ToString("N") + "_" + part, value)?.Apply();
        _mobileLooksApplied = false;
        KabraApplyMobileLooks(activity, owner);
    }

    private static void KabraOpenMobileLooks()
    {
        GameInputQueue.Enqueue(() =>
        {
            var activity = _nativeActivity;
            var me = global::Intersect.Client.General.Globals.Me;
            if (activity == null || me == null || me.IsDisposed) return;
            var owner = me.Id;
            activity.RunOnUiThread(() => ShowMobileLooks(activity, owner));
        });
    }

    private static void ShowMobileLooks(AndroidGameActivity activity, Guid owner)
    {
        _kabraLooksDialog?.Dismiss();
        var panel = KabraPanel(activity);
        var tabs = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var gallery = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var status = KabraText(activity, "Elegí el diseño que querés usar en Android.", 12);
        var part = "player";
        foreach (var (key, label) in new[] { ("player", "Mi panel"), ("target", "Objetivo"), ("theme", "Colores") })
        {
            var tab = NativeButton(activity, label);
            tab.Click += (_, _) => { part = key; FillGallery(); };
            tabs.AddView(tab, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        }
        panel.AddView(tabs);
        panel.AddView(status, new LinearLayout.LayoutParams(-1, Dp(activity, 29)));
        var metrics = activity.Resources?.DisplayMetrics;
        var height = (int)((metrics?.HeightPixels ?? 900) / (metrics?.Density ?? 1f));
        panel.AddView(KabraScroll(activity, gallery, Math.Clamp(height - 151, 105, 310)));
        _kabraLooksDialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Vestuario de Android").SetView(panel)
            .SetNegativeButton("Cerrar", (_, _) => { }).Create();
        _kabraLooksDialog.Show();
        FillGallery();

        void FillGallery()
        {
            var appearance = ReadMobileLooks(activity, owner);
            var active = part == "player" ? appearance.Player : part == "target" ? appearance.Target : appearance.Theme;
            status.Text = "En uso: " + (MobileLooksCatalog.FirstOrDefault(x => x.Id == active).Name ?? "Original");
            gallery.RemoveAllViews();
            var options = MobileLooksCatalog.Where(x => part == "theme" ? x.Id >= 100 : x.Id < 100).ToArray();
            for (int index = 0; index < options.Length; index += 3)
            {
                var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                foreach (var (id, text) in options.Skip(index).Take(3))
                {
                    var card = new LinearLayout(activity) { Orientation = Orientation.Vertical, Clickable = true };
                    card.Background = NativeBackground(activity, id == active);
                    card.ContentDescription = id == active ? text + ", en uso" : "Usar " + text;
                    card.SetPadding(Dp(activity, 4), 0, Dp(activity, 4), 0);
                    var image = part == "theme" ? null : MobileHudArtwork(id, part == "target");
                    if (image != null)
                    {
                        var preview = new ImageView(activity);
                        preview.SetImageBitmap(image);
                        preview.SetScaleType(ImageView.ScaleType.FitCenter);
                        card.AddView(preview, new LinearLayout.LayoutParams(-1, Dp(activity, 41)));
                    }
                    else
                    {
                        var preview = new View(activity);
                        preview.Background = MobileHudSurface(activity, id >= 100 ? id : appearance.Theme, 0, false);
                        card.AddView(preview, new LinearLayout.LayoutParams(-1, Dp(activity, 41)));
                    }
                    var caption = KabraText(activity, id == active ? text + " · En uso" : text, 11);
                    caption.Gravity = GravityFlags.Center;
                    card.AddView(caption, new LinearLayout.LayoutParams(-1, Dp(activity, 31)));
                    card.Click += (_, _) =>
                    {
                        SaveMobileLook(activity, owner, part, id);
                        FillGallery();
                    };
                    row.AddView(card, new LinearLayout.LayoutParams(0, Dp(activity, 78), 1f)
                    { LeftMargin = Dp(activity, 3), RightMargin = Dp(activity, 3), BottomMargin = Dp(activity, 5) });
                }
                gallery.AddView(row);
            }
        }
    }

    private static global::Android.Graphics.Bitmap? MobileHudArtwork(int id, bool target)
    {
        if (id <= 0 || id >= 100) return null;
        var role = target ? "_target.png" : "_self.png";
        return MobileBitmap($"gui/kabra_skin51_{id}{role}") ??
            MobileBitmap($"gui/kabra_skin50_{id}{role}") ??
            MobileBitmap($"gui/kabra_skin51_{id}_thumb.png");
    }

    private static Drawable MobileHudSurface(AndroidGameActivity activity, int theme, int frame, bool target)
    {
        var (surface, border) = theme switch
        {
            101 => (MobileColor.Rgb(14, 34, 30), MobileColor.Rgb(106, 178, 132)),
            102 => (MobileColor.Rgb(32, 28, 39), MobileColor.Rgb(206, 192, 181)),
            103 => (MobileColor.Rgb(11, 31, 47), MobileColor.Rgb(85, 171, 212)),
            104 => (MobileColor.Rgb(34, 24, 52), MobileColor.Rgb(163, 144, 235)),
            105 => (MobileColor.Rgb(51, 20, 31), MobileColor.Rgb(213, 111, 122)),
            106 => (MobileColor.Rgb(42, 27, 18), MobileColor.Rgb(230, 179, 89)),
            _ => (MobileColor.Rgb(22, 26, 39), MobileColor.Rgb(178, 135, 89))
        };
        var background = new GradientDrawable();
        background.SetColor(MobileColor.Argb(238, surface.R, surface.G, surface.B));
        background.SetStroke(Dp(activity, 1), border);
        background.SetCornerRadius(Dp(activity, 10));
        var artwork = MobileHudArtwork(frame, target);
        if (artwork == null) return background;
        var tint = new BitmapDrawable(activity.Resources, artwork) { Alpha = 95 };
        return new LayerDrawable(new Drawable[] { background, tint });
    }

    private static void KabraApplyMobileLooks(AndroidGameActivity activity, Guid owner)
    {
        if (_mobileLooksApplied && _mobileLooksOwner == owner) return;
        _mobileLooksOwner = owner;
        _currentMobileLooks = ReadMobileLooks(activity, owner);
        _mobileLooksApplied = true;
        if (_kabraPlayerPanel != null)
            _kabraPlayerPanel.Background = MobileHudSurface(activity, _currentMobileLooks.Theme, _currentMobileLooks.Player, false);
        if (_kabraTargetPanel != null)
            _kabraTargetPanel.Background = MobileHudSurface(activity, _currentMobileLooks.Theme, _currentMobileLooks.Target, true);
    }
}
