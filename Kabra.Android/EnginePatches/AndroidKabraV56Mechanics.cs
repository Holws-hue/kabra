using System;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Text.Json;
using Intersect.Client.Framework.Entities;
using Intersect.Client.Maps;
using Intersect.Client.General;
using Microsoft.Xna.Framework;
using Intersect.Client.Networking;
using Intersect.Client.Entities;
using Intersect.Enums;
using Intersect.Network.Packets.Server;

namespace Intersect.Client.Core;

/// <summary>
/// Android port of the original Kabra V2 *server protocol* as observed in:
///   Kabra.Motion.Client.dll / KabraMotion
///   Kabra.Survival68.Client.dll / SurvivalClient
///   Kabra.Sleep696.Client.dll / RestHud
///   Kabra.Swim.Client.dll / SwimClient
/// The Windows EXE remains untouched. No survival rules, health damage or
/// recovery are computed here: the existing Kabra server is authoritative.
/// </summary>
public static partial class AndroidBridge
{
    private static readonly object KabraProtocolGate = new();
    private static volatile bool _kabraNativeRunHeld;
    private static Guid _kabraProtocolOwner = Guid.Empty;
    private static bool _kabraRunRequested, _kabraRunPossible;
    private static bool _kabraStaminaBlocked;
    private static int _kabraRunAccepted, _kabraRunTries;
    private static long _kabraRunNextSend, _kabraProbeNextSend;
    private static int _kabraProbeCount;
    private static int _kabraStamina = -1, _kabraMaxStamina = -1;
    private static long _kabraStaminaAt;
    private static int _kabraHunger = -1, _kabraThirst = -1, _kabraCharges = -1;
    private static bool? _kabraBleeding;
    private static long _kabraSurvivalAt;
    private static int _kabraSleepMode = -1, _kabraEnergy = -1, _kabraSleepProgress = -1;
    private static long _kabraSleepAt, _kabraIllUntil;
    private static int _kabraOxygenRemaining = -1;
    private static long _kabraOxygenAt;
    private static long _kabraProtocolNextTick, _kabraProtocolLastHudNotice;
    private static long _kabraJumpNext, _kabraJumpAcceptedAt;
    private static long _kabraJumpRequestedAt;
    private static long _kabraSwimNextReady;
    private static int _kabraSwimReadyTries;
    private static long _kabraWetSince;
    private static long _kabraDrySince;
    private static long _kabraWaterMoveUntil;
    private static Direction _kabraWaterDirection;
    private static long _kabraDiveAt, _kabraClimbAt;
    private static bool _kabraWasWet;
    private sealed record WaterMap(int Revision, HashSet<(int X, int Y)> Tiles);
    private static readonly Lazy<Dictionary<Guid, WaterMap>> KabraWaterMaps = new(KabraReadWaterMaps);

    public readonly record struct KabraServerSnapshot(
        int Stamina, int MaxStamina, bool Running, bool Exhausted,
        int Hunger, int Thirst, bool? Bleeding, int BandageCharges,
        int SleepMode, int Energy, int SleepProgress,
        bool Ill, int OxygenRemaining, long SampleAgeMs);

    private static global::Android.Widget.Button KabraRunButton(AndroidGameActivity activity)
    {
        var button = NativeButton(activity, "CORRER");
        button.TextSize = 11;
        button.ContentDescription = "Correr utilizando el protocolo auténtico de Kabra";
        button.Touch += (_, e) =>
        {
            if (e.Event == null) return;
            switch (e.Event.ActionMasked)
            {
                case global::Android.Views.MotionEventActions.Down:
                    KabraSetRunPressed(true);
                    button.PerformHapticFeedback(global::Android.Views.FeedbackConstants.VirtualKey);
                    button.Alpha = .75f;
                    button.Animate()?.ScaleX(.94f)?.ScaleY(.94f)?.SetDuration(75)?.Start();
                    break;
                case global::Android.Views.MotionEventActions.Up:
                case global::Android.Views.MotionEventActions.Cancel:
                    KabraSetRunPressed(false);
                    button.Alpha = 1f;
                    button.Animate()?.ScaleX(1f)?.ScaleY(1f)?.SetDuration(90)?.Start();
                    break;
            }
            e.Handled = true;
        };
        return button;
    }

    /// <summary>
    /// Real Kabra Swim63 jump command, without inventing character stats or
    /// a local fake J binding. The server checks map and cooldown and replies
    /// through a KABRA_SWIM63 J:1/J:0 notice.
    /// </summary>
    public static void KabraRequestJump()
    {
        GameInputQueue.Enqueue(() =>
        {
            var me = Globals.Me;
            if (me == null || me.IsDisposed || Globals.ConnectionLost
                || Globals.GameState != GameStates.InGame ||
                me.Vital[(int)Vital.Health] <= 0 || me.IsBusy) return;
            var now = Environment.TickCount64;
            if (now < _kabraJumpNext) return;
            _kabraJumpNext = now + 1000;
            lock (KabraProtocolGate)
            {
                var direction = me.MoveDir == Direction.None ? me.Dir : me.MoveDir;
                var swimming = KabraIsWater(me.MapId, me.X, me.Y, me.Z);
                if (KabraResolveWaterTarget(me, new global::Intersect.Point(me.X, me.Y)
                    + direction.GetDeltaPoint(), out var targetMap, out var x, out var y)
                    && direction is Direction.Up or Direction.Down or Direction.Left or Direction.Right)
                {
                    var wetAhead = KabraIsWater(targetMap, x, y, me.Z);
                    if (swimming != wetAhead)
                    {
                        _kabraWaterDirection = direction;
                        _kabraWaterMoveUntil = now + 280;
                        return;
                    }
                }
                if (swimming) return;
                if (KabraSendChatCommand("/kabra-swim63 jump"))
                    _kabraJumpRequestedAt = now;
            }
        });
    }

    public static void KabraSetRunPressed(bool pressed)
    {
        // Direct native control state, not a simulated Windows keyboard key.
        _kabraNativeRunHeld = pressed;
    }

    private static void KabraClearProtocol()
    {
        _kabraProtocolOwner = Guid.Empty;
        _kabraNativeRunHeld = false;
        _kabraRunRequested = _kabraRunPossible = false;
        _kabraStaminaBlocked = false;
        _kabraRunAccepted = _kabraRunTries = _kabraProbeCount = 0;
        _kabraRunNextSend = _kabraProbeNextSend = 0;
        _kabraStamina = _kabraMaxStamina = -1;
        _kabraStaminaAt = 0;
        _kabraHunger = _kabraThirst = _kabraCharges = -1;
        _kabraBleeding = null;
        _kabraSurvivalAt = 0;
        _kabraSleepMode = _kabraEnergy = _kabraSleepProgress = -1;
        _kabraSleepAt = _kabraIllUntil = 0;
        _kabraOxygenRemaining = -1;
        _kabraOxygenAt = 0;
        _kabraProtocolNextTick = 0;
        _kabraJumpNext = 0;
        _kabraJumpAcceptedAt = 0;
        _kabraJumpRequestedAt = 0;
        _kabraSwimNextReady = 0;
        _kabraSwimReadyTries = 0;
        _kabraWetSince = _kabraDrySince = 0;
        _kabraWaterMoveUntil = _kabraDiveAt = _kabraClimbAt = 0;
        _kabraWaterDirection = Direction.None;
        _kabraWasWet = false;
    }

    private static bool KabraSendChatCommand(string text)
    {
        try
        {
            PacketSender.SendChatMsg(text, 0);
            return true;
        }
        catch (InvalidOperationException ex) when (ex.Message == "Socket not created.")
        {
            return false;
        }
        catch (Exception ex)
        {
            if (Environment.TickCount64 - _kabraProtocolLastHudNotice > 6000)
            {
                _kabraProtocolLastHudNotice = Environment.TickCount64;
                Report("KABRA_PROTOCOL_SEND_FAILED: " + ex.GetType().Name);
            }
            return false;
        }
    }

    // Must run on the Intersect game thread. Mirrors original KabraMotion.Tick.
    private static void KabraTickProtocol(bool inGame)
    {
        var me = Globals.Me;
        var now = Environment.TickCount64;
        lock (KabraProtocolGate)
        {
            if (!inGame || me == null || me.Id == Guid.Empty || me.IsDisposed)
            {
                if (_kabraProtocolOwner != Guid.Empty && _kabraRunRequested)
                    KabraSendChatCommand("/kabra-run off");
                KabraClearProtocol();
                return;
            }
            if (_kabraProtocolOwner != me.Id)
            {
                KabraClearProtocol();
                _kabraProtocolOwner = me.Id;
            }
            var wet = KabraIsWater(me.MapId, me.X, me.Y, me.Z);
            if (wet != _kabraWasWet)
            {
                _kabraWasWet = wet;
                if (wet) _kabraWetSince = now;
                else _kabraDrySince = now;
            }
            if (now < _kabraProtocolNextTick) return;
            _kabraProtocolNextTick = now + 50;

            if (!Globals.ConnectionLost && _kabraOxygenAt == 0 && _kabraSwimReadyTries < 2 && now >= _kabraSwimNextReady)
            {
                _kabraSwimNextReady = now + 3000;
                if (KabraSendChatCommand("/kabra-swim63 ready"))
                    _kabraSwimReadyTries++;
            }

            // Exactly the Windows client's two probe attempts for server max.
            if (_kabraMaxStamina < 1 && _kabraProbeCount < 2 && now >= _kabraProbeNextSend)
            {
                _kabraProbeNextSend = now + 1800;
                if (KabraSendChatCommand("/kabra-stam"))
                    _kabraProbeCount++;
            }

            bool wants = _kabraNativeRunHeld && me.Vital[(int)Vital.Health] > 0
                         && !me.IsBusy && !Globals.ConnectionLost;
            if (!wants) _kabraStaminaBlocked = false;
            if (_kabraMaxStamina > 0 && _kabraStamina <= 0 && wants)
                _kabraStaminaBlocked = true;
            if (_kabraStaminaBlocked) wants = false;

            if (_kabraRunRequested != wants)
            {
                _kabraRunRequested = wants;
                _kabraRunTries = 0;
                _kabraRunNextSend = 0;
                if (!wants) _kabraRunAccepted = 0;
            }

            if ((wants ? (_kabraRunAccepted == 0) : _kabraRunPossible)
                && _kabraRunTries < 2 && now >= _kabraRunNextSend)
            {
                _kabraRunNextSend = now + 800;
                _kabraRunTries++;
                if (wants) _kabraRunPossible = true;
                var command = !wants ? "/kabra-run off"
                    : (_kabraMaxStamina > 0 ? "/kabra-run on3" : "/kabra-run on2");
                KabraSendChatCommand(command);
                Report("KABRA_RUN_COMMAND: " + (wants ? "on" : "off"));
            }
        }
    }

    public static float KabraScaleMovementTime(float normal, Entity entity)
    {
        lock (KabraProtocolGate)
        {
            if (normal <= 0 || entity != Globals.Me || entity.Id != _kabraProtocolOwner)
                return normal;
            if (KabraIsWater(entity.MapId, entity.X, entity.Y, entity.Z)) return normal * 1.55f;
            if (_kabraRunAccepted > 0 && _kabraRunRequested)
                return normal * (_kabraRunAccepted >= 2 ? 0.75f : 0.8f);
            return normal;
        }
    }

    private static Dictionary<Guid, WaterMap> KabraReadWaterMaps()
    {
        var result = new Dictionary<Guid, WaterMap>();
        try
        {
            var file = new FileInfo(Path.Combine(Environment.CurrentDirectory, "resources", "kabra-water.json"));
            if (!file.Exists || file.Length > 8000000) return result;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            var root = doc.RootElement;
            if (root.GetProperty("version").GetInt32() != 1) return result;
            var revisions = root.GetProperty("revisions");
            foreach (var map in root.GetProperty("maps").EnumerateObject())
            {
                var id = Guid.ParseExact(map.Name, "D");
                var revision = revisions.GetProperty(map.Name).GetInt32();
                var tiles = new HashSet<(int X, int Y)>();
                foreach (var tile in map.Value.EnumerateArray())
                {
                    if (tile.ValueKind != JsonValueKind.Array || tile.GetArrayLength() != 2)
                        throw new JsonException("Invalid water coordinate.");
                    var x = tile[0].GetInt32();
                    var y = tile[1].GetInt32();
                    if (x is < 0 or > 255 || y is < 0 or > 255)
                        throw new JsonException("Invalid water coordinate.");
                    tiles.Add((x, y));
                }
                result.Add(id, new WaterMap(revision, tiles));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or FormatException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            result.Clear();
            Report("KABRA_V58_WATER_CONFIG_INVALID: " + ex.GetType().Name);
        }
        return result;
    }

    private static bool KabraIsWater(Guid map, int x, int y, int z)
    {
        if (z != 0 || !KabraWaterMaps.Value.TryGetValue(map, out var water)
            || !water.Tiles.Contains((x, y))) return false;
        var instance = MapInstance.Get(map);
        var tiles = instance?.Attributes;
        return instance?.Revision == water.Revision && tiles != null
            && (uint)x < tiles.GetLength(0) && (uint)y < tiles.GetLength(1)
            && tiles[x, y]?.Type == MapAttributeType.Blocked;
    }

    private static bool KabraResolveWaterTarget(Player player, global::Intersect.Point target,
        out Guid map, out int x, out int y)
    {
        map = player.MapId;
        x = target.X;
        y = target.Y;
        var instance = MapInstance.Get(map);
        var grid = Globals.MapGrid;
        if (instance?.Attributes == null || grid == null) return false;
        var width = instance.Attributes.GetLength(0);
        var height = instance.Attributes.GetLength(1);
        if (width == 0 || height == 0 || x < -1 || x > width || y < -1 || y > height) return false;
        if ((uint)x < width && (uint)y < height) return true;
        var gx = instance.GridX + (x < 0 ? -1 : x >= width ? 1 : 0);
        var gy = instance.GridY + (y < 0 ? -1 : y >= height ? 1 : 0);
        if ((uint)gx >= grid.GetLength(0) || (uint)gy >= grid.GetLength(1)) return false;
        x = (x + width) % width;
        y = (y + height) % height;
        map = grid[gx, gy];
        return map != Guid.Empty;
    }

    public static void KabraApplyWaterInput(Player player)
    {
        if (!player.IsMoving && player.MoveDir == Direction.None &&
            Environment.TickCount64 <= _kabraWaterMoveUntil)
            player.MoveDir = _kabraWaterDirection;
    }

    public static int KabraEvaluateWaterMove(Player player, global::Intersect.Point target, ref IEntity? blockedBy)
    {
        var ordinary = player.IsTileBlocked(target, player.Z, player.MapId, ref blockedBy);
        if (player != Globals.Me || player.Z != 0 ||
            !KabraResolveWaterTarget(player, target, out var map, out var x, out var y))
            return ordinary;
        var wet = KabraIsWater(player.MapId, player.X, player.Y, player.Z);
        var targetWet = KabraIsWater(map, x, y, player.Z);
        if (!wet && !targetWet) return ordinary;
        var dx = target.X - player.X;
        var dy = target.Y - player.Y;
        if (Math.Abs(dx) + Math.Abs(dy) != 1)
            return wet && ordinary == -1 ? -2 : ordinary;
        if (targetWet ? ordinary != -2 : ordinary != -1) return ordinary;
        if (wet == targetWet) return -1;
        var now = Environment.TickCount64;
        if (now > _kabraWaterMoveUntil ||
            _kabraWaterDirection.GetDeltaPoint() != new global::Intersect.Point(dx, dy)) return -2;
        _kabraWaterMoveUntil = 0;
        if (targetWet) _kabraDiveAt = now;
        else _kabraClimbAt = now;
        return -1;
    }

    public static void KabraAdjustPlayerSprite(Entity entity, ref global::Intersect.Client.Framework.GenericClasses.FloatRect source,
        ref global::Intersect.Client.Framework.GenericClasses.FloatRect destination)
    {
        // Adjust only the visible sprite and paperdoll. Tile coordinates and hit detection remain server-driven.
        if (entity != Globals.Me) return;
        lock (KabraProtocolGate)
        {
            if (entity.Id != _kabraProtocolOwner || source.Height <= 0 || destination.Height <= 0) return;
            var now = Environment.TickCount64;
            var swimming = KabraIsWater(entity.MapId, entity.X, entity.Y, entity.Z);
            var depth = swimming ? Math.Clamp((now - _kabraWetSince) / 190f, 0f, 1f)
                : _kabraDrySince > 0 ? 1f - Math.Clamp((now - _kabraDrySince) / 230f, 0f, 1f) : 0f;
            const float diveDuration = 380f;
            if (swimming && _kabraDiveAt > 0 && now - _kabraDiveAt < diveDuration)
                destination.Y -= 18f * MathF.Sin((now - _kabraDiveAt) / diveDuration * MathF.PI);
            else if (!swimming && _kabraClimbAt > 0 && now - _kabraClimbAt < 410)
                destination.Y -= 11f * MathF.Sin((now - _kabraClimbAt) / 410f * MathF.PI);
            else if (depth > 0)
            {
                var height = Math.Clamp(MathF.Round(source.Height * (1f - 0.58f * depth)), 1f, source.Height);
                var fraction = height / source.Height;
                var bob = swimming ? MathF.Sin((now % 1000000) * 0.0093f) * 0.75f : 0f;
                destination.Y += destination.Height * (1f - fraction) + bob;
                destination.Height *= fraction;
                source.Height = height;
            }
            else if (_kabraJumpAcceptedAt > 0 && now - _kabraJumpAcceptedAt < 410)
            {
                var progress = (now - _kabraJumpAcceptedAt) / 410f;
                destination.Y -= 13f * MathF.Sin(progress * MathF.PI);
            }
        }
    }

    // PacketHandler invokes this before chat is rendered. Handles only the
    // server's private notices, and strictly checks the target player GUID.
    public static bool KabraReceiveServerNotice(ChatMsgPacket? packet)
    {
        var me = Globals.Me;
        if (packet == null || packet.Type != ChatMessageType.Notice || me == null
            || me.Id == Guid.Empty || packet.Target == null || packet.Message == null)
            return false;
        string target = packet.Target, message = packet.Message;
        if (!(target.StartsWith("KABRA_STAM_V1:", StringComparison.Ordinal) ||
              target.StartsWith("KABRA_RUN_V1:", StringComparison.Ordinal) ||
              target.StartsWith("KABRA_SURV68:", StringComparison.Ordinal) ||
              target.StartsWith("KABRA_SLEEP696:", StringComparison.Ordinal) ||
              target.StartsWith("KABRA_ILL694:", StringComparison.Ordinal) ||
              target.StartsWith("KABRA_SWIM63:", StringComparison.Ordinal)))
            return false;

        int colon = target.IndexOf(':');
        if (colon < 0 || target.Length != colon + 1 + 32 ||
            !Guid.TryParseExact(target.AsSpan(colon + 1), "N", out var owner) ||
            owner != me.Id) return true;
        long now = Environment.TickCount64;
        lock (KabraProtocolGate)
        {
            if (_kabraProtocolOwner == Guid.Empty) _kabraProtocolOwner = me.Id;
            if (_kabraProtocolOwner != me.Id) return true;
            if (target.StartsWith("KABRA_STAM_V1:", StringComparison.Ordinal))
            {
                const string header = "[KABRA_STAM_V1]";
                if (message.StartsWith(header, StringComparison.Ordinal))
                {
                    var body = message[header.Length..].Split(',');
                    if (body.Length == 2 && KabraNumber(body[0], 10000, out var current)
                        && KabraNumber(body[1], 10000, out var max)
                        && max >= 1 && current <= max)
                    {
                        if (_kabraMaxStamina <= 0 && _kabraRunRequested)
                        {
                            _kabraRunAccepted = 0;
                            _kabraRunNextSend = 0;
                            _kabraRunTries = 0;
                        }
                        _kabraStamina = current;
                        _kabraMaxStamina = max;
                        _kabraStaminaAt = now;
                        if (current == 0)
                        {
                            _kabraStaminaBlocked |= _kabraRunRequested;
                            _kabraRunAccepted = 0;
                        }
                    }
                }
            }
            else if (target.StartsWith("KABRA_RUN_V1:", StringComparison.Ordinal))
            {
                if ((message == "[KABRA_RUN_V1]1" || message == "[KABRA_RUN_V1]2")
                    && _kabraMaxStamina <= 0
                    || message == "[KABRA_RUN_V1]3" && _kabraMaxStamina > 0
                        && _kabraStamina > 0 && !_kabraStaminaBlocked)
                {
                    _kabraRunAccepted = _kabraRunRequested ? message[^1] - '0' : 0;
                    _kabraRunPossible = true;
                }
                else if (message == "[KABRA_RUN_V1]0")
                {
                    _kabraRunAccepted = 0;
                    _kabraRunPossible = false;
                }
            }
            else if (target.StartsWith("KABRA_SURV68:", StringComparison.Ordinal))
            {
                const string header = "[KABRA_SURV68]S:";
                if (message.StartsWith(header, StringComparison.Ordinal)
                    && message.Length <= header.Length + 12)
                {
                    var parts = message[header.Length..].Split(':');
                    if (parts.Length == 4 && KabraNumber(parts[0], 100, out var hunger)
                        && KabraNumber(parts[1], 100, out var thirst)
                        && KabraNumber(parts[2], 1, out var bleeding)
                        && KabraNumber(parts[3], 3, out var charges))
                    {
                        _kabraHunger = hunger;
                        _kabraThirst = thirst;
                        _kabraBleeding = bleeding == 1;
                        _kabraCharges = charges;
                        _kabraSurvivalAt = now;
                    }
                }
            }
            else if (target.StartsWith("KABRA_SLEEP696:", StringComparison.Ordinal))
            {
                var parts = message.Split('|');
                if (message.Length <= 13 && parts.Length == 3
                    && KabraNumber(parts[0], 4, out var mode)
                    && KabraNumber(parts[1], 100, out var energy)
                    && KabraNumber(parts[2], 60000, out var progress)
                    && progress <= (mode == 1 ? 60000 : mode == 2 ? 100 : 0))
                {
                    _kabraSleepMode = mode;
                    _kabraEnergy = energy;
                    _kabraSleepProgress = progress;
                    _kabraSleepAt = now;
                }
            }
            else if (target.StartsWith("KABRA_ILL694:", StringComparison.Ordinal))
            {
                if (KabraNumber(message, 45000, out var ms))
                    _kabraIllUntil = now + ms;
            }
            else if (target.StartsWith("KABRA_SWIM63:", StringComparison.Ordinal))
            {
                const string header = "[KABRA_SWIM63]";
                if (message == header + "J:1" || message == header + "J:0")
                {
                    if (_kabraJumpRequestedAt > 0 && now - _kabraJumpRequestedAt < 2500
                        && message == header + "J:1" && !KabraIsWater(me.MapId, me.X, me.Y, me.Z))
                        _kabraJumpAcceptedAt = now;
                    _kabraJumpRequestedAt = 0;
                }
                if (message.StartsWith(header + "S:", StringComparison.Ordinal) &&
                    int.TryParse(message.AsSpan((header + "S:").Length),
                        NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var oxygenRemaining)
                    && oxygenRemaining >= -1 && oxygenRemaining <= 12000
                    && (header + "S:" + oxygenRemaining.ToString(CultureInfo.InvariantCulture)) == message)
                {
                    _kabraOxygenRemaining = oxygenRemaining;
                    _kabraOxygenAt = now;
                }
            }
        }
        return true;
    }

    private static bool KabraNumber(string text, int max, out int result) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out result)
        && result >= 0 && result <= max
        && result.ToString(CultureInfo.InvariantCulture) == text;

    private static KabraServerSnapshot KabraGetSnapshot()
    {
        var now = Environment.TickCount64;
        lock (KabraProtocolGate)
        {
            var survivalValid = _kabraSurvivalAt > 0 && now - _kabraSurvivalAt <= 90000;
            var sleepValid = _kabraSleepAt > 0 && now - _kabraSleepAt < 12000;
            var staminaValid = _kabraStaminaAt > 0 && now - _kabraStaminaAt <= 12000;
            var oxygenValid = _kabraWasWet && _kabraOxygenAt > _kabraDrySince &&
                _kabraOxygenAt >= _kabraWetSince - 350 && _kabraOxygenRemaining >= 0;
            var oxygen = oxygenValid
                ? (int)Math.Clamp(_kabraOxygenRemaining - (now - _kabraOxygenAt), 0, 12000)
                : -1;
            return new KabraServerSnapshot(
                staminaValid ? _kabraStamina : -1,
                staminaValid ? _kabraMaxStamina : -1,
                _kabraRunAccepted > 0 && _kabraRunRequested,
                _kabraStaminaBlocked || staminaValid && _kabraStamina == 0,
                survivalValid ? _kabraHunger : -1,
                survivalValid ? _kabraThirst : -1,
                survivalValid ? _kabraBleeding : null,
                survivalValid ? _kabraCharges : -1,
                sleepValid ? _kabraSleepMode : -1,
                sleepValid ? _kabraEnergy : -1,
                sleepValid ? _kabraSleepProgress : -1,
                now < _kabraIllUntil,
                oxygen,
                survivalValid ? now - _kabraSurvivalAt : -1);
        }
    }
    private static string KabraStatusDescriptionFor(string name)
    {
        var s = KabraGetSnapshot();
        return name switch
        {
            "Hambre" => s.Hunger >= 0
                ? $"Hambre actual: {s.Hunger}%\nDatos recibidos del servidor Kabra. Comé para recuperar."
                : "Esperando el estado real de hambre del servidor.",
            "Sed" => s.Thirst >= 0
                ? $"Hidratación actual: {s.Thirst}%\nDatos recibidos del servidor Kabra. Bebé para recuperar."
                : "Esperando el estado real de sed del servidor.",
            "Hemorragia" => s.Bleeding.HasValue
                ? s.Bleeding.Value
                    ? $"Hemorragia activa · Usá un vendaje.\nVendajes informados: {s.BandageCharges}."
                    : "Sin hemorragia según el último informe del servidor."
                : "Esperando el estado real de hemorragia del servidor.",
            "Aguante" => s.MaxStamina > 0
                ? $"Aguante: {s.Stamina} / {s.MaxStamina}\n" +
                    (s.Exhausted ? "Agotado: soltá CORRER y caminá." :
                        s.Running ? "El servidor aceptó la carrera." :
                            "Caminando o descansando.")
                : "Sin datos de aguante todavía. Se está consultando al servidor.",
            "Cansancio" => s.Energy >= 0
                ? $"Reserva de descanso: {s.Energy}%\n" +
                    (s.SleepMode == 4 ? "Necesitás descansar." : "Estado recibido del servidor.")
                : "Esperando datos reales de cansancio.",
            "Sueño" => s.SleepMode >= 0
                ? $"Sueño: {s.SleepMode switch { 1 => "agotado", 2 => "durmiendo en cama", 3 => "descansado", 4 => "cansado", _ => "normal" }}\n" +
                    $"Reserva: {s.Energy}%"
                : "Esperando datos reales del sueño.",
            "Oxígeno" => s.OxygenRemaining >= 0
                ? $"Oxígeno restante: {s.OxygenRemaining} ms de 12000 ms.\nDato original de natación del servidor."
                : "Oxígeno no activo o sin datos del servidor.",
            _ => "Estado del servidor no disponible."
        };
    }

    private static string KabraStatusDescription()
    {
        var s = KabraGetSnapshot();
        string Format(int v, string unit = "%") => v < 0 ? "sin datos" : v + unit;
        return "ESTADOS REALES DE KABRA V2\n\n" +
            $"Aguante: {(s.MaxStamina > 0 ? s.Stamina + " / " + s.MaxStamina : "sin datos")}\n" +
            $"Hambre: {Format(s.Hunger)}\n" +
            $"Sed: {Format(s.Thirst)}\n" +
            $"Hemorragia: {(s.Bleeding.HasValue ? (s.Bleeding.Value ? "SÍ" : "NO") : "sin datos")}\n" +
            $"Cansancio: {Format(s.Energy)}\n" +
            $"Sueño: {(s.SleepMode < 0 ? "sin datos" : s.SleepMode.ToString())}\n" +
            $"Enfermedad: {(s.Ill ? "ACTIVA" : "sin aviso activo")}\n" +
            $"Oxígeno: {(s.OxygenRemaining >= 0 ? s.OxygenRemaining + " ms" : "sin datos")}\n\n" +
            "Todos los valores proceden de mensajes del servidor. Si no hay datos, no se simulan.";
    }

}

