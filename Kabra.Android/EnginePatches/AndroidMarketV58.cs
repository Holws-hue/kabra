using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Android.Text;
using Android.Widget;
using Microsoft.Xna.Framework;
using Intersect.Client.General;
using Intersect.GameObjects;
using Intersect.Network.Packets.Client;
using Intersect.Network.Packets.Server;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private static readonly Guid MarketWireId = new("71bb0e50-8aa9-40cf-9c95-6f9ca7c15390");

    private static readonly (string Name, Guid Id)[] MarketTender =
    {
        ("Bronce", new("172d7b09-396b-4e7f-af50-28d6f006000a")),
        ("Plata", new("78f3aef5-2b13-4b1e-b5a1-e7d55e23b7f4")),
        ("Oro", new("0beb643b-08aa-4377-a440-f8b3a6faae57")),
        ("PvP", new("cddaf249-f613-45b3-967f-865acf64f210")),
        ("Boss", new("88730bb2-08a2-43dd-a525-ce7b04c8b525")),
        ("Infernal", new("98bfbd40-dc06-4b1b-a1da-b7bc10c51610"))
    };
    private static string MarketTenderName(int index) => MarketTender[index].Name;

    private sealed record MarketBankIntent(string Operation, string View, int Page,
        MarketRow Item, int Currency, long Amount);

    private sealed record MarketRow(Guid Item, Guid Listing, int Count, long Price, int Currency,
        bool Own, int Slot, string Fingerprint, bool Eligible);

    private sealed class MobileMarketSession
    {
        public readonly Guid Owner;
        public readonly Guid Map;
        public Guid Scope;
        public Guid Request;
        public long PendingUntil;
        public long Expires;
        public string Operation = "";
        public string View = "market";
        public int Number;
        public int Currency;
        public int BankSlots;
        public long Proceeds;
        public MarketBankIntent? BankIntent;
        public bool More;
        public MarketRow[] Rows = Array.Empty<MarketRow>();

        public MobileMarketSession(Guid owner, Guid map)
        {
            Owner = owner;
            Map = map;
        }
    }

    private static MobileMarketSession? _marketSession;
    private static global::Android.App.AlertDialog? _marketDialog;
    private static LinearLayout? _marketRows;
    private static TextView? _marketStatus;

    private static void KabraOpenMarket()
    {
        var activity = _nativeActivity;
        if (activity == null || _marketDialog?.IsShowing == true) return;
        var root = KabraPanel(activity);
        _marketStatus = KabraText(activity, "Conectando con Subastas…", 12, true);
        root.AddView(_marketStatus);

        var tabs = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        foreach (var (label, view) in new[]
        {
            ("Comprar", "market"), ("Publicar", "personal"), ("Mis ventas", "mine"), ("Retirar", "pending")
        })
        {
            var button = NativeButton(activity, label);
            button.Click += (_, _) => GameInputQueue.Enqueue(() =>
            {
                if (_marketSession is { Request: var request } session && request == Guid.Empty)
                {
                    session.BankIntent = null;
                    MarketRequestPage(session, view, 0);
                }
            });
            tabs.AddView(button, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        }
        root.AddView(tabs);
        var tenders = new Spinner(activity);
        tenders.Adapter = new ArrayAdapter<string>(activity,
            global::Android.Resource.Layout.SimpleSpinnerDropDownItem, MarketTender.Select(t => t.Name).ToArray());
        tenders.ItemSelected += (_, args) =>
        {
            var position = args.Position;
            GameInputQueue.Enqueue(() =>
            {
                if (_marketSession is not { } session || session.Request != Guid.Empty ||
                    session.BankIntent != null || session.Currency == position ||
                    position < 0 || position >= MarketTender.Length) return;
                session.Currency = position;
                MarketRequestPage(session, session.View, 0);
            });
        };
        root.AddView(tenders, new LinearLayout.LayoutParams(-1, Dp(activity, 36)));
        _marketRows = KabraPanel(activity);
        var screen = activity.Resources?.DisplayMetrics;
        var heightDp = (int)((screen?.HeightPixels ?? 900) / (screen?.Density ?? 1f));
        root.AddView(KabraScroll(activity, _marketRows, Math.Clamp(heightDp - 150, 120, 325)));

        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Subastas")
            .SetView(root)
            .SetNegativeButton("Cerrar", (_, _) => { })
            .Create();
        dialog.DismissEvent += (_, _) =>
        {
            if (!ReferenceEquals(_marketDialog, dialog)) return;
            _marketDialog = null;
            _marketRows = null;
            _marketStatus = null;
            GameInputQueue.Enqueue(MarketEndSession);
        };
        _marketDialog = dialog;
        dialog.Show();
        GameInputQueue.Enqueue(() =>
        {
            MarketEndSession();
            var player = Globals.Me;
            if (player == null || Globals.ConnectionLost) { MarketPaint("Conexión no disponible."); return; }
            if (player.Level < 10) { MarketPaint("Subastas se desbloquea en el nivel 10."); return; }
            var session = new MobileMarketSession(player.Id, player.MapId);
            _marketSession = session;
            session.Request = Guid.NewGuid();
            session.Operation = "open";
            session.PendingUntil = Environment.TickCount64 + 9500;
            if (!MarketSend(new { op = "open-hud", attempt = session.Request.ToString("N") }))
                MarketFailSession("El servidor no recibió la solicitud.");
        });
    }

    private static bool MarketSend<T>(T message)
    {
        try
        {
            Intersect.Client.Networking.Network.SendPacket(
                new EventInputVariablePacket(MarketWireId, false, 1, JsonSerializer.Serialize(message)));
            return true;
        }
        catch (Exception ex)
        {
            Report("KABRA_V58_MARKET_SEND_FAILED: " + ex.GetType().Name);
            return false;
        }
    }

    private static bool MarketStillCurrent(MobileMarketSession session) =>
        ReferenceEquals(_marketSession, session) && !Globals.ConnectionLost &&
        Globals.Me is { IsDisposed: false } player && player.Id == session.Owner && player.MapId == session.Map;

    private static void MarketEndSession()
    {
        if (_marketSession is { } session && session.Scope != Guid.Empty && MarketStillCurrent(session))
            MarketSend(new { op = "close", scope = session.Scope.ToString("N"), request = Guid.NewGuid().ToString("N") });
        _marketSession = null;
    }

    private static void MarketFailSession(string status)
    {
        MarketEndSession();
        MarketPaint(status);
    }

    private static void KabraTickMarket()
    {
        if (_marketSession is not { } session) return;
        var now = Environment.TickCount64;
        if (!MarketStillCurrent(session) || session.Expires > 0 && now >= session.Expires)
            MarketFailSession("La sesión terminó. Volvé a abrir Subastas.");
        else if (session.Request != Guid.Empty && now >= session.PendingUntil)
            MarketFailSession("Sin respuesta. Si confirmaste una operación, revisá el banco y tus publicaciones.");
    }

    private static void MarketRequestPage(MobileMarketSession session, string view, int page)
    {
        if (!MarketStillCurrent(session) || session.Scope == Guid.Empty ||
            session.Request != Guid.Empty || page is < 0 or > 10000) return;
        session.View = view;
        session.Number = page;
        session.Rows = Array.Empty<MarketRow>();
        session.More = false;
        MarketRequest(session, "page", new Dictionary<string, object> { ["view"] = view, ["page"] = page,
            ["currency"] = session.BankIntent?.Currency ?? session.Currency });
    }

    private static void MarketRequest(MobileMarketSession session, string operation, Dictionary<string, object> fields)
    {
        if (!MarketStillCurrent(session) || session.Scope == Guid.Empty || session.Request != Guid.Empty) return;
        session.Request = Guid.NewGuid();
        session.Operation = operation;
        session.PendingUntil = Environment.TickCount64 + 9500;
        fields["op"] = operation;
        fields["scope"] = session.Scope.ToString("N");
        fields["request"] = session.Request.ToString("N");
        fields.TryAdd("currency", session.Currency);
        fields["query"] = "";
        fields["kind"] = "";
        if (MarketSend(fields)) MarketPaint("Esperando confirmación del servidor…");
        else MarketFailSession("No se pudo enviar la operación.");
    }

    internal static bool KabraReceiveMarketPacket(EventDialogPacket packet)
    {
        if (packet.EventId != MarketWireId) return false;
        if (packet.Type == 0 && packet.Responses is { Length: 0 } &&
            packet.Prompt is { Length: >= 2 and <= 12000 })
            GameInputQueue.Enqueue(() => MarketApplyPacket(packet));
        return true;
    }

    private static Guid MarketGuid(JsonElement body, string name) =>
        Guid.ParseExact(body.GetProperty(name).GetString() ?? "", "N");

    private static void MarketApplyPacket(EventDialogPacket packet)
    {
        if (_marketSession is not { } session || session.Request == Guid.Empty ||
            !MarketStillCurrent(session) || packet.Face != "KABRA_MARKET_V1:" + session.Owner.ToString("N")) return;
        try
        {
            using var data = JsonDocument.Parse(packet.Prompt, new JsonDocumentOptions { MaxDepth = 5 });
            var body = data.RootElement;
            if (body.GetProperty("op").GetString() != session.Operation) return;
            var ok = body.GetProperty("ok").GetBoolean();
            var status = body.TryGetProperty("status", out var reply) ? reply.GetString() : null;
            if (session.Operation == "open")
            {
                if (MarketGuid(body, "attempt") != session.Request) return;
                if (!ok) { MarketFailSession(MarketStatus(status, false)); return; }
                var scope = MarketGuid(body, "scope");
                if (MarketGuid(body, "request") != Guid.Empty || scope == Guid.Empty ||
                    body.GetProperty("rows").GetArrayLength() != 0 ||
                    body.GetProperty("view").GetString() != "market" || body.GetProperty("page").GetInt32() != 0)
                    return;
                session.Scope = scope;
                session.Request = Guid.Empty;
                session.Expires = Environment.TickCount64 + 300000;
                MarketRequestPage(session, "market", 0);
                return;
            }
            if (MarketGuid(body, "scope") != session.Scope || MarketGuid(body, "request") != session.Request) return;

            if (ok && session.Operation == "page")
            {
                if (body.GetProperty("view").GetString() != session.View ||
                    body.GetProperty("page").GetInt32() != session.Number) return;
                var rows = body.GetProperty("rows");
                if (rows.GetArrayLength() > 32) return;
                var personalSlots = body.GetProperty("personalSlots").GetInt32();
                if (personalSlots is < 1 or > 1024) return;
                var currencyIndex = body.GetProperty("currency").GetInt32();
                if (currencyIndex is < 0 or > 5) return;
                var marketRows = new List<MarketRow>();
                var seenSlots = new HashSet<int>();
                var seenListings = new HashSet<Guid>();
                foreach (var item in rows.EnumerateArray())
                {
                    var id = MarketGuid(item, "itemId");
                    var count = item.GetProperty("count").GetInt32();
                    if (count <= 0 || id == Guid.Empty) return;
                    if (session.View == "personal")
                    {
                        var slot = item.GetProperty("slot").GetInt32();
                        var fingerprint = item.GetProperty("fingerprint").GetString() ?? "";
                        if (slot < 0 || slot >= personalSlots || slot / 32 != session.Number ||
                            !seenSlots.Add(slot) || fingerprint.Length != 64 || !fingerprint.All(Uri.IsHexDigit)) return;
                        marketRows.Add(new(id, Guid.Empty, count, 0, 0, false, slot, fingerprint,
                            item.GetProperty("eligible").GetBoolean() &&
                                !MarketTender.Any(currency => currency.Id == id)));
                    }
                    else
                    {
                        var listing = MarketGuid(item, "listing");
                        var price = item.GetProperty("price").GetInt64();
                        var currency = item.GetProperty("currency").GetInt32();
                        if (listing == Guid.Empty || !seenListings.Add(listing) || price is < 1 or > 10000000 || currency is < 0 or > 5) return;
                        marketRows.Add(new(id, listing, count, price, currency,
                            item.GetProperty("own").GetBoolean(), -1, "", true));
                    }
                }
                session.More = session.View == "personal" ? (session.Number + 1) * 32 < personalSlots :
                    body.GetProperty("more").GetBoolean();
                session.Rows = marketRows.ToArray();
                session.BankSlots = personalSlots;
                session.Currency = currencyIndex;
                session.Proceeds = body.TryGetProperty("balance", out var proceeds) &&
                    proceeds.TryGetInt64(out var amount) && amount > 0 ? amount : 0;
            }

            var operation = session.Operation;
            session.Request = Guid.Empty;
            session.Expires = Environment.TickCount64 + 300000;
            if (operation != "page" && ok)
            {
                var intent = session.BankIntent;
                session.BankIntent = null;
                MarketRequestPage(session, intent?.View ?? session.View, intent?.Page ?? session.Number);
            }
            else
                MarketPaint(MarketStatus(status, ok), session);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or
            KeyNotFoundException or FormatException or OverflowException)
        {
            Report("KABRA_V58_MARKET_REPLY_INVALID: " + ex.GetType().Name);
        }
    }

    private static string MarketStatus(string? status, bool ok) => status switch
    {
        "disable" => "Subastas está desactivada en el servidor.",
        "map-disabled" or "map-config" => "Subastas no está disponible en este mapa.",
        "level-10" => "Subastas se desbloquea en el nivel 10.",
        "local" => "Subastas está habilitada solo para la prueba local del servidor.",
        _ => ok ? "Subastas" : "El servidor rechazó la operación."
    };

    private static void MarketPaint(string status, MobileMarketSession? session = null)
    {
        var activity = _nativeActivity;
        var rows = session?.Rows ?? Array.Empty<MarketRow>();
        var view = session?.View;
        var page = session?.Number ?? 0;
        var more = session?.More == true;
        var intent = session?.BankIntent;
        var capacity = session?.BankSlots ?? 0;
        var proceeds = session?.Proceeds ?? 0;
        var tender = session?.Currency ?? 0;
        var names = rows.Select(row => row.Item).Distinct()
            .ToDictionary(id => id, id => ItemBase.Get(id)?.Name ?? "Objeto");
        activity?.RunOnUiThread(() =>
        {
            var body = _marketRows;
            if (_marketStatus == null || body == null) return;
            _marketStatus.Text = status;
            body.RemoveAllViews();
            if (session == null) return;

            if (intent != null)
            {
                body.AddView(KabraText(activity!, intent.Operation == "buy"
                    ? "Elegí una pila de " + MarketTenderName(intent.Currency) + " en el banco personal."
                    : "Elegí una casilla libre del banco personal."));
                var occupied = rows.ToDictionary(item => item.Slot);
                for (var slot = page * 32; slot < Math.Min(capacity, (page + 1) * 32); slot++)
                {
                    var index = slot;
                    var hasItem = occupied.TryGetValue(index, out var bankItem);
                    if (intent.Operation == "buy")
                    {
                        if (!hasItem || bankItem!.Item != MarketTender[intent.Currency].Id ||
                            bankItem.Count < intent.Item.Price) continue;
                    }
                    else if (hasItem) continue;
                    var slotButton = NativeButton(activity!, "Casilla " + (index + 1) +
                        (hasItem ? " · ×" + bankItem!.Count : " · libre"));
                    slotButton.Click += (_, _) => MarketConfirmBank(activity!, session, intent, index, bankItem);
                    body.AddView(slotButton);
                }
            }
            else foreach (var item in rows)
            {
                var row = new LinearLayout(activity!) { Orientation = Orientation.Horizontal };
                var name = names[item.Item];
                row.AddView(KabraText(activity!, name + " ×" + item.Count +
                    (item.Price == 0 ? "" : " · " + item.Price.ToString("N0") + " " + MarketTenderName(item.Currency))),
                    new LinearLayout.LayoutParams(0, Dp(activity!, 44), 1f));
                var label = view switch
                {
                    "personal" when item.Eligible => "PUBLICAR",
                    "mine" => "CANCELAR",
                    "pending" => "RETIRAR",
                    "market" when !item.Own => "COMPRAR",
                    _ => ""
                };
                if (label.Length > 0)
                {
                    var button = NativeButton(activity!, label);
                    button.Click += (_, _) => MarketConfirm(activity!, session, item, view!, name);
                    row.AddView(button, new LinearLayout.LayoutParams(Dp(activity!, 112), Dp(activity!, 44)));
                }
                body.AddView(row);
            }
            if (intent == null && view == "mine" && proceeds > 0)
            {
                var withdraw = NativeButton(activity!, $"COBRAR {proceeds:N0} {MarketTenderName(tender)}");
                withdraw.Click += (_, _) =>
                    new global::Android.App.AlertDialog.Builder(activity!)
                        .SetMessage($"¿Retirar {proceeds:N0} {MarketTenderName(tender)} de tus ventas?")
                        .SetPositiveButton("COBRAR", (_, _) => GameInputQueue.Enqueue(() =>
                            MarketRequest(session, "proceeds", new Dictionary<string, object>
                            { ["slot"] = -1, ["price"] = 0, ["currency"] = tender })))
                        .SetNegativeButton("VOLVER", (_, _) => { }).Show();
                body.AddView(withdraw);
            }
            if (rows.Length == 0 && intent == null) body.AddView(KabraText(activity!,
                view == "personal" ? "Los objetos para publicar se preparan en el banco personal." : "No hay publicaciones."));
            foreach (var number in new[] { page - 1, page + 1 })
            {
                if (number < 0 || (number > page && !more)) continue;
                var button = NativeButton(activity!, number < page ? "PÁGINA ANTERIOR" : "PÁGINA SIGUIENTE");
                button.Click += (_, _) => GameInputQueue.Enqueue(() => MarketRequestPage(session, view!, number));
                body.AddView(button);
            }
        });
    }

    private static void MarketConfirm(AndroidGameActivity activity, MobileMarketSession session,
        MarketRow item, string view, string name)
    {
        if (view == "market" || view == "pending")
        {
            GameInputQueue.Enqueue(() =>
            {
                if (!MarketStillCurrent(session) || session.Request != Guid.Empty ||
                    session.View != view || !session.Rows.Contains(item)) return;
                session.BankIntent = new(view == "market" ? "buy" : "collect",
                    view, session.Number, item, item.Currency, item.Price);
                MarketRequestPage(session, "personal", 0);
            });
            return;
        }
        if (view == "mine")
        {
            new global::Android.App.AlertDialog.Builder(activity)
                .SetMessage("¿Cancelar la publicación de " + name + "?")
                .SetPositiveButton("CANCELAR PUBLICACIÓN", (_, _) => GameInputQueue.Enqueue(() =>
                {
                    if (session.View == view && session.Rows.Contains(item))
                        MarketRequest(session, "cancel", new Dictionary<string, object>
                        { ["listing"] = item.Listing.ToString("N"), ["currency"] = item.Currency });
                }))
                .SetNegativeButton("VOLVER", (_, _) => { }).Show();
            return;
        }

        var root = KabraPanel(activity);
        var count = NativeField(activity, "Cantidad");
        count.InputType = InputTypes.ClassNumber;
        count.Text = item.Count.ToString();
        var price = NativeField(activity, "Precio total");
        price.InputType = InputTypes.ClassNumber;
        var currency = new Spinner(activity);
        var tenderAdapter = new ArrayAdapter<string>(activity,
            global::Android.Resource.Layout.SimpleSpinnerDropDownItem, MarketTender.Select(x => x.Name).ToArray());
        currency.Adapter = tenderAdapter;
        root.AddView(count);
        root.AddView(price);
        root.AddView(currency);
        var dialog = new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle("Publicar " + name).SetView(root)
            .SetPositiveButton("PUBLICAR", (_, _) => { })
            .SetNegativeButton("VOLVER", (_, _) => { }).Create();
        dialog.Show();
        dialog.GetButton((int)global::Android.Content.DialogButtonType.Positive)!.Click += (_, _) =>
        {
            if (!int.TryParse(count.Text, out var qty) || qty < 1 || qty > item.Count)
            { count.Error = "Ingresá una cantidad válida."; return; }
            if (!long.TryParse(price.Text, out var value) || value is < 1 or > 10000000)
            { price.Error = "Ingresá un precio entre 1 y 10.000.000."; return; }
            var tender = currency.SelectedItemPosition;
            if (tender < 0 || tender >= MarketTender.Length) return;
            dialog.Dismiss();
            GameInputQueue.Enqueue(() =>
            {
                if (session.View == view && session.Rows.Contains(item))
                    MarketRequest(session, "list", new Dictionary<string, object>
                    {
                        ["slot"] = item.Slot, ["fingerprint"] = item.Fingerprint,
                        ["price"] = value, ["count"] = qty, ["currency"] = tender
                    });
            });
        };
    }

    private static void MarketConfirmBank(AndroidGameActivity activity, MobileMarketSession session,
        MarketBankIntent intent, int index, MarketRow? bankItem)
    {
        var item = ItemBase.Get(intent.Item.Item)?.Name ?? "Objeto";
        var action = intent.Operation == "buy" ? "Comprar" : "Retirar";
        var message = $"{item} ×{intent.Item.Count} · casilla {index + 1}";
        if (intent.Operation == "buy") message += $" · {intent.Amount:N0} {MarketTenderName(intent.Currency)}";
        new global::Android.App.AlertDialog.Builder(activity)
            .SetTitle(action).SetMessage(message)
            .SetPositiveButton(action, (_, _) => GameInputQueue.Enqueue(() =>
            {
                if (session.BankIntent != intent || session.View != "personal" ||
                    index / 32 != session.Number) return;
                var current = session.Rows.FirstOrDefault(row => row.Slot == index);
                if (current != bankItem) return;
                var payload = new Dictionary<string, object>
                {
                    ["listing"] = intent.Item.Listing.ToString("N"), ["slot"] = index, ["currency"] = intent.Currency
                };
                if (intent.Operation == "buy")
                {
                    payload["price"] = intent.Amount;
                    payload["fingerprint"] = bankItem!.Fingerprint;
                }
                MarketRequest(session, intent.Operation, payload);
            }))
            .SetNegativeButton("VOLVER", (_, _) => { }).Show();
    }
}
