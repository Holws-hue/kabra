using System;
using System.Linq;
using System.Collections.Generic;
using Android.Views;
using Android.Widget;
using Android.Graphics;
using MobileColor = Android.Graphics.Color;
using MobileButton = Android.Widget.Button;
using MobileBitmapImage = Android.Graphics.Bitmap;
using Intersect.Client.General;
using Intersect.GameObjects;
using Intersect.Enums;

namespace Intersect.Client.Core;

/// <summary>
/// Android-native character, inventory, real server wallet, professions and
/// player/target HUD cosmetic shop. The EXE's gameplay protocols are reused;
/// the UI does not contain fake currency balances, levels or ownership.
/// </summary>
public static partial class AndroidBridge
{
    private static readonly List<(string Currency, TextView View)> KabraWalletReadouts = new();
    private static readonly List<(int Profession, TextView View)> KabraProfessionReadouts = new();
    private static global::Android.App.AlertDialog? _kabraCharacterDialog;
    private static global::Android.App.AlertDialog? _kabraInventoryDialog;
    private static volatile bool _kabraInventoryOpen;
    private static long _kabraInventoryNextRefresh;
    private static LinearLayout? _kabraInventoryContents;
    private static KabraItemNative[] _kabraInventoryRows = Array.Empty<KabraItemNative>();
    private static global::Android.App.AlertDialog? _kabraSkinsDialog;
    private static TextView? _kabraSkinTitle, _kabraSkinPrice, _kabraSkinWallet, _kabraSkinStatus;
    private static ImageView? _kabraSkinPreviewSelf, _kabraSkinPreviewTarget;
    private static MobileButton? _kabraSkinBuy, _kabraSkinEquip, _kabraSkinClear;
    private static bool _kabraSkinTheme;
    private static int _kabraSkinIndex;

    private readonly record struct KabraItemNative(int Slot, Guid Id, string Name, string Icon, int Quantity, bool Equipped);
    private readonly record struct KabraCharacterNative(
        string Name, string Class, string Face, int Level, int Attack,
        int Defense, int Speed, int Ability, int Resist, int Points,
        KabraItemNative[] Inventory, string[] Equipment);

    private static KabraCharacterNative? KabraCaptureCharacter()
    {
        var me = Globals.Me;
        if (me == null || me.IsDisposed) return null;
        var allItems = new List<KabraItemNative>();
        for (var i = 0; i < me.Inventory.Length; i++)
        {
            var inventoryItem = me.Inventory[i];
            if (inventoryItem == null || inventoryItem.ItemId == Guid.Empty ||
                inventoryItem.Quantity <= 0) continue;
            var desc = ItemBase.Get(inventoryItem.ItemId);
            allItems.Add(new KabraItemNative(i, inventoryItem.ItemId,
                desc?.Name ?? "Objeto desconocido", desc?.Icon ?? "",
                inventoryItem.Quantity, me.MyEquipment?.Contains(i) == true));
        }
        var equipment = new List<string>();
        if (me.MyEquipment != null)
            foreach (var slot in me.MyEquipment)
            {
                var found = allItems.FirstOrDefault(x => x.Slot == slot);
                if (!string.IsNullOrWhiteSpace(found.Name))
                    equipment.Add(found.Name);
            }
        return new KabraCharacterNative(
            me.Name ?? "", ClassBase.GetName(me.Class), me.Face ?? "",
            me.Level, me.Stat[(int)Stat.Attack], me.Stat[(int)Stat.Defense],
            me.Stat[(int)Stat.Speed], me.Stat[(int)Stat.AbilityPower],
            me.Stat[(int)Stat.MagicResist], me.StatPoints,
            allItems.ToArray(), equipment.ToArray());
    }

    internal static void KabraOpenNativeCharacter(string tab = "Ficha")
    {
        GameInputQueue.Enqueue(() =>
        {
            var snapshot = KabraCaptureCharacter();
            var activity = _nativeActivity;
            if (snapshot == null || activity == null) return;
            if (tab == "Profesiones") KabraRequestProfessions();
            activity.RunOnUiThread(() => KabraShowCharacterPage(activity, snapshot.Value, tab));
        });
    }

    internal static void KabraOpenNativeInventory()
    {
        GameInputQueue.Enqueue(() =>
        {
            var snapshot = KabraCaptureCharacter();
            var activity = _nativeActivity;
            if (snapshot == null || activity == null) return;
            KabraSkinRequestState();
            activity.RunOnUiThread(() => KabraShowInventoryPage(activity, snapshot.Value));
        });
    }

    private static LinearLayout KabraPanel(global::Microsoft.Xna.Framework.AndroidGameActivity activity)
    {
        var l = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        l.SetPadding(Dp(activity, 10), Dp(activity, 8), Dp(activity, 10), Dp(activity, 8));
        l.Background = NativeBackground(activity);
        return l;
    }

    private static TextView KabraText(global::Microsoft.Xna.Framework.AndroidGameActivity a,
        string content, int size = 12, bool heading = false)
    {
        return NativeText(a, content, size,
            heading ? MobileColor.Rgb(245, 213, 164) : MobileColor.Rgb(230, 221, 204),
            heading);
    }

    private static ImageView KabraImage(global::Microsoft.Xna.Framework.AndroidGameActivity a,
        string path)
    {
        var image = new ImageView(a);
        image.SetScaleType(ImageView.ScaleType.FitCenter);
        image.SetImageBitmap(MobileBitmap(path));
        return image;
    }

    private static ScrollView KabraScroll(global::Microsoft.Xna.Framework.AndroidGameActivity a,
        LinearLayout content, int heightDp)
    {
        var scroll = new ScrollView(a);
        scroll.FillViewport = true;
        scroll.AddView(content);
        scroll.LayoutParameters = new LinearLayout.LayoutParams(-1, Dp(a, heightDp));
        return scroll;
    }

    private static void KabraShowCharacterPage(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity,
        KabraCharacterNative character, string tab)
    {
        _kabraCharacterDialog?.Dismiss();
        KabraProfessionReadouts.Clear();
        var root = KabraPanel(activity);
        var title = KabraText(activity, character.Name + "  ·  NIVEL " +
            character.Level + "  ·  " + character.Class, 14, true);
        title.Gravity = GravityFlags.Center;
        root.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 32)));

        var tabs = new HorizontalScrollView(activity) { HorizontalScrollBarEnabled = false };
        var tabRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var section in new[] { "Ficha", "Equipo", "Profesiones", "Vestuario", "Diseños", "Bestiario" })
        {
            var button = NativeButton(activity, section, section == tab);
            button.TextSize = 10;
            button.Click += (_, _) =>
            {
                if (section is "Vestuario" or "Diseños")
                {
                    _kabraCharacterDialog?.Dismiss();
                    KabraOpenSkinShop(false);
                }
                else KabraOpenNativeCharacter(section);
            };
            tabRow.AddView(button, new LinearLayout.LayoutParams(Dp(activity,
                section == "Profesiones" ? 115 : 85), Dp(activity, 35)));
        }
        tabs.AddView(tabRow);
        root.AddView(tabs, new LinearLayout.LayoutParams(-1, Dp(activity, 37)));
        var body = KabraPanel(activity);

        if (tab == "Ficha")
        {
            var h = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            var image = KabraImage(activity, "faces/" + character.Face);
            h.AddView(image, new LinearLayout.LayoutParams(Dp(activity, 92), Dp(activity, 110)));
            var stats = new LinearLayout(activity) { Orientation = Orientation.Vertical };
            stats.AddView(KabraText(activity,
                $"ATAQUE {character.Attack}   DEFENSA {character.Defense}\n" +
                $"AGILIDAD {character.Speed}   MAGIA {character.Ability}\n" +
                $"RESISTENCIA {character.Resist}\n" +
                $"PUNTOS DISPONIBLES {character.Points}", 12));
            h.AddView(stats, new LinearLayout.LayoutParams(0, -2, 1f));
            body.AddView(h);
            body.AddView(KabraText(activity, "EQUIPO ACTUAL", 11, true));
            body.AddView(KabraText(activity,
                character.Equipment.Length > 0 ?
                    string.Join(" · ", character.Equipment.Take(8)) :
                    "Todavía no hay equipo colocado.", 11));
            var inspect = NativeButton(activity, "VER EQUIPO E INVENTARIO");
            inspect.Click += (_, _) => KabraOpenNativeCharacter("Equipo");
            body.AddView(inspect, new LinearLayout.LayoutParams(-1, Dp(activity, 34)));
        }
        else if (tab == "Equipo")
        {
            body.AddView(KabraText(activity, "EQUIPAMIENTO DEL PERSONAJE", 13, true));
            foreach (var text in character.Equipment.Take(25))
                body.AddView(KabraText(activity, "◆  " + text, 11));
            var inventory = NativeButton(activity, "ABRIR INVENTARIO TÁCTIL");
            inventory.Click += (_, _) =>
            {
                _kabraCharacterDialog?.Dismiss();
                KabraOpenNativeInventory();
            };
            body.AddView(inventory, new LinearLayout.LayoutParams(-1, Dp(activity, 38)));
        }
        else if (tab == "Profesiones")
        {
            body.AddView(KabraText(activity, "PROFESIONES  ·  HASTA NIVEL 50", 13, true));
            var names = new[] { "Pesca", "Minería", "Tala", "Agricultura", "Cocina" };
            var icons = new[] { "pesca", "mineria", "tala", "agricultura", "cocina" };
            for (var i = 0; i < 5; i++)
            {
                var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
                row.AddView(KabraImage(activity, "gui/kabra_prof_" + icons[i] + ".png"),
                    new LinearLayout.LayoutParams(Dp(activity, 34), Dp(activity, 34)));
                var value = KabraText(activity, names[i] + "   ·   esperando servidor", 11);
                value.Gravity = GravityFlags.CenterVertical;
                row.AddView(value, new LinearLayout.LayoutParams(0, Dp(activity, 35), 1f));
                KabraProfessionReadouts.Add((i, value));
                body.AddView(row);
            }
            var sync = NativeButton(activity, "SINCRONIZAR PROFESIONES");
            sync.Click += (_, _) => KabraRequestProfessions();
            body.AddView(sync, new LinearLayout.LayoutParams(-1, Dp(activity, 35)));
        }
        else if (tab == "Bestiario")
        {
            body.AddView(KabraText(activity, "BESTIARIO DE KABRA", 13, true));
            body.AddView(KabraText(activity,
                "El bestiario de Windows depende del módulo Kabra.Bestiary.Client. " +
                "Su registro completo de criaturas está pendiente de portar. " +
                "Podés abrir la ficha clásica del juego para consultar los apartados ya disponibles.", 11));
            var classic = NativeButton(activity, "ABRIR FICHA CLÁSICA");
            classic.Click += (_, _) =>
            {
                _kabraCharacterDialog?.Dismiss();
                GameInputQueue.Enqueue(() => Intersect.Client.Interface.Interface.GameUi?.
                    GameMenu?.ToggleCharacterWindow());
            };
            body.AddView(classic, new LinearLayout.LayoutParams(-1, Dp(activity, 36)));
        }

        var screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 900;
        root.AddView(KabraScroll(activity, body,
            Math.Clamp((int)(screenH / (activity.Resources?.DisplayMetrics?.Density ?? 1f))
                - 165, 175, 350)));
        var close = NativeButton(activity, "CERRAR");
        close.Click += (_, _) => _kabraCharacterDialog?.Dismiss();
        root.AddView(close, new LinearLayout.LayoutParams(-1, Dp(activity, 37)));
        _kabraCharacterDialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetView(root).Create();
        _kabraCharacterDialog.Show();
        _kabraCharacterDialog.Window?.SetLayout(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        KabraRefreshNativePages();
    }

    private static LinearLayout KabraBuildWalletLine(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, string source = "hud")
    {
        var line = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var item in new[] { ("Bronce", "bronce"), ("Plata", "plata"), ("Oro", "oro") })
        {
            var one = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            one.SetGravity(GravityFlags.CenterVertical);
            one.AddView(KabraImage(activity,
                    "gui/kabra_moneda_" + item.Item2 + "_24.png"),
                new LinearLayout.LayoutParams(Dp(activity, 20), Dp(activity, 20)));
            var value = KabraText(activity, item.Item1 + " —", 10, true);
            value.Tag = new Java.Lang.String(source);
            value.Gravity = GravityFlags.CenterVertical;
            one.AddView(value, new LinearLayout.LayoutParams(-2, Dp(activity, 24)));
            line.AddView(one, new LinearLayout.LayoutParams(0, Dp(activity, 24), 1f));
            KabraWalletReadouts.Add((item.Item1, value));
        }
        return line;
    }

    private static void KabraShowInventoryPage(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, KabraCharacterNative c)
    {
        _kabraInventoryDialog?.Dismiss();
        var root = KabraPanel(activity);
        var title = KabraText(activity, "INVENTARIO · " + c.Name, 14, true);
        title.Gravity = GravityFlags.Center;
        root.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 29)));
        root.AddView(KabraBuildWalletLine(activity, "inventory"),
            new LinearLayout.LayoutParams(-1, Dp(activity, 30)));

        _kabraInventoryContents = KabraPanel(activity);
        _kabraInventoryRows = Array.Empty<KabraItemNative>();
        KabraBindInventoryRows(activity, c.Inventory);

        var screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 900;
        root.AddView(KabraScroll(activity, _kabraInventoryContents,
            Math.Clamp((int)(screenH / (activity.Resources?.DisplayMetrics?.Density ?? 1f))
                - 168, 170, 352)));
        var controls = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var classic = NativeButton(activity, "INVENTARIO CLÁSICO");
        classic.Click += (_, _) =>
        {
            _kabraInventoryDialog?.Dismiss();
            GameInputQueue.Enqueue(() => Intersect.Client.Interface.Interface.GameUi?.
                GameMenu?.ToggleInventoryWindow());
        };
        var close = NativeButton(activity, "CERRAR");
        close.Click += (_, _) => _kabraInventoryDialog?.Dismiss();
        controls.AddView(classic, new LinearLayout.LayoutParams(0, Dp(activity, 38), 2f));
        controls.AddView(close, new LinearLayout.LayoutParams(0, Dp(activity, 38), 1f));
        root.AddView(controls);
        _kabraInventoryDialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetView(root).Create();
        _kabraInventoryDialog.DismissEvent += (_, _) =>
        {
            _kabraInventoryOpen = false;
            _kabraInventoryContents = null;
            _kabraInventoryRows = Array.Empty<KabraItemNative>();
            KabraWalletReadouts.RemoveAll(readout => readout.View.Tag?.ToString() == "inventory");
        };
        _kabraInventoryDialog.Show();
        _kabraInventoryOpen = true;
        _kabraInventoryDialog.Window?.SetLayout(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        KabraRefreshNativePages();
    }

    private static void KabraTickNativeInventory()
    {
        if (!_kabraInventoryOpen || Environment.TickCount64 < _kabraInventoryNextRefresh) return;
        _kabraInventoryNextRefresh = Environment.TickCount64 + 450;
        var activity = _nativeActivity;
        var snapshot = KabraCaptureCharacter();
        if (activity != null && snapshot != null)
            activity.RunOnUiThread(() =>
            {
                if (_kabraInventoryOpen && !_kabraInventoryRows.SequenceEqual(snapshot.Value.Inventory))
                    KabraBindInventoryRows(activity, snapshot.Value.Inventory);
            });
    }

    private static void KabraBindInventoryRows(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, KabraItemNative[] items)
    {
        var contents = _kabraInventoryContents;
        if (contents == null) return;
        _kabraInventoryRows = items;
        contents.RemoveAllViews();
        if (items.Length == 0)
            contents.AddView(KabraText(activity, "El inventario está vacío."));
        foreach (var item in items)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.AddView(KabraImage(activity, "items/" + item.Icon),
                new LinearLayout.LayoutParams(Dp(activity, 36), Dp(activity, 42)));
            var name = KabraText(activity, $"{item.Name}  ×{item.Quantity}" +
                (item.Equipped ? " · equipado" : ""), 12);
            name.Gravity = GravityFlags.CenterVertical;
            row.AddView(name, new LinearLayout.LayoutParams(0, Dp(activity, 44), 1f));
            var use = NativeButton(activity, item.Equipped ? "RETIRAR" : "USAR");
            use.Click += (_, _) => GameInputQueue.Enqueue(() =>
            {
                var me = Globals.Me;
                if (me == null || me.IsDisposed || Globals.ConnectionLost ||
                    item.Slot >= me.Inventory.Length ||
                    me.Inventory[item.Slot]?.ItemId != item.Id) return;
                me.TryUseItem(item.Slot);
            });
            row.AddView(use, new LinearLayout.LayoutParams(Dp(activity, 94), Dp(activity, 44)));
            contents.AddView(row);
        }
    }

    internal static void KabraOpenSkinShop(bool themes)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        KabraSkinRequestState();
        activity.RunOnUiThread(() => KabraShowSkinShopPage(activity, themes));
    }

    private static void KabraShowSkinShopPage(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, bool theme)
    {
        _kabraSkinsDialog?.Dismiss();
        _kabraSkinTheme = theme;
        var wallet = KabraGetWalletSnapshot();
        _kabraSkinIndex = theme ? Math.Max(0, wallet.EquippedTheme - 100) : wallet.EquippedPanel;
        var root = KabraPanel(activity);
        var title = KabraText(activity,
            "VESTUARIO · DISEÑOS DE FICHA Y OBJETIVO", 14, true);
        title.Gravity = GravityFlags.Center;
        root.AddView(title, new LinearLayout.LayoutParams(-1, Dp(activity, 28)));

        var tabs = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var panels = NativeButton(activity, "FICHA + TARGETBOX", !theme);
        var themes = NativeButton(activity, "TEMAS VISUALES", theme);
        panels.Click += (_, _) =>
        {
            _kabraSkinTheme = false;
            _kabraSkinIndex = 0;
            KabraPaintSkinShop();
        };
        themes.Click += (_, _) =>
        {
            _kabraSkinTheme = true;
            _kabraSkinIndex = 0;
            KabraPaintSkinShop();
        };
        tabs.AddView(panels, new LinearLayout.LayoutParams(0, Dp(activity, 34), 1f));
        tabs.AddView(themes, new LinearLayout.LayoutParams(0, Dp(activity, 34), 1f));
        root.AddView(tabs);
        _kabraSkinTitle = KabraText(activity, "", 12, true);
        _kabraSkinTitle.Gravity = GravityFlags.Center;
        root.AddView(_kabraSkinTitle, new LinearLayout.LayoutParams(-1, Dp(activity, 24)));
        var previews = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _kabraSkinPreviewSelf = new ImageView(activity);
        _kabraSkinPreviewTarget = new ImageView(activity);
        _kabraSkinPreviewSelf.SetScaleType(ImageView.ScaleType.FitCenter);
        _kabraSkinPreviewTarget.SetScaleType(ImageView.ScaleType.FitCenter);
        previews.AddView(_kabraSkinPreviewSelf,
            new LinearLayout.LayoutParams(0, Dp(activity, 91), 1f));
        previews.AddView(_kabraSkinPreviewTarget,
            new LinearLayout.LayoutParams(0, Dp(activity, 91), 1f));
        root.AddView(previews);
        var previewLabels = KabraText(activity,
            "VISTA PREVIA: MI PANEL                     TARGET / OBJETIVO", 9);
        previewLabels.Gravity = GravityFlags.Center;
        root.AddView(previewLabels, new LinearLayout.LayoutParams(-1, Dp(activity, 20)));
        var nav = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var prev = NativeButton(activity, "◀ ANTERIOR");
        var next = NativeButton(activity, "SIGUIENTE ▶");
        prev.Click += (_, _) =>
        {
            var catalog = _kabraSkinTheme ? KabraThemeCatalog : KabraPanelCatalog;
            _kabraSkinIndex = (_kabraSkinIndex + catalog.Length - 1) % catalog.Length;
            KabraPaintSkinShop();
        };
        next.Click += (_, _) =>
        {
            var catalog = _kabraSkinTheme ? KabraThemeCatalog : KabraPanelCatalog;
            _kabraSkinIndex = (_kabraSkinIndex + 1) % catalog.Length;
            KabraPaintSkinShop();
        };
        nav.AddView(prev, new LinearLayout.LayoutParams(0, Dp(activity, 37), 1f));
        nav.AddView(next, new LinearLayout.LayoutParams(0, Dp(activity, 37), 1f));
        root.AddView(nav);

        _kabraSkinPrice = KabraText(activity, "CONSULTANDO PRECIO...", 12, true);
        _kabraSkinWallet = KabraText(activity, "MONEDERO · esperando servidor", 10);
        _kabraSkinStatus = KabraText(activity, "Cargando diseños...", 10);
        root.AddView(_kabraSkinPrice, new LinearLayout.LayoutParams(-1, Dp(activity, 20)));
        root.AddView(_kabraSkinWallet, new LinearLayout.LayoutParams(-1, Dp(activity, 19)));
        root.AddView(_kabraSkinStatus, new LinearLayout.LayoutParams(-1, Dp(activity, 23)));

        var actions = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _kabraSkinBuy = NativeButton(activity, "COMPRAR", true);
        _kabraSkinEquip = NativeButton(activity, "EQUIPAR", true);
        _kabraSkinClear = NativeButton(activity, "ORIGINAL");
        _kabraSkinBuy.Click += (_, _) => KabraConfirmSkinPurchase(activity);
        _kabraSkinEquip.Click += (_, _) =>
        {
            var s = (_kabraSkinTheme ? KabraThemeCatalog : KabraPanelCatalog)[_kabraSkinIndex];
            KabraSkinRequest("equip", s.Id);
        };
        _kabraSkinClear.Click += (_, _) =>
            KabraSkinRequest(_kabraSkinTheme ? "clear-theme" : "clear",
                _kabraSkinTheme ? 100 : 0);
        actions.AddView(_kabraSkinBuy, new LinearLayout.LayoutParams(0, Dp(activity, 39), 1f));
        actions.AddView(_kabraSkinEquip, new LinearLayout.LayoutParams(0, Dp(activity, 39), 1f));
        actions.AddView(_kabraSkinClear, new LinearLayout.LayoutParams(0, Dp(activity, 39), 1f));
        root.AddView(actions);

        var refresh = NativeButton(activity, "ACTUALIZAR MONEDERO / ESTADOS");
        refresh.Click += (_, _) => KabraSkinRequestState();
        root.AddView(refresh, new LinearLayout.LayoutParams(-1, Dp(activity, 36)));
        var close = NativeButton(activity, "CERRAR VESTUARIO");
        close.Click += (_, _) => _kabraSkinsDialog?.Dismiss();
        root.AddView(close, new LinearLayout.LayoutParams(-1, Dp(activity, 34)));
        var scroll = new ScrollView(activity) { FillViewport = false };
        scroll.AddView(root);
        _kabraSkinsDialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetView(scroll).Create();
        _kabraSkinsDialog.Show();
        _kabraSkinsDialog.Window?.SetLayout(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        KabraPaintSkinShop();
    }

    private static void KabraConfirmSkinPurchase(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity)
    {
        var catalog = _kabraSkinTheme ? KabraThemeCatalog : KabraPanelCatalog;
        var skin = catalog[Math.Clamp(_kabraSkinIndex, 0, catalog.Length - 1)];
        var wallet = KabraGetWalletSnapshot();
        if (!wallet.Ready || wallet.Waiting || wallet.Locked ||
            wallet.Balance < skin.EquivalentPrice ||
            skin.Id is 0 or 100) return;
        new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Confirmar compra de diseño")
            .SetMessage($"{skin.Name}\nPrecio REAL: {skin.Amount:N0} {skin.Currency}\n" +
                "El servidor Kabra autoriza el cobro y confirma las monedas restantes. " +
                "No se efectuará un segundo cobro automático.")
            .SetPositiveButton("COMPRAR", (_, _) => KabraSkinRequest("buy", skin.Id))
            .SetNegativeButton("CANCELAR", (_, _) => { })
            .Show();
    }

    private static void KabraPaintSkinShop()
    {
        if (_kabraSkinsDialog?.IsShowing != true || _kabraSkinTitle == null) return;
        var catalog = _kabraSkinTheme ? KabraThemeCatalog : KabraPanelCatalog;
        var skin = catalog[Math.Clamp(_kabraSkinIndex, 0, catalog.Length - 1)];
        var wallet = KabraGetWalletSnapshot();
        bool owned = (_kabraSkinTheme ? wallet.OwnedThemes : wallet.OwnedPanels)
            .Contains(skin.Id);
        int equipped = _kabraSkinTheme ? wallet.EquippedTheme : wallet.EquippedPanel;
        _kabraSkinTitle.Text = $"{skin.Id}  ·  {skin.Name}   ({_kabraSkinIndex + 1}/{catalog.Length})";
        var key = _kabraSkinTheme
            ? "gui/kabra_skin51_theme_" + skin.Id : "gui/kabra_skin51_" + skin.Id;
        var old = "gui/kabra_skin50_" + skin.Id;
        var bmp1 = MobileBitmap(key + "_self.png") ?? MobileBitmap(old + "_self.png") ??
            MobileBitmap(key + "_thumb.png") ?? MobileBitmap(old + "_thumb.png");
        var bmp2 = MobileBitmap(key + "_target.png") ?? MobileBitmap(old + "_target.png") ??
            bmp1;
        _kabraSkinPreviewSelf?.SetImageBitmap(bmp1);
        _kabraSkinPreviewTarget?.SetImageBitmap(bmp2);
        if (_kabraSkinPrice != null)
            _kabraSkinPrice.Text = $"PRECIO: " +
                (skin.EquivalentPrice == 0 ? "GRATIS" :
                    $"{skin.Amount:N0} {skin.Currency}");
        if (_kabraSkinWallet != null)
            _kabraSkinWallet.Text = wallet.Ready ?
                $"BR {WalletAmount(wallet.Bronze)} · PL {WalletAmount(wallet.Silver)} · OR {WalletAmount(wallet.Gold)}" :
                "MONEDERO · esperando confirmación del servidor";
        if (_kabraSkinStatus != null)
            _kabraSkinStatus.Text = wallet.Ready
                ? (owned ? "Disponible" : "Sin comprar") +
                    (skin.Id == equipped ? " · Equipado" : "") + " · " + wallet.Status
                : wallet.Status;
        bool available = wallet.Ready && !wallet.Locked && !wallet.Waiting &&
            Globals.Me?.Level >= 10;
        if (_kabraSkinBuy != null)
            _kabraSkinBuy.Enabled = available && !owned &&
                skin.Id is not (0 or 100) && wallet.Balance >= skin.EquivalentPrice;
        if (_kabraSkinEquip != null)
            _kabraSkinEquip.Enabled = available && owned && skin.Id != equipped;
        if (_kabraSkinClear != null)
            _kabraSkinClear.Enabled = available && equipped != (_kabraSkinTheme ? 100 : 0);
    }

    private static string WalletAmount(long v) =>
        v >= 0 ? v.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-AR")) : "—";

    private static void KabraRefreshNativePages()
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            var wallet = KabraGetWalletSnapshot();
            var inInventory = KabraGetInventoryCoins();
            foreach (var (currency, view) in KabraWalletReadouts.ToArray())
            {
                if (view.Handle == IntPtr.Zero) continue;
                var amount = currency switch
                {
                    "Bronce" => wallet.Ready && wallet.Bronze >= 0 ? wallet.Bronze : inInventory.Bronze,
                    "Plata" => wallet.Ready && wallet.Silver >= 0 ? wallet.Silver : inInventory.Silver,
                    "Oro" => wallet.Ready && wallet.Gold >= 0 ? wallet.Gold : inInventory.Gold,
                    _ => -1
                };
                view.Text = currency + " " + WalletAmount(amount);
            }
            var professions = KabraGetProfessions();
            var names = new[] { "Pesca", "Minería", "Tala", "Agricultura", "Cocina" };
            foreach (var (profession, view) in KabraProfessionReadouts)
            {
                var value = professions[profession];
                var lvl = KabraProfessionLevel(value);
                if (value < 0)
                    view.Text = $"{names[profession]} · esperando datos del servidor";
                else
                {
                    var remaining = lvl >= 50 ? 0 :
                        50 * lvl * lvl - value;
                    view.Text = $"{names[profession]}  ·  Nivel {lvl}/50  ·  XP {value:N0}" +
                        (lvl < 50 ? $" · faltan {remaining:N0}" : " · MÁXIMO");
                }
            }
            KabraPaintSkinShop();
        });
    }

    private static void KabraCloseNativePages()
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            _kabraCharacterDialog?.Dismiss();
            _kabraInventoryDialog?.Dismiss();
            _kabraSkinsDialog?.Dismiss();
            _kabraFullMapDialog?.Dismiss();
            _journalDialog?.Dismiss();
            _marketDialog?.Dismiss();
            _housingDialog?.Dismiss();
        });
        KabraProfessionReadouts.Clear();
        KabraWalletReadouts.Clear();
        _kabraSkinTitle = null;
        _kabraSkinPrice = null;
        _kabraSkinWallet = null;
        _kabraSkinStatus = null;
        _kabraSkinPreviewSelf = null;
        _kabraSkinPreviewTarget = null;
        _kabraSkinBuy = null;
        _kabraSkinEquip = null;
        _kabraSkinClear = null;
    }
}

