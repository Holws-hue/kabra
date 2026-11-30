using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Intersect.Client.General;
using Intersect.Client.Networking;
using Intersect.Network.Packets.Server;
using Intersect.Enums;
using Intersect.GameObjects;

namespace Intersect.Client.Core;

/// <summary>
/// Original Kabra V2 economy/profession protocols. Values and ownership always
/// come from the real game server, not Android-local counters.
/// Original DLL references: Kabra.Skins50.Client.dll, Kabra.Professions.Client.dll.
/// </summary>
public static partial class AndroidBridge
{
    private static readonly object KabraUiProtocolGate = new();
    private static readonly Guid KabraSkinsWire = new("48d944e8-6900-4655-90fc-c5fc13c920a3");
    private static readonly HashSet<int> KabraOwnedPanels = new() { 0 };
    private static readonly HashSet<int> KabraOwnedThemes = new() { 100 };
    private static Guid _kabraWalletOwner, _kabraWalletWaiting;
    private static long _kabraWalletLastQuery, _kabraWalletDeadline;
    private static string _kabraWalletPending = "", _kabraWalletNotice = "Consultando monedero...";
    private static int _kabraWalletPendingSkin;
    private static bool _kabraWalletReady, _kabraWalletLocked;
    private static long _kabraWalletBalance, _kabraWalletBronze = -1,
        _kabraWalletSilver = -1, _kabraWalletGold = -1;
    private static int _kabraEquippedSkin, _kabraEquippedTheme = 100;
    private static long _kabraWalletSampleAt;
    private static (int Bronze, int Silver, int Gold) _kabraInventoryCoins = (-1, -1, -1);
    private static long _kabraInventoryCoinsNext;


    private static Guid _kabraProfessionOwner;
    private static int[] _kabraProfessionXp = { -1, -1, -1, -1, -1 };
    private static long _kabraProfessionAt, _kabraProfessionNextRequest;

    internal readonly record struct KabraSkinChoice(
        int Id, string Name, string Currency, long Amount, long EquivalentPrice);

    // Verified from the SAME user's November 30 original Kabra.Skins50.Client.dll.
    internal static readonly KabraSkinChoice[] KabraPanelCatalog = {
        new(0,"Clásico","Gratis",0,0),
        new(1,"Rosa de Roi","Bronce",300,300),
        new(2,"Lavanda de Medianoche","Bronce",480,480),
        new(3,"Tierra del Herrero","Bronce",460,460),
        new(4,"Agua del Muelle","Plata",2,2002),
        new(5,"Pradera de Serica","Bronce",550,550),
        new(6,"Torre de Marfil","Plata",3,3003),
        new(7,"Caballo de Obsidiana","Plata",5,5005),
        new(8,"Huella de Zorro","Bronce",720,720),
        new(9,"Lobo de Escarcha","Plata",4,4004),
        new(10,"Gata Lunar","Plata",4,4004),
        new(11,"Sakura Ilustrada","Plata",6,6006),
        new(12,"Cometa Celeste","Plata",8,8008),
        new(13,"Forja Ardiente","Plata",8,8008),
        new(14,"Abismo Violeta","Oro",2,2004002),
        new(15,"Marea Real","Oro",3,3006003),
        new(16,"Bosque Esmeralda","Oro",3,3006003),
        new(17,"Dragón Carmesí","Oro",5,5010005),
        new(18,"Corte de Ajedrez","Oro",6,6012006),
        new(19,"Cromado Arcano","Oro",8,8016008),
        new(20,"Oro Solar","Oro",12,12024012),
        new(21,"Eclipse de Kabra","Oro",20,20040020),
        new(22,"Corona Astral","Oro",30,30060030),
        new(23,"Fénix de Ceniza","Plata",7,7007),
        new(24,"Ballena de Niebla","Plata",6,6006),
        new(25,"Búho del Oráculo","Plata",9,9009),
        new(26,"Guardián de Cobre","Bronce",850,850),
        new(27,"Koi del Dragón","Oro",4,4008004),
        new(28,"Reloj del Vacío","Oro",11,11022011)
    };
    internal static readonly KabraSkinChoice[] KabraThemeCatalog = {
        new(100,"Clásico de Kabra","Gratis",0,0),
        new(101,"Bosque encantado","Plata",3,3003),
        new(102,"Salón de Ajedrez","Plata",5,5005),
        new(103,"Acuario de Roi","Plata",8,8008),
        new(104,"Taller Astral","Oro",2,2004002),
        new(105,"Corte Carmesí","Oro",5,5010005),
        new(106,"Palacio del Eclipse","Oro",12,12024012)
    };

    internal readonly record struct KabraWalletSnapshot(
        bool Ready, bool Locked, long Balance, long Bronze, long Silver,
        long Gold, int EquippedPanel, int EquippedTheme,
        int[] OwnedPanels, int[] OwnedThemes, string Status, bool Waiting);

    internal static KabraWalletSnapshot KabraGetWalletSnapshot()
    {
        lock (KabraUiProtocolGate)
            return new(_kabraWalletReady, _kabraWalletLocked, _kabraWalletBalance,
                _kabraWalletBronze, _kabraWalletSilver, _kabraWalletGold,
                _kabraEquippedSkin, _kabraEquippedTheme,
                KabraOwnedPanels.ToArray(), KabraOwnedThemes.ToArray(),
                _kabraWalletNotice, _kabraWalletWaiting != Guid.Empty);
    }

    private static (int Bronze, int Silver, int Gold) KabraGetInventoryCoins()
    {
        lock (KabraUiProtocolGate) return _kabraInventoryCoins;
    }

    private static bool KabraVerifyNumber(string value, int max, out int result)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result)
            && result >= 0 && result <= max
            && result.ToString(CultureInfo.InvariantCulture) == value;
    }

    internal static void KabraRequestProfessions()
    {
        GameInputQueue.Enqueue(() =>
        {
            var me = Globals.Me;
            var now = Environment.TickCount64;
            if (me == null || me.IsDisposed || now < _kabraProfessionNextRequest) return;
            _kabraProfessionNextRequest = now + 4000;
            KabraSendChatCommand("/kabra-prof");
        });
    }

    internal static int[] KabraGetProfessions()
    {
        lock (KabraUiProtocolGate)
        {
            if (_kabraProfessionAt == 0 ||
                Environment.TickCount64 - _kabraProfessionAt > 90000)
                return new[] { -1, -1, -1, -1, -1 };
            return (int[])_kabraProfessionXp.Clone();
        }
    }

    internal static int KabraProfessionLevel(int xp)
    {
        if (xp < 0) return 0;
        int lo = 1, hi = 50;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (50 * (mid - 1) * (mid - 1) <= xp) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    internal static bool KabraReceiveProfessionNotice(ChatMsgPacket? packet)
    {
        if (packet?.Type != ChatMessageType.Notice ||
            packet.Target == null ||
            !packet.Target.StartsWith("KABRA_PROF_V1:", StringComparison.Ordinal))
            return false;
        var me = Globals.Me;
        if (me == null || me.Id == Guid.Empty ||
            packet.Target != "KABRA_PROF_V1:" + me.Id.ToString("N"))
            return true;
        const string prefix = "[KABRA_PROF_V1]";
        if (packet.Message?.StartsWith(prefix, StringComparison.Ordinal) != true)
            return true;
        var body = packet.Message[prefix.Length..];
        var parts = body.Split(',');
        if (parts.Length != 5 || body.Length < 9 || body.Length > 34) return true;
        var xp = new int[5];
        for (var i = 0; i < 5; i++)
            if (!KabraVerifyNumber(parts[i], 120050, out xp[i])) return true;
        lock (KabraUiProtocolGate)
        {
            _kabraProfessionOwner = me.Id;
            _kabraProfessionXp = xp;
            _kabraProfessionAt = Environment.TickCount64;
        }
        Report("KABRA_V57_PROFESSIONS_SERVER_UPDATE");
        KabraRefreshNativePages();
        return true;
    }

    private static void KabraResetWallet(Guid owner)
    {
        _kabraWalletOwner = owner;
        _kabraWalletWaiting = Guid.Empty;
        _kabraWalletLastQuery = 0;
        _kabraWalletDeadline = 0;
        _kabraWalletPending = "";
        _kabraWalletPendingSkin = 0;
        _kabraWalletReady = false;
        _kabraWalletLocked = false;
        _kabraWalletBalance = 0;
        _kabraWalletBronze = _kabraWalletSilver = _kabraWalletGold = -1;
        _kabraEquippedSkin = 0;
        _kabraEquippedTheme = 100;
        _kabraWalletNotice = "Consultando monedero...";
        KabraOwnedPanels.Clear();
        KabraOwnedPanels.Add(0);
        KabraOwnedThemes.Clear();
        KabraOwnedThemes.Add(100);
        _kabraWalletSampleAt = 0;
        _kabraInventoryCoins = (-1, -1, -1);
        _kabraInventoryCoinsNext = 0;
    }

    private static void KabraUpdateInventoryCoins(Intersect.Client.Entities.Player me, long now)
    {
        if (now < _kabraInventoryCoinsNext) return;
        _kabraInventoryCoinsNext = now + 500;
        int ReadCoin(int index)
        {
            var id = MarketTender[index].Id;
            return ItemBase.Get(id) == null ? -1 : me.GetQuantityOfItemInInventory(id);
        }
        var amounts = (ReadCoin(0), ReadCoin(1), ReadCoin(2));
        if (amounts == _kabraInventoryCoins) return;
        _kabraInventoryCoins = amounts;
        KabraRefreshNativePages();
    }

    private static void KabraSkinTick(bool inGame)
    {
        var me = Globals.Me;
        lock (KabraUiProtocolGate)
        {
            if (!inGame || me == null || me.Id == Guid.Empty || me.IsDisposed)
            {
                if (_kabraWalletOwner != Guid.Empty)
                    KabraResetWallet(Guid.Empty);
                return;
            }
            if (_kabraWalletOwner != me.Id)
                KabraResetWallet(me.Id);

            var now = Environment.TickCount64;
            KabraUpdateInventoryCoins(me, now);
            if (_kabraWalletWaiting != Guid.Empty && now > _kabraWalletDeadline)
            {
                var wasPurchase = _kabraWalletPending != "state";
                _kabraWalletWaiting = Guid.Empty;
                _kabraWalletPending = "";
                _kabraWalletPendingSkin = 0;
                _kabraWalletReady = false;
                _kabraWalletNotice = wasPurchase
                    ? "Resultado incierto. Consultando estado sin repetir la compra."
                    : "Sin respuesta del monedero, reintentando consulta.";
                _kabraWalletLastQuery = now;
            }
            if (!Globals.ConnectionLost && _kabraWalletWaiting == Guid.Empty &&
                (_kabraWalletLastQuery == 0 ||
                    now - _kabraWalletLastQuery > (_kabraWalletReady ? 15000 : 4000)))
                KabraSkinSendCore("state", 0, me);
        }
    }

    internal static void KabraSkinRequestState()
    {
        GameInputQueue.Enqueue(() =>
        {
            lock (KabraUiProtocolGate)
            {
                var me = Globals.Me;
                if (me == null || me.IsDisposed || Globals.ConnectionLost) return;
                if (_kabraWalletOwner != me.Id) KabraResetWallet(me.Id);
                if (_kabraWalletWaiting != Guid.Empty) return;
                if (Environment.TickCount64 - _kabraWalletLastQuery < 1300) return;
                KabraSkinSendCore("state", 0, me);
            }
        });
    }

    internal static void KabraSkinRequest(string op, int skinId)
    {
        GameInputQueue.Enqueue(() =>
        {
            var me = Globals.Me;
            if (me == null || me.IsDisposed || me.Id == Guid.Empty ||
                Globals.ConnectionLost || me.Level < 10) return;
            lock (KabraUiProtocolGate)
            {
                if (!_kabraWalletReady || _kabraWalletLocked ||
                    _kabraWalletWaiting != Guid.Empty ||
                    _kabraWalletOwner != me.Id) return;
                var skin = KabraSkinFind(skinId);
                if (skin == null) return;
                bool owned = skinId >= 100 ? KabraOwnedThemes.Contains(skinId)
                    : KabraOwnedPanels.Contains(skinId);
                if (op == "buy" && (skinId is 0 or 100 ||
                    owned || _kabraWalletBalance < skin.Value.EquivalentPrice)) return;
                if (op == "equip" && (!owned ||
                    (skinId >= 100 ? _kabraEquippedTheme : _kabraEquippedSkin) == skinId)) return;
                if (op == "clear" && _kabraEquippedSkin == 0) return;
                if (op == "clear-theme" && _kabraEquippedTheme == 100) return;
                if (op is not ("buy" or "equip" or "clear" or "clear-theme")) return;
                KabraSkinSendCore(op, skinId, me);
            }
        });
    }

    private static KabraSkinChoice? KabraSkinFind(int skinId)
    {
        if (skinId >= 0 && skinId < KabraPanelCatalog.Length)
            return KabraPanelCatalog[skinId];
        if (skinId >= 100 && skinId < 100 + KabraThemeCatalog.Length)
            return KabraThemeCatalog[skinId - 100];
        return null;
    }

    // Called only from game-thread UI actions while holding KabraUiProtocolGate.
    private static void KabraSkinSendCore(string operation, int id, Intersect.Client.Entities.Player me)
    {
        var request = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new
        {
            op = operation,
            request = request.ToString("N"),
            id,
            device = "mobile",
            atlas = 52
        });
        try
        {
            _kabraWalletWaiting = request;
            _kabraWalletPending = operation;
            _kabraWalletPendingSkin = id;
            _kabraWalletDeadline = Environment.TickCount64 + 7000;
            _kabraWalletLastQuery = Environment.TickCount64;
            _kabraWalletNotice = "Esperando respuesta del servidor...";
            Intersect.Client.Networking.Network.SendPacket(new Intersect.Network.Packets.Client.EventInputVariablePacket(KabraSkinsWire,
                false, 1, json));
            Report("KABRA_V57_SKIN_REQUEST: " + operation);
        }
        catch (Exception ex)
        {
            _kabraWalletWaiting = Guid.Empty;
            _kabraWalletReady = false;
            _kabraWalletNotice = "No se pudo conectar con la tienda.";
            Report("KABRA_V57_SKIN_REQUEST_FAILED: " + ex.GetType().Name);
        }
    }

    internal static bool KabraReceiveSkinEvent(EventDialogPacket? packet)
    {
        if (packet == null || packet.EventId != KabraSkinsWire)
            return false;
        var me = Globals.Me;
        if (me == null || me.Id == Guid.Empty || packet.Type != 0 ||
            packet.Responses == null || packet.Responses.Length != 0 ||
            packet.Face != "KABRA_SKINS50_V1:" + me.Id.ToString("N"))
            return true;
        if (packet.Prompt == null || packet.Prompt.Length <= 2 ||
            packet.Prompt.Length > 10000) return true;
        // Server may send several dialogs during high network traffic;
        // parsing is bounded and the pending request ID must match.
        try
        {
            using var doc = JsonDocument.Parse(packet.Prompt);
            var body = doc.RootElement;
            if (body.ValueKind != JsonValueKind.Object) return true;
            // Original V2 Skin50 replies use {op:"state",actor:"<guid>"}
            // (not a "type" property); validate the sender and the request.
            if (!body.TryGetProperty("op", out var kind) ||
                kind.GetString() != "state" ||
                !body.TryGetProperty("actor", out var actorText) ||
                !Guid.TryParseExact(actorText.GetString(), "N", out var actor) ||
                actor != me.Id) return true;
            if (!body.TryGetProperty("request", out var requestString) ||
                !Guid.TryParseExact(requestString.GetString(), "N", out var request))
                return true;
            lock (KabraUiProtocolGate)
            {
                if (request != _kabraWalletWaiting || request == Guid.Empty ||
                    _kabraWalletOwner != me.Id) return true;

                if (body.TryGetProperty("available", out var available) &&
                    available.ValueKind == JsonValueKind.False)
                {
                    _kabraWalletWaiting = Guid.Empty;
                    _kabraWalletReady = false;
                    _kabraWalletNotice = "El servidor no tiene el monedero disponible.";
                    return true;
                }

                var pending = _kabraWalletPending;
                var pendingId = _kabraWalletPendingSkin;
                if (!body.TryGetProperty("balance", out var bal) ||
                    !bal.TryGetInt64(out var newBalance) || newBalance < 0 ||
                    !body.TryGetProperty("owned", out var ownedArray) ||
                    ownedArray.ValueKind != JsonValueKind.Array) return true;
                var panels = new HashSet<int>();
                foreach (var entry in ownedArray.EnumerateArray())
                {
                    if (!entry.TryGetInt32(out var id) ||
                        id is < 0 or >= 29 || !panels.Add(id)) return true;
                }
                panels.Add(0);
                var themes = new HashSet<int> { 100 };
                if (body.TryGetProperty("themes", out var themesArray))
                {
                    if (themesArray.ValueKind != JsonValueKind.Array) return true;
                    foreach (var entry in themesArray.EnumerateArray())
                    {
                        if (!entry.TryGetInt32(out var id) ||
                            id is < 100 or > 106 || (id != 100 && !themes.Add(id)))
                            return true;
                    }
                }
                int equippedPanel = 0;
                if (body.TryGetProperty("equipped", out var panelId) &&
                    (!panelId.TryGetInt32(out equippedPanel) || !panels.Contains(equippedPanel)))
                    return true;
                int equippedTheme = 100;
                if (body.TryGetProperty("theme", out var themeId))
                {
                    if (!themeId.TryGetInt32(out equippedTheme)) return true;
                    if (equippedTheme == 0) equippedTheme = 100;
                    if (!themes.Contains(equippedTheme)) return true;
                }

                long bronze = -1, silver = -1, gold = -1;
                if (body.TryGetProperty("coins", out var coinArray))
                {
                    if (coinArray.ValueKind != JsonValueKind.Array ||
                        coinArray.GetArrayLength() != 3 ||
                        !coinArray[0].TryGetInt64(out bronze) ||
                        !coinArray[1].TryGetInt64(out silver) ||
                        !coinArray[2].TryGetInt64(out gold) ||
                        bronze < 0 || silver < 0 || gold < 0 ||
                        checked(bronze + silver * 1001L + gold * 1002001L)
                            != newBalance) return true;
                }
                var success = body.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
                var serverStatus = body.TryGetProperty("status", out var status) &&
                    status.ValueKind == JsonValueKind.String ? status.GetString() : "";
                KabraOwnedPanels.Clear();
                KabraOwnedPanels.UnionWith(panels);
                KabraOwnedThemes.Clear();
                KabraOwnedThemes.UnionWith(themes);
                _kabraWalletBalance = newBalance;
                _kabraWalletBronze = bronze;
                _kabraWalletSilver = silver;
                _kabraWalletGold = gold;
                _kabraEquippedSkin = equippedPanel;
                _kabraEquippedTheme = equippedTheme;
                _kabraWalletReady = true;
                _kabraWalletLocked = body.TryGetProperty("locked", out var locked) &&
                    locked.ValueKind == JsonValueKind.True;
                _kabraWalletWaiting = Guid.Empty;
                _kabraWalletPending = "";
                _kabraWalletPendingSkin = 0;
                _kabraWalletSampleAt = Environment.TickCount64;
                _kabraWalletNotice = pending == "state"
                    ? "Monedero confirmado por el servidor"
                    : (success ? "Operación confirmada · " + serverStatus :
                        "Operación rechazada · " + serverStatus);
                Report("KABRA_V57_WALLET_CONFIRMED: " + (pending == "state" ?
                    "state" : success ? pending : "rejected"));
            }
            KabraRefreshNativePages();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or
            InvalidOperationException or OverflowException or ArgumentException)
        {
            Report("KABRA_V57_SKIN_REPLY_INVALID: " + ex.GetType().Name);
            return true;
        }
    }
}

