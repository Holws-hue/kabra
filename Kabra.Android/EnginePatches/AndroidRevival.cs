using System;
using System.Collections.Generic;
using System.Linq;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Intersect.Client.Entities;
using Intersect.Client.Framework.Content;
using Intersect.Client.Framework.GenericClasses;
using Intersect.Client.Framework.Graphics;
using Intersect.Client.General;
using Intersect.Client.Maps;
using Intersect.Client.Networking;
using Intersect.Enums;
using Intersect.Network.Packets.Server;

namespace Intersect.Client.Core;

public static partial class AndroidBridge
{
    private const string SoulOrb = "kabra32_esfera_alma.png";
    private const string SoulChannel = "KABRA_SOUL_V33";
    private const string SoulMusic = "kabra36_death";
    private sealed record SoulFlow(Guid Source, Guid Target, long Start, long End, bool Finish);
    private static readonly Dictionary<Guid, SoulFlow> SoulEffects = new();
    private static Player? _soulOwner;
    private static string _soulNonce = "";
    private static string _soulPhase = "";
    private static Guid _soulToken, _soulNearby;
    private static long _soulDeadline, _soulBlackUntil, _soulQueryAt, _soulActionAt, _soulTargetDeadline;
    private static bool _soulHello, _soulTotem, _soulNearbyBusy, _soulControlsBlocked;
    private static bool _soulMusicPlaying, _soulMusicInternal;
    private static string _soulReturnMusic = "";
    private static bool _soulReturnLoop = true;
    private static FrameLayout? _soulOverlay;
    private static View? _soulShade;
    private static LinearLayout? _soulPanel;
    private static TextView? _soulText;
    private static ProgressBar? _soulProgress;
    private static global::Android.Widget.Button? _soulAction, _soulTotemButton;
    private static string _soulActionName = "";
    private static Guid _soulActionId;

    internal static bool KabraReceiveSoulNotice(ChatMsgPacket packet)
    {
        if (packet.Type != ChatMessageType.Notice || packet.Target != SoulChannel ||
            packet.Message?.StartsWith("@k33:", StringComparison.Ordinal) != true) return false;
        if (packet.Message.Length <= 250)
        {
            var fields = packet.Message.Split(':');
            GameInputQueue.Enqueue(() => AcceptSoulNotice(fields));
        }
        return true;
    }

    private static void AcceptSoulNotice(string[] fields)
    {
        if (fields.Length < 5 || !_soulHello || _soulOwner == null ||
            !ReferenceEquals(Globals.Me, _soulOwner) || fields[1] != _soulNonce ||
            !Guid.TryParseExact(fields[2], "N", out var owner) || owner != _soulOwner.Id) return;
        var now = Environment.TickCount64;
        switch (fields[3])
        {
            case "down":
            case "being":
                if (fields.Length != 6 || !Guid.TryParseExact(fields[4], "N", out var token) ||
                    token == Guid.Empty || !int.TryParse(fields[5], out var remaining)) return;
                if (_soulToken != token)
                {
                    _soulTotem = false;
                    _soulActionAt = 0;
                }
                _soulToken = token;
                _soulPhase = fields[3];
                _soulDeadline = now + Math.Clamp(remaining, 0, _soulPhase == "down" ? 60000 : 10000);
                break;
            case "totem":
                if (fields.Length == 6 && Guid.TryParseExact(fields[4], "N", out var totemToken)
                    && totemToken == _soulToken)
                    _soulTotem = fields[5] == "1";
                break;
            case "inspect":
            case "busy":
                if (fields.Length == 6 && Guid.TryParseExact(fields[4], "N", out var target) &&
                    target == _soulNearby && int.TryParse(fields[5], out var time))
                {
                    _soulTargetDeadline = now + Math.Clamp(time, 0, 60000);
                    _soulNearbyBusy = fields[3] == "busy";
                }
                break;
            case "raising":
                if (!int.TryParse(fields[4], out var cast)) return;
                _soulPhase = "raising";
                _soulDeadline = now + Math.Clamp(cast, 0, 10000);
                break;
            case "fxstart":
            case "fxdone":
            case "fxstop":
                if (fields.Length != 7 || !Guid.TryParseExact(fields[4], "N", out var source) ||
                    !Guid.TryParseExact(fields[5], "N", out var destination) ||
                    !int.TryParse(fields[6], out var duration)) return;
                if (fields[3] == "fxstop") SoulEffects.Remove(source);
                else SoulEffects[source] = new(source, destination, now, now + Math.Clamp(duration, 0, 10000), fields[3] == "fxdone");
                break;
            case "end":
                if (_soulToken != Guid.Empty && (_soulPhase is "down" or "being"))
                    _soulBlackUntil = now + 1000;
                goto case "ready";
            case "ready":
            case "saved":
                _soulPhase = "";
                _soulToken = Guid.Empty;
                _soulTotem = false;
                _soulActionAt = 0;
                break;
            case "fail":
                _soulActionAt = 0;
                if (_soulPhase == "raising") _soulPhase = "";
                break;
        }
    }

    private static void ResetSoul(Player? player)
    {
        _soulOwner = player;
        _soulNonce = player == null ? "" : Guid.NewGuid().ToString("N");
        _soulHello = _soulTotem = _soulNearbyBusy = false;
        _soulPhase = "";
        _soulToken = _soulNearby = Guid.Empty;
        _soulDeadline = _soulBlackUntil = _soulQueryAt = _soulActionAt = _soulTargetDeadline = 0;
        SoulEffects.Clear();
    }

    private static bool IsSoulOrb(Entity? entity) => entity is Player &&
        string.Equals(entity.Sprite, SoulOrb, StringComparison.Ordinal);

    private static bool LocalSoulDown() => _soulPhase is "down" or "being" || IsSoulOrb(Globals.Me);

    public static bool KabraSoulBlocksInput() => LocalSoulDown() || _soulPhase == "raising";

    private static bool SendSoul(string action, Guid target)
    {
        if (_soulOwner == null || target == Guid.Empty || Globals.ConnectionLost) return false;
        try
        {
            PacketSender.SendChatMsg($"@k33:{action}:{_soulNonce}:{target:N}", byte.MaxValue);
            return true;
        }
        catch (Exception ex)
        {
            Report("ANDROID_SOUL_SEND_FAILED: " + ex.GetType().Name);
            return false;
        }
    }

    private static bool CanReachSoul(Player me, Player other) =>
        !other.IsDisposed && !other.IsHidden && other.Id != me.Id && other.MapId == me.MapId &&
        other.Z == me.Z && Math.Max(Math.Abs(other.X - me.X), Math.Abs(other.Y - me.Y)) <= 2 &&
        IsSoulOrb(other);

    private static void TickSoul(bool inGame)
    {
        var me = inGame && !Globals.ConnectionLost ? Globals.Me : null;
        if (me?.IsDisposed == true) me = null;
        if (!ReferenceEquals(me, _soulOwner)) ResetSoul(me);
        var now = Environment.TickCount64;
        if (me != null && !_soulHello && now >= _soulQueryAt && MapInstance.TryGet(me.MapId, out _))
        {
            _soulQueryAt = now + 1500;
            _soulHello = SendSoul("hi", me.Id);
        }
        var blocked = me != null && KabraSoulBlocksInput();
        if (blocked && !_soulControlsBlocked)
        {
            _mobileJoystick?.ResetDirection();
            global::Intersect.Client.MonoGame.Input.AndroidTouchInput.ReleaseAll();
            KabraSetRunPressed(false);
        }
        _soulControlsBlocked = blocked;
        SyncSoulMusic(me != null && LocalSoulDown() && now >= _soulBlackUntil);
        string title = "", action = "";
        Guid id = Guid.Empty;
        var remaining = 0L;
        var maximum = 60000;
        var black = me != null && now < _soulBlackUntil;
        var canTotem = me != null && (_soulPhase is "down" or "being") && _soulTotem;
        if (me != null && blocked && !black)
        {
            remaining = Math.Max(0, _soulDeadline - now);
            maximum = _soulPhase is "raising" or "being" ? 10000 : 60000;
            title = _soulPhase switch
            {
                "raising" => "Reviviendo jugador",
                "being" => "Te están reviviendo",
                _ => "Tu alma"
            };
            if (_soulPhase == "down" && _soulToken != Guid.Empty && remaining > 0)
            {
                action = "end";
                id = _soulToken;
            }
        }
        else if (me != null && !black && _soulHello)
        {
            var nearby = Globals.Entities.Values.OfType<Player>().Where(p => CanReachSoul(me, p))
                .OrderBy(p => p.Id == me.TargetId ? -1 : Math.Abs(p.X - me.X) + Math.Abs(p.Y - me.Y))
                .FirstOrDefault();
            if (_soulNearby != (nearby?.Id ?? Guid.Empty))
            {
                _soulNearby = nearby?.Id ?? Guid.Empty;
                _soulNearbyBusy = false;
                _soulTargetDeadline = 0;
            }
            if (nearby != null)
            {
                if (now >= _soulTargetDeadline && now >= _soulQueryAt)
                {
                    _soulQueryAt = now + 1200;
                    SendSoul("inspect", nearby.Id);
                }
                remaining = Math.Max(0, _soulTargetDeadline - now);
                title = _soulNearbyBusy && remaining > 0 ? "Ya lo están reviviendo" : "Alma de " + nearby.Name;
                if (!_soulNearbyBusy || remaining <= 0) { action = "revive"; id = nearby.Id; }
            }
        }
        PaintSoulUi(title, action, id, remaining, maximum, blocked, black, canTotem, now >= _soulActionAt);
    }

    private static void InstallSoulUi(AndroidGameActivity activity, FrameLayout frame)
    {
        var overlay = _soulOverlay = new FrameLayout(activity) { Visibility = ViewStates.Gone };
        _soulShade = new View(activity) { Visibility = ViewStates.Gone };
        overlay.AddView(_soulShade, new FrameLayout.LayoutParams(-1, -1));
        _soulPanel = KabraPanel(activity);
        _soulText = KabraText(activity, "", 15, true);
        _soulText.Gravity = GravityFlags.Center;
        _soulPanel.AddView(_soulText, new LinearLayout.LayoutParams(-1, Dp(activity, 35)));
        _soulProgress = new ProgressBar(activity, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal) { Max = 1000 };
        _soulPanel.AddView(_soulProgress, new LinearLayout.LayoutParams(-1, Dp(activity, 9)));
        var buttons = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        _soulAction = NativeButton(activity, "");
        _soulAction.Click += (_, _) =>
        {
            var action = _soulActionName;
            var id = _soulActionId;
            GameInputQueue.Enqueue(() => UseSoulAction(action, id));
        };
        _soulTotemButton = NativeButton(activity, "Usar tótem");
        _soulTotemButton.Click += (_, _) => GameInputQueue.Enqueue(() => UseSoulAction("totem", _soulToken));
        buttons.AddView(_soulAction, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        buttons.AddView(_soulTotemButton, new LinearLayout.LayoutParams(0, Dp(activity, 42), 1f));
        _soulPanel.AddView(buttons);
        var card = new FrameLayout.LayoutParams(Dp(activity, 258), -2, GravityFlags.Center);
        overlay.AddView(_soulPanel, card);
        frame.AddView(overlay, new FrameLayout.LayoutParams(-1, -1));
    }

    private static void UseSoulAction(string action, Guid id)
    {
        var now = Environment.TickCount64;
        var me = _soulOwner;
        if (me == null || !ReferenceEquals(me, Globals.Me) || now < _soulActionAt ||
            now < _soulBlackUntil || id == Guid.Empty) return;
        var allowed = action switch
        {
            "end" => _soulPhase == "down" && id == _soulToken && now < _soulDeadline,
            "totem" => LocalSoulDown() && id == _soulToken && _soulTotem && now < _soulDeadline,
            "revive" => !KabraSoulBlocksInput() && id == _soulNearby &&
                Globals.Entities.GetValueOrDefault(id) is Player other && CanReachSoul(me, other) &&
                (!_soulNearbyBusy || now >= _soulTargetDeadline),
            _ => false
        };
        if (allowed && SendSoul(action, id)) _soulActionAt = now + 2000;
    }

    private static (string Title, string Action, Guid Id, int Seconds, int Progress, bool Blocked, bool Black, bool Totem, bool Ready) _lastSoulUi;

    private static void PaintSoulUi(string title, string action, Guid id, long remaining,
        int max, bool blocked, bool black, bool totem, bool ready)
    {
        var state = (title, action, id, (int)((remaining + 999) / 1000),
            (int)Math.Clamp(1000 * remaining / max, 0, 1000), blocked, black, totem, ready);
        if (state == _lastSoulUi) return;
        _lastSoulUi = state;
        var activity = _nativeActivity;
        activity?.RunOnUiThread(() =>
        {
            if (_soulOverlay == null || _soulPanel == null || _soulShade == null ||
                _soulText == null || _soulProgress == null || _soulAction == null || _soulTotemButton == null) return;
            _soulOverlay.Visibility = black || title.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
            _soulOverlay.Clickable = black || blocked;
            _soulShade.Visibility = black || blocked ? ViewStates.Visible : ViewStates.Gone;
            _soulShade.SetBackgroundColor(black ? global::Android.Graphics.Color.Black :
                global::Android.Graphics.Color.Argb(80, 24, 27, 39));
            _soulPanel.Visibility = black ? ViewStates.Gone : ViewStates.Visible;
            if (_soulPanel.LayoutParameters is FrameLayout.LayoutParams loc)
            {
                var gravity = GravityFlags.CenterHorizontal | (blocked ? GravityFlags.Top : GravityFlags.Bottom);
                if (loc.Gravity != gravity)
                {
                    loc.Gravity = gravity;
                    loc.TopMargin = blocked ? Dp(activity, 62) : 0;
                    loc.BottomMargin = blocked ? 0 : Dp(activity, 68);
                    _soulPanel.LayoutParameters = loc;
                }
            }
            _soulText.Text = remaining == 0 ? title : $"{title} · {state.Item4} s";
            _soulProgress.Progress = state.Item5;
            _soulActionName = action;
            _soulActionId = id;
            _soulAction.Text = action == "end" ? "Dejarse morir" : "Revivir";
            _soulAction.Visibility = action.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
            _soulAction.Enabled = ready;
            _soulTotemButton.Visibility = totem ? ViewStates.Visible : ViewStates.Gone;
            _soulTotemButton.Enabled = ready;
        });
    }

    public static bool KabraDeferSoulMusic(string? filename, bool loop)
    {
        if (!_soulMusicPlaying || _soulMusicInternal) return false;
        _soulReturnMusic = filename ?? "";
        _soulReturnLoop = loop;
        return true;
    }

    private static void SyncSoulMusic(bool wanted)
    {
        if (_soulMusicPlaying == wanted) return;
        if (wanted && Globals.ContentManager?.GetMusic(SoulMusic) == null) return;
        _soulMusicInternal = true;
        try
        {
            if (wanted)
            {
                (_soulReturnMusic, _soulReturnLoop) = Audio.KabraCurrentMusic();
                Audio.PlayMusic(SoulMusic, loop: true);
            }
            else Audio.PlayMusic(_soulReturnMusic, fadein: 150, loop: _soulReturnLoop);
            _soulMusicPlaying = wanted;
        }
        catch (Exception ex)
        {
            _soulMusicPlaying = wanted;
            Report("ANDROID_SOUL_AUDIO_FAILED: " + ex.GetType().Name);
        }
        finally { _soulMusicInternal = false; }
    }

    public static bool KabraDrawSoulOrb(Entity entity)
    {
        if (!IsSoulOrb(entity) && !(entity == Globals.Me && LocalSoulDown())) return false;
        if (entity == Globals.Me) entity.WorldPos = SoulOrbBounds(entity, 0);
        else DrawSoulOrb(entity);
        return true;
    }

    private static FloatRect SoulOrbBounds(Entity entity, float bob) =>
        new(entity.Origin.X - 26f, entity.Origin.Y - 49f + bob, 52f, 52f);

    private static void DrawSoulOrb(Entity entity)
    {
        var texture = Globals.ContentManager?.GetTexture(TextureType.Entity, SoulOrb);
        var seconds = (Environment.TickCount64 % 800000) / 1000d;
        var rect = SoulOrbBounds(entity, (float)(Math.Sin(seconds * 4) * 4));
        entity.WorldPos = rect;
        if (texture == null) return;
        int frames = Math.Max(1, Math.Min(8, texture.Width / 48));
        Graphics.DrawGameTexture(texture, new FloatRect((int)(seconds * 11) % frames * 48, 0,
            Math.Min(texture.Width, 48), Math.Min(texture.Height, 48)), rect, global::Intersect.Color.White);
    }

    public static void KabraDrawSoulEffects()
    {
        var me = Globals.Me;
        if (me == null) return;
        if (LocalSoulDown() && !me.IsHidden && MapInstance.TryGet(me.MapId, out _)) DrawSoulOrb(me);
        var now = Environment.TickCount64;
        foreach (var fx in SoulEffects.Values.ToArray())
        {
            if (now >= fx.End) { SoulEffects.Remove(fx.Source); continue; }
            var target = fx.Target == me.Id ? me : Globals.Entities.GetValueOrDefault(fx.Target);
            if (target == null || target.MapId != me.MapId || target.Z != me.Z || target.IsHidden) continue;
            var age = (now - fx.Start) / 1000f;
            if (fx.Finish) DrawSoulBloom(target, age);
            else
            {
                var source = fx.Source == me.Id ? me : Globals.Entities.GetValueOrDefault(fx.Source);
                if (source != null && source.MapId == me.MapId && source.Z == me.Z && !source.IsHidden)
                    DrawSoulFlow(source, target, age);
            }
        }
    }
	private static void Spark(string file, float x, float y, float size, int alpha)
	{
		GameTexture gameTexture = Globals.ContentManager?.GetTexture(TextureType.Entity, file);
		if (gameTexture != null && alpha > 0)
		{
			Graphics.DrawGameTexture(gameTexture, new FloatRect(0f, 0f, gameTexture.Width, gameTexture.Height), new FloatRect(x - size / 2f, y - size / 2f, size, size), new global::Intersect.Color(Math.Min(255, alpha), 255, 255, 255));
		}
	}

	private static void DrawSoulFlow(Entity actor, Entity target, float age)
	{
		Pointf origin = actor.Origin;
		Pointf origin2 = target.Origin;
		Spark("kabra33_cast_ring.png", origin.X, origin.Y - 6f, 38f + 4f * MathF.Sin(age * 8f), 180);
		for (int i = 0; i < 5; i++)
		{
			float num = (age * 0.93f + (float)i * 0.2f) % 1f;
			float x = origin.X + (origin2.X - origin.X) * num + MathF.Sin((float)i * 2.7f + age * 5f) * 5f;
			float y = origin.Y + (origin2.Y - origin.Y) * num - 24f - MathF.Sin(num * (float)Math.PI) * 29f;
			Spark("kabra33_stream.png", x, y, 12f + 5f * MathF.Sin(num * (float)Math.PI), 130 + (int)(110f * MathF.Sin(num * (float)Math.PI)));
		}
	}

	private static void DrawSoulBloom(Entity target, float age)
	{
		Pointf origin = target.Origin;
		float num = Math.Clamp(age / 1.6f, 0f, 1f);
		Spark("kabra33_rise.png", origin.X, origin.Y - 22f - 12f * num, 44f + num * 36f, (int)(240f * (1f - num)));
		Spark("kabra33_cast_ring.png", origin.X, origin.Y - 5f, 42f + 68f * num, (int)(225f * (1f - num)));
		for (int i = 0; i < 7; i++)
		{
			float x = (float)i * ((float)Math.PI * 2f) / 7f + num * 0.8f;
			Spark("kabra33_stream.png", origin.X + MathF.Cos(x) * (12f + 36f * num), origin.Y - 19f + MathF.Sin(x) * (9f + 22f * num) - 20f * num, 10f, (int)(210f * (1f - num)));
		}
	}

}
