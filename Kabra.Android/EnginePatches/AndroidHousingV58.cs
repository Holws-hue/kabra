using System;
using System.Linq;
using System.Text.Json;
using Android.Text;
using Android.Widget;
using Microsoft.Xna.Framework;
using Intersect.Client.General;
using Intersect.Client.Networking;
using Intersect.Enums;
using Intersect.Network.Packets.Server;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private const string HousingPrefix = "@kh35:";
    private static readonly Guid HousingMap = new("35b93de1-070e-5a9d-b87c-a35b00000035");
    private static readonly JsonSerializerOptions HousingJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        MaxDepth = 8
    };

    private sealed record HousingItem(int Sku, string Name, int W, int H, int Price, string Currency);
    private sealed record HousingStock(int Sku, int Qty);
    private sealed record HousingFixture(Guid Id, int Sku, int X, int Y, int R);
    private sealed record HousingSeed(int Sku, string Name, int Cost, int Qty);
    private sealed record HousingCrop(Guid Id, int Sku, int X, int Y, long ReadyAt);
    private sealed record HousingPerson(Guid Id, string Name);
    private sealed record HousingSnapshot(Guid Owner, Guid Nonce, string Msg, bool Estate,
        bool Unlocked, bool Inside, bool Editable, string Privacy, int Rev, int Bronze, int Silver,
        string PlotName, HousingItem[]? Catalog, HousingStock[]? Unplaced, HousingFixture[]? Fixtures,
        HousingPerson[]? Invites, HousingPerson[]? Visitors, HousingPerson[]? Friends,
        HousingSeed[]? Seeds, HousingCrop[]? Crops, long ServerNow, bool StarterAvailable);
    private sealed record HousingCommand(string Op, Guid Nonce, Guid Request, int Rev, int Sku,
        Guid Id, int X, int Y, int R, string? Privacy, string? Name);

    private static Guid _housingOwner, _housingNonce;
    private static long _housingDeadline;
    private static HousingSnapshot? _housingCurrent;
    private static global::Android.App.AlertDialog? _housingDialog;
    private static LinearLayout? _housingContent;
    private static string _housingTab = "Refugio";

    private static void KabraOpenHousing()
    {
        var activity = _nativeActivity;
        if (activity == null || _housingDialog?.IsShowing == true) return;
        var root = KabraPanel(activity);
        var tabs = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _housingTab = "Refugio";
        foreach (var title in new[] { "Refugio", "Visitas", "Construir", "Huerta" })
        {
            var tab = NativeButton(activity, title);
            tab.Click += (_, _) =>
            {
                _housingTab = title;
                GameInputQueue.Enqueue(() => HousingPaint(_housingCurrent));
            };
            tabs.AddView(tab, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        }
        root.AddView(tabs);
        _housingContent = KabraPanel(activity);
        var metrics = activity.Resources?.DisplayMetrics;
        var height = (int)((metrics?.HeightPixels ?? 900) / (metrics?.Density ?? 1f));
        root.AddView(KabraScroll(activity, _housingContent, Math.Clamp(height - 145, 110, 310)));
        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Mi parcela").SetView(root)
            .SetNegativeButton("Cerrar", (_, _) => { }).Create();
        _housingDialog = dialog;
        dialog.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(dialog, _housingDialog)) return;
            _housingDialog = null;
            _housingContent = null;
        };
        dialog.Show();
        HousingPaint(null, "Cargando parcela…");
        GameInputQueue.Enqueue(() =>
        {
            if (Globals.Me is not { IsDisposed: false } player || Globals.ConnectionLost)
            { HousingPaint(null, "Conexión no disponible."); return; }
            if (player.Level < 20)
            { HousingPaint(null, "Las parcelas se desbloquean en el nivel 20."); return; }
            if (player.Id != _housingOwner)
            {
                _housingOwner = player.Id;
                _housingNonce = Guid.NewGuid();
                _housingCurrent = null;
                _housingDeadline = 0;
            }
            HousingSend("list");
        });
    }

    private static void HousingSend(string operation, HousingSnapshot? expected = null,
        int sku = 0, Guid id = default, int x = 0, int y = 0, int rotation = 0,
        string? privacy = null, string? name = null)
    {
        if (Globals.Me is not { IsDisposed: false } player || player.Id != _housingOwner
            || Globals.ConnectionLost || player.Level < 20 || _housingNonce == Guid.Empty
            || Environment.TickCount64 < _housingDeadline
            || expected != null && !ReferenceEquals(_housingCurrent, expected)) return;
        try
        {
            var payload = new HousingCommand(operation, _housingNonce, Guid.NewGuid(),
                _housingCurrent?.Rev ?? 0, sku, id, x, y, rotation, privacy, name);
            PacketSender.SendChatMsg(HousingPrefix + JsonSerializer.Serialize(payload, HousingJson), byte.MaxValue);
            _housingDeadline = Environment.TickCount64 + 7000;
            HousingPaint(null, "Esperando respuesta de la parcela…");
        }
        catch (Exception ex)
        {
            Report("KABRA_V58_HOUSING_SEND_FAILED: " + ex.GetType().Name);
            HousingPaint(_housingCurrent, "No se pudo enviar la solicitud.");
        }
    }

    internal static bool KabraReceiveHousingPacket(ChatMsgPacket packet)
    {
        if (packet.Type != ChatMessageType.Notice || packet.Target != "KABRA_HOUSING_V35" ||
            packet.Message?.StartsWith(HousingPrefix, StringComparison.Ordinal) != true) return false;
        if (packet.Message.Length <= 26000)
            GameInputQueue.Enqueue(() => HousingApply(packet.Message));
        return true;
    }

    private static void HousingApply(string packet)
    {
        try
        {
            var state = JsonSerializer.Deserialize<HousingSnapshot>(packet.AsSpan(HousingPrefix.Length), HousingJson);
            if (state == null || state.Owner != Globals.Me?.Id || state.Owner != _housingOwner ||
                state.Nonce != _housingNonce || state.Rev < 0 || state.Catalog is not { Length: <= 49 }) return;

            _housingCurrent = state;
            _housingDeadline = 0;
            HousingPaint(state);
        }
        catch (JsonException)
        {
            Report("KABRA_V58_HOUSING_REPLY_INVALID");
        }
    }

    private static void KabraTickHousing()
    {
        if (_housingOwner != Guid.Empty && (Globals.ConnectionLost || Globals.Me?.Id != _housingOwner))
        {
            _housingOwner = _housingNonce = Guid.Empty;
            _housingCurrent = null;
            _housingDeadline = 0;
        }
        if (_housingDeadline > 0 && Environment.TickCount64 >= _housingDeadline)
        {
            _housingDeadline = 0;
            HousingPaint(_housingCurrent, "La parcela no respondió. Actualizá antes de repetir la operación.");
        }
    }

    private static void HousingPaint(HousingSnapshot? state, string? status = null)
    {
        var activity = _nativeActivity;
        if (activity == null) return;
        activity.RunOnUiThread(() =>
        {
            var panel = _housingContent;
            if (panel == null) return;
            panel.RemoveAllViews();
            var title = string.IsNullOrWhiteSpace(state?.PlotName) ? "Refugio de Pueblo Roi" : state.PlotName;
            panel.AddView(KabraText(activity, title, 14, true));
            var message = status ?? state?.Msg;
            if (!string.IsNullOrWhiteSpace(message)) panel.AddView(KabraText(activity, message));
            if (state != null)
            {
                panel.AddView(KabraText(activity, $"{state.Bronze:N0} Bronce   ·   {state.Silver:N0} Plata"));
                switch (_housingTab)
                {
                    case "Visitas": HousingVisits(activity, panel, state); break;
                    case "Construir": HousingBuild(activity, panel, state); break;
                    case "Huerta": HousingGarden(activity, panel, state); break;
                    default:
                        if (!state.Estate && state.Unlocked) Add("Reclamar terreno", "claim");
                        if (state.Estate && !state.Inside) Add("Entrar al refugio", "enter");
                        if (state.Inside) Add("Salir del refugio", "exit");
                        break;
                }
            }
            if (state != null || status != "Esperando respuesta de la parcela…")
                Add("Actualizar parcela", "list");

            void Add(string label, string operation) =>
                HousingButton(activity, panel, label, () => GameInputQueue.Enqueue(() =>
                    HousingSend(operation, operation == "list" ? null : state)));
        });
    }

    private static void HousingButton(AndroidGameActivity activity, LinearLayout panel,
        string label, Action action)
    {
        var button = NativeButton(activity, label);
        button.Click += (_, _) => action();
        panel.AddView(button, new LinearLayout.LayoutParams(-1, Dp(activity, 42)));
    }

    private static void HousingVisits(AndroidGameActivity activity, LinearLayout panel, HousingSnapshot s)
    {
        if (s.Estate)
        {
            var guest = NativeField(activity, "Nombre del jugador");
            panel.AddView(guest);
            HousingButton(activity, panel, "Invitar", () =>
            {
                var name = guest.Text?.Trim();
                if (name is { Length: >= 1 and <= 40 })
                    GameInputQueue.Enqueue(() => HousingSend("invite", s, name: name));
            });
            var isPublic = s.Privacy == "friends";
            HousingButton(activity, panel, isPublic ? "Hacer privada" : "Abrir a amigos",
                () => GameInputQueue.Enqueue(() => HousingSend("privacy", s, privacy: isPublic ? "private" : "friends")));
        }
        foreach (var person in (s.Invites ?? []).Concat(s.Friends ?? []).Where(person => person != null).DistinctBy(person => person.Id))
            HousingButton(activity, panel, "Visitar a " + person.Name,
                () => GameInputQueue.Enqueue(() => HousingSend("visit", s, id: person.Id)));
        foreach (var person in (s.Visitors ?? []).Where(person => person != null))
            HousingButton(activity, panel, "Retirar visita de " + person.Name,
                () => GameInputQueue.Enqueue(() => HousingSend("kick", s, id: person.Id)));
    }

    private static void HousingBuild(AndroidGameActivity activity, LinearLayout panel, HousingSnapshot s)
    {
        var catalog = (s.Catalog ?? []).Where(item => item != null).ToArray();
        if (s.Inside && s.Editable)
        {
            foreach (var stock in (s.Unplaced ?? []).Where(stock => stock != null && stock.Qty > 0))
            {
                var name = catalog.FirstOrDefault(item => item.Sku == stock.Sku)?.Name ?? "Pieza";
                HousingButton(activity, panel, $"Colocar {name} ×{stock.Qty}",
                    () => HousingPosition(activity, s, "place", stock.Sku));
            }
            foreach (var fixture in (s.Fixtures ?? []).Where(item => item != null))
            {
                var name = catalog.FirstOrDefault(item => item.Sku == fixture.Sku)?.Name ?? "Pieza";
                HousingButton(activity, panel, $"Mover {name} ({fixture.X + 1}, {fixture.Y + 1})",
                    () => HousingPosition(activity, s, "move", fixture.Sku, fixture.Id, fixture.X, fixture.Y));
                HousingButton(activity, panel, $"Guardar {name} ({fixture.X + 1}, {fixture.Y + 1})",
                    () => GameInputQueue.Enqueue(() => HousingSend("store", s, id: fixture.Id)));
            }
        }
        if (!s.Estate) return;
        foreach (var item in catalog.Where(item => item.Currency is "bronze" or "silver"))
        {
            var denomination = item.Currency == "silver" ? "Plata" : "Bronce";
            HousingButton(activity, panel, $"Comprar {item.Name} · {item.Price:N0} {denomination}",
                () => HousingConfirm(activity, $"Comprar {item.Name} por {item.Price:N0} {denomination}",
                    () => HousingSend("buy", s, item.Sku)));
        }
    }

    private static void HousingGarden(AndroidGameActivity activity, LinearLayout panel, HousingSnapshot s)
    {
        if (!s.Estate) return;
        if (s.StarterAvailable)
            HousingButton(activity, panel, "Reclamar paquete inicial",
                () => GameInputQueue.Enqueue(() => HousingSend("starter", s)));

        var seeds = (s.Seeds ?? []).Where(seed => seed != null).ToArray();
        foreach (var seed in seeds)
        {
            HousingButton(activity, panel, $"Comprar {seed.Name} · {seed.Cost:N0} Plata",
                () => HousingConfirm(activity, $"Comprar {seed.Name} por {seed.Cost:N0} Plata",
                    () => HousingSend("seed", s, seed.Sku)));
            if (s.Inside && s.Editable && seed.Qty > 0)
                HousingButton(activity, panel, $"Sembrar {seed.Name} ×{seed.Qty}",
                    () => HousingPosition(activity, s, "plant", seed.Sku));
        }
        if (!s.Inside || !s.Editable) return;
        foreach (var crop in (s.Crops ?? []).Where(crop => crop != null))
        {
            var name = seeds.FirstOrDefault(seed => seed.Sku == crop.Sku)?.Name ?? "Cultivo";
            if (crop.ReadyAt <= s.ServerNow)
                HousingButton(activity, panel, $"Cosechar {name} ({crop.X + 1}, {crop.Y + 1})",
                    () => GameInputQueue.Enqueue(() => HousingSend("harvest", s, crop.Sku, crop.Id)));
            else panel.AddView(KabraText(activity, $"{name} ({crop.X + 1}, {crop.Y + 1}) · creciendo"));
        }
    }

    private static void HousingConfirm(AndroidGameActivity activity, string title, Action action) =>
        new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle(title)
            .SetPositiveButton("CONFIRMAR", (_, _) => GameInputQueue.Enqueue(action))
            .SetNegativeButton("VOLVER", (_, _) => { }).Show();

    private static void HousingPosition(AndroidGameActivity activity, HousingSnapshot s,
        string operation, int sku, Guid id = default, int x = 0, int y = 0)
    {
        var root = KabraPanel(activity);
        var left = NativeField(activity, "Columna de 1 a 14");
        var top = NativeField(activity, "Fila de 1 a 12");
        var rotation = new Spinner(activity);
        left.InputType = top.InputType = InputTypes.ClassNumber;
        left.Text = (x + 1).ToString();
        top.Text = (y + 1).ToString();
        rotation.Adapter = new ArrayAdapter<string>(activity,
            global::Android.Resource.Layout.SimpleSpinnerDropDownItem, new[] { "0°", "90°", "180°", "270°" });
        root.AddView(left);
        root.AddView(top);
        if (operation != "plant") root.AddView(rotation);
        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle(operation == "plant" ? "Sembrar en la parcela" : "Ubicar pieza")
            .SetView(root)
            .SetPositiveButton("GUARDAR", (_, _) => { })
            .SetNegativeButton("VOLVER", (_, _) => { }).Create();
        dialog.Show();
        dialog.GetButton(-1)!.Click += (_, _) =>
        {
            if (!int.TryParse(left.Text, out var column) || column is < 1 or > 14)
            { left.Error = "Ingresá una columna de 1 a 14."; return; }
            if (!int.TryParse(top.Text, out var row) || row is < 1 or > 12)
            { top.Error = "Ingresá una fila de 1 a 12."; return; }
            var angle = operation == "plant" ? 0 : Math.Clamp(rotation.SelectedItemPosition, 0, 3);
            dialog.Dismiss();
            GameInputQueue.Enqueue(() =>
            {
                if (Globals.Me?.MapId == HousingMap && s.Inside && s.Editable)
                    HousingSend(operation, s, sku, id, column - 1, row - 1, angle);
            });
        };
    }
}
