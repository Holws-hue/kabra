using System;
using System.Globalization;
using Intersect.Client.General;
using Intersect.GameObjects;
using Intersect.Network.Packets.Server;
using Intersect.Enums;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private static readonly object KabraUiProtocolGate = new();
    private static (int Bronze, int Silver, int Gold) _kabraInventoryCoins = (-1, -1, -1);
    private static Guid _kabraInventoryCoinsOwner;
    private static long _kabraInventoryCoinsNext;
    private static Guid _kabraProfessionOwner;
    private static int[] _kabraProfessionXp = { -1, -1, -1, -1, -1 };
    private static long _kabraProfessionAt, _kabraProfessionNextRequest;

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
            if (_kabraProfessionOwner != Globals.Me?.Id || _kabraProfessionAt == 0 ||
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

    private static void KabraInventoryCoinsTick(bool inGame)
    {
        var player = inGame ? Globals.Me : null;
        var owner = player is { IsDisposed: false } ? player.Id : Guid.Empty;
        lock (KabraUiProtocolGate)
        {
            if (_kabraInventoryCoinsOwner != owner)
            {
                _kabraInventoryCoinsOwner = owner;
                _kabraInventoryCoins = (-1, -1, -1);
                _kabraInventoryCoinsNext = _kabraProfessionNextRequest = 0;
                KabraRefreshNativePages();
            }
            if (owner != Guid.Empty && player != null)
                KabraUpdateInventoryCoins(player, Environment.TickCount64);
        }
    }
}
