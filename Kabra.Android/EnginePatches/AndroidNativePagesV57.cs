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
using Intersect.Client.Entities;
using Intersect.Client.MonoGame.Input;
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
    private sealed class InventoryPage(Player owner, global::Android.App.AlertDialog dialog, LinearLayout rows)
    {
        internal Player Owner { get; } = owner;
        internal global::Android.App.AlertDialog Dialog { get; } = dialog;
        internal LinearLayout Rows { get; } = rows;
        internal KabraItemNative[] Displayed { get; set; } = Array.Empty<KabraItemNative>();
        internal long LastAction { get; set; }
    }

    private static volatile InventoryPage? _kabraInventoryPage;
    private static long _kabraInventoryNextRefresh;
    private readonly record struct KabraItemNative(int Slot, Guid Id, string Name, string Icon, int Quantity, bool Equipped);
    private readonly record struct KabraCharacterNative(
        string Name, string Class, string Face, int Level, int Attack,
        int Defense, int Speed, int Ability, int Resist, int Points,
        KabraItemNative[] Inventory, string[] Equipment);

    private static KabraCharacterNative? KabraCaptureCharacter()
    {
        var me = Globals.Me;
        if (me == null || me.IsDisposed) return null;
        var allItems = KabraCaptureInventory(me);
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
            allItems, equipment.ToArray());
    }

    private static KabraItemNative[] KabraCaptureInventory(Player me)
    {
        var inventory = me.Inventory;
        if (inventory == null) return Array.Empty<KabraItemNative>();
        var allItems = new List<KabraItemNative>();
        for (var i = 0; i < inventory.Length; i++)
        {
            var inventoryItem = inventory[i];
            if (inventoryItem == null || inventoryItem.ItemId == Guid.Empty ||
                inventoryItem.Quantity <= 0) continue;
            var desc = ItemBase.Get(inventoryItem.ItemId);
            allItems.Add(new KabraItemNative(i, inventoryItem.ItemId,
                desc?.Name ?? "Objeto desconocido", desc?.Icon ?? "",
                inventoryItem.Quantity, me.MyEquipment?.Contains(i) == true));
        }
        return allItems.ToArray();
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
            var activity = _nativeActivity;
            if (activity == null || Globals.GameState != GameStates.InGame ||
                Globals.ConnectionLost || Globals.Me is not { IsDisposed: false } player) return;
            var items = KabraCaptureInventory(player);
            AndroidTouchInput.ReleaseAll();
            KabraSetRunPressed(false);
            activity.RunOnUiThread(() =>
            {
                if (_nativeActivity == activity && ReferenceEquals(Globals.Me, player) &&
                    !player.IsDisposed && Globals.GameState == GameStates.InGame && !Globals.ConnectionLost)
                    KabraShowInventoryPage(activity, player, items);
            });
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
        foreach (var section in new[] { "Ficha", "Equipo", "Profesiones", "Vestuario", "Bestiario" })
        {
            var button = NativeButton(activity, section, section == tab);
            button.TextSize = 10;
            button.Click += (_, _) =>
            {
                if (section == "Vestuario")
                {
                    _kabraCharacterDialog?.Dismiss();
                    KabraOpenMobileLooks();
                }
                else if (section == "Bestiario")
                {
                    _kabraCharacterDialog?.Dismiss();
                    KabraOpenBestiary();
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
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, Player owner, KabraItemNative[] items)
    {
        if (_kabraInventoryPage is { } existing)
        {
            if (ReferenceEquals(existing.Owner, owner) && existing.Dialog.IsShowing) return;
            KabraDismissInventory(existing);
        }
        var root = KabraPanel(activity);
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        var title = KabraText(activity, "Inventario · " + owner.Name, 14, true);
        header.AddView(title, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        var close = NativeButton(activity, "Cerrar");
        header.AddView(close, new LinearLayout.LayoutParams(Dp(activity, 94), Dp(activity, 42)));
        root.AddView(header);
        root.AddView(KabraBuildWalletLine(activity, "inventory"), new LinearLayout.LayoutParams(-1, Dp(activity, 30)));

        var contents = KabraPanel(activity);
        var screen = activity.Resources?.DisplayMetrics;
        int height = (int)((screen?.HeightPixels ?? 900) / (screen?.Density ?? 1f));
        root.AddView(KabraScroll(activity, contents, Math.Clamp(height - 153, 95, 330)));
        var classic = NativeButton(activity, "Inventario clásico");
        root.AddView(classic, new LinearLayout.LayoutParams(-1, Dp(activity, 38)));

        var dialog = new global::Android.App.AlertDialog.Builder(activity).SetView(root).Create();
        var page = new InventoryPage(owner, dialog, contents);
        _kabraInventoryPage = page;
        close.Click += (_, _) => KabraDismissInventory(page);
        classic.Click += (_, _) =>
        {
            if (!ReferenceEquals(_kabraInventoryPage, page)) return;
            KabraDismissInventory(page);
            GameInputQueue.Enqueue(() =>
            {
                if (KabraInventoryOwnerActive(owner))
                    Intersect.Client.Interface.Interface.GameUi?.GameMenu?.ToggleInventoryWindow();
            });
        };
        dialog.DismissEvent += (_, _) => KabraReleaseInventory(page);
        dialog.SetCanceledOnTouchOutside(false);
        KabraBindInventoryRows(activity, page, items);
        dialog.Show();
        dialog.Window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        KabraRefreshNativePages();
    }

    private static void KabraDismissInventory(InventoryPage page)
    {
        KabraReleaseInventory(page);
        page.Dialog.Dismiss();
    }

    private static void KabraReleaseInventory(InventoryPage page)
    {
        if (!ReferenceEquals(_kabraInventoryPage, page)) return;
        _kabraInventoryPage = null;
        KabraWalletReadouts.RemoveAll(readout => readout.View.Tag?.ToString() == "inventory");
    }

    private static bool KabraInventoryOwnerActive(Player owner) =>
        ReferenceEquals(Globals.Me, owner) && !owner.IsDisposed &&
        Globals.GameState == GameStates.InGame && !Globals.ConnectionLost;

    private static void KabraTickNativeInventory()
    {
        var page = _kabraInventoryPage;
        var now = Environment.TickCount64;
        if (page == null || now < _kabraInventoryNextRefresh) return;
        _kabraInventoryNextRefresh = now + 450;
        var activity = _nativeActivity;
        if (activity == null) return;
        if (!KabraInventoryOwnerActive(page.Owner))
        {
            activity.RunOnUiThread(() =>
            {
                if (ReferenceEquals(_kabraInventoryPage, page)) KabraDismissInventory(page);
            });
            return;
        }
        var snapshot = KabraCaptureInventory(page.Owner);
        activity.RunOnUiThread(() =>
        {
            if (ReferenceEquals(_kabraInventoryPage, page) && !page.Displayed.SequenceEqual(snapshot))
                KabraBindInventoryRows(activity, page, snapshot);
        });
    }

    private static void KabraBindInventoryRows(
        global::Microsoft.Xna.Framework.AndroidGameActivity activity, InventoryPage page, KabraItemNative[] items)
    {
        var contents = page.Rows;
        page.Displayed = items;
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
            var use = NativeButton(activity, item.Equipped ? "Retirar" : "Usar");
            use.Click += (_, _) => GameInputQueue.Enqueue(() =>
            {
                if (!ReferenceEquals(_kabraInventoryPage, page) || !KabraInventoryOwnerActive(page.Owner)) return;
                var slots = page.Owner.Inventory;
                var now = Environment.TickCount64;
                if (now - page.LastAction < 250 || slots == null ||
                    (uint)item.Slot >= slots.Length || slots[item.Slot] is not { Quantity: > 0 } current ||
                    current.ItemId != item.Id || (page.Owner.MyEquipment?.Contains(item.Slot) == true) != item.Equipped)
                    return;
                page.LastAction = now;
                page.Owner.TryUseItem(item.Slot);
            });
            row.AddView(use, new LinearLayout.LayoutParams(Dp(activity, 94), Dp(activity, 44)));
            contents.AddView(row);
        }
    }

    private static string WalletAmount(long v) =>
        v >= 0 ? v.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("es-AR")) : "—";

    private static void KabraRefreshNativePages()
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            var inInventory = KabraGetInventoryCoins();
            foreach (var (currency, view) in KabraWalletReadouts.ToArray())
            {
                if (view.Handle == IntPtr.Zero) continue;
                var amount = currency switch
                {
                    "Bronce" => inInventory.Bronze,
                    "Plata" => inInventory.Silver,
                    "Oro" => inInventory.Gold,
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
        });
    }

    private static void KabraCloseNativePages()
    {
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            _kabraCharacterDialog?.Dismiss();
            if (_kabraInventoryPage is { } inventory) KabraDismissInventory(inventory);
            _kabraLooksDialog?.Dismiss();
            _bestiaryDialog?.Dismiss();
            _kabraFullMapDialog?.Dismiss();
            _journalDialog?.Dismiss();
            _marketDialog?.Dismiss();
            _housingDialog?.Dismiss();
            KabraProfessionReadouts.Clear();
            KabraWalletReadouts.Clear();
        });
    }
}

