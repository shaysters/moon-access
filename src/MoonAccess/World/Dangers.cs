using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Warnings for the scenes with enemies and traps: the long school hallway
/// (main game, maps 62, 63 and 129) and Neil's arcade game (Minisode 1).
///
/// What hurts is read from the events themselves. A page is a danger when
/// touching it sets one of the "hit" variables (map 129: "player got hit by
/// zombieva ", "roller hit"; map 62: "horse hit"), runs Minisode 1's common
/// event 7 ("Get Hit"), or throws the player back (the sprung spikes and the
/// things thrown on map 63).
///
/// Sound: each danger nearby pulses. Left and right are the ear, higher means
/// above and lower means below, and it pulses faster and louder the closer it
/// is. Speech names it once when it comes near. In the hallway where the
/// player can shoot (map 129; W, A, S and D are the game's right stick), the
/// key is spoken as soon as an enemy is in a straight line.
/// </summary>
internal static class Dangers
{
    private sealed class Danger
    {
        internal TileEventBehaviour Ev = null!;
        internal string Name = "";
        internal bool Still;               // sprung spikes: they do not move
        internal Vector2Int At;
        internal float MovedAt = -10f, NextPulse, SaidAt = -100f, AimedAt = -100f;
        // Where it went and when, in game time; and the round it repeats, once that is certain.
        internal readonly List<(Vector2Int tile, float at)> Trail = new();
        internal float Period, LongestStop;
        internal int Round;                // visits in one round
        internal readonly Patrol Patrol = new();
        internal bool Routed;              // the game's own route is known, nothing to learn
    }

    private const int Rate = 44100, Range = 9;
    private static readonly GameVar CanShoot = new("canshoot(auto)"), Health = new("health"), Dead = new("ded"), Playing = new("Started"), PlayingNow = new("MINIGAME: ON atm");
    private static readonly GameVar[] Hits = { new("player got hit by zombieva "), new("roller hit"), new("horse hit") };
    private static readonly string[] HitWords = { K("Hit by a zombie, pushed back."), K("Hit by a rolling ball, pushed back."), K("Hit by a horse.") };

    private static readonly Dictionary<int, Danger> _all = new();
    private static readonly bool[] _wasHit = new bool[3];
    private static int _map = -1, _health = -1, _voice;
    private static float _nextLook, _nextSpeech;
    private static bool _explained;
    private static AudioSource[]? _voices;
    private static AudioClip? _pulse;

    private static bool Minisode1 => Application.productName.EndsWith("Minisode 1");
    private static bool Here(int map) => Minisode1 ? map is 18 or >= 23 and <= 27 or 30 or 34 : Application.productName == "To the Moon" && map is 62 or 63 or 129;

    /// <summary>The player is in Neil's arcade game.</summary>
    internal static bool Arcade => Minisode1 && _map >= 0;

    /// <summary>Enemies are about: the setting for a slower game applies.</summary>
    internal static bool Action => _map >= 0;

    /// <summary>Where to shoot now, or Undefined (read by the test).</summary>
    internal static RPGDir4 Aim { get; private set; } = RPGDir4.Undefined;
    internal static int HitCount { get; private set; }

    /// <summary>Sprung spikes lie on this tile.</summary>
    internal static List<Vector2Int> AllSpikes() => _all.Values.Where(d => d.Still).Select(d => d.At).ToList();
    internal static bool Spikes(Vector2Int tile) => _all.Values.Any(d => d.Still && d.At == tile);

    /// <summary>
    /// In the hallway with the plants a zombie is no wall until it is next to the player: it walks on, or gets shot. Two of them side by
    /// side ten squares away left the guide with "No way", and the player standing there until they came (the 2011
    /// game's runs of 2026-12-24; the same rule here).
    /// </summary>
    internal static bool ShotAway(Vector2Int tile) => ShootingOn && MapModel.PlayerTile is { } me && Distance(tile - me) > 1
        && _all.Values.Any(d => d.Name == K("Zombie") && d.Ev.mapTransform.mapPosition == tile);

    // Where the player can shoot, a zombie is not waited for like an enemy on its round: it comes to the player and gets
    // shot. "Wait." and "1 down, then right." cut off "Shoot right, D." there (map 129, 90,11, 2026-12-24).
    private static bool Shootable(Danger d) => d.Name == "Zombie" && ShootingOn;

    /// <summary>
    /// A zombie stands straight ahead on the way. Walking on towards it left no time to shoot: the two meet at three times
    /// the speed (map 129, 116,11, 2026-12-24). Only for one straight ahead: those shot come back for ever, so whoever
    /// waited for the ones beside the way was swarmed (83 shot and 5 hits on one stretch, the same day).
    /// </summary>
    /// <param name="leg">How many steps the way goes on in this direction.</param>
    internal static bool ToShoot(RPGDir4 dir, int leg) => ShootingOn && MapModel.PlayerTile is { } me
        && _all.Values.Any(d => d.Ev != null && Shootable(d) && Ahead(d.At - me, dir) is var n && n >= 1 && n <= Mathf.Min(Range, leg + 2));

    // A shot zombie lies where it was hit, can be walked through, flashes, and stands up again on the same square: the waits
    // of 2, 50 and 30 frames in the 2011 game's common event 92, at 20 a second. A sighted player sees it lying there;
    // the guide led straight onto one that got up (map 129, 82,11, 2026-12-24).
    private const float DownFor = 4.1f;
    private static readonly Dictionary<int, (TileEventBehaviour ev, float fell, GameVariable? own)> _down = new();

    // Up to seven zombies come to one place, each gets up after 4 seconds, and nobody shoots faster than about once a
    // second: whoever stood there for ten seconds was swarmed, however well they shot (map 129, 77 to 87, 8 tries on
    // 2026-12-24). So once that shows, the ones shot stay down until the player is past, as with the olives of Minisode 1.
    private static bool _keepDown, _toldKeep;
    private static readonly HashSet<int> _kept = new();
    internal static int Kept; // for the tests

    /// <summary>More get up than the player can shoot: they stood there for long, or were hit.</summary>
    internal static void TooMany()
    {
        if (_keepDown || !ShootingOn || !ModSettings.HoldShots) return;
        _keepDown = true;
        Plugin.Log.LogInfo("[Dangers] too many zombies: those shot stay down.");
        if (_toldKeep) return;
        _toldKeep = true;
        string text = T("The zombies get up faster than you can shoot. The mod keeps the ones you shoot down until you are past.");
        SpeechRouter.Speak(text, interrupt: false);
        LetSpeak(text);
    }

    private static bool Keeps(TileEventBehaviour ev) => _keepDown && ModSettings.HoldShots && ShootingOn && _down.ContainsKey(ev.eventId)
        && MapModel.PlayerTile is { } me && Distance(ev.mapTransform.mapPosition - me) <= 12;

    // A shot zombie's own script ends by clearing its self switch A, and it is up again. Several commands can do that, so the
    // switch itself is guarded (GameVariable.SetBoolValue; A is number 1, TileEventBehaviour.cs:592). The script would then
    // start over with its fire sound, so it is kept from starting (RPGCutsceneTrigger.RunUpdate) until the player is past;
    // then it runs once more, flashing, and the zombie gets up.
    public static bool GettingUp(GameVariable __instance, bool value)
    {
        if (value || _down.Count == 0 || !ShootingOn) return true;
        foreach (var z in _down.Values)
        {
            if (z.ev == null || !ReferenceEquals(z.own, __instance)) continue;
            if (TestMode.On && _asked < 3) { _asked++; Plugin.Log.LogInfo($"[Dangers] zombie {z.ev.eventId} is told to get up; kept down: {Keeps(z.ev)}. {new System.Diagnostics.StackTrace()}"); }
            if (!Keeps(z.ev)) return true;
            if (_kept.Add(z.ev.eventId)) Kept++;
            return false;
        }
        return true;
    }
    private static int _asked;

    public static bool LyingOn(RPGCutsceneTrigger __instance, ref bool __result)
    {
        if (_kept.Count == 0 || __instance.GetComponent<TileEventBehaviour>() is not { } ev || !_kept.Contains(ev.eventId)) return true;
        if (!Keeps(ev)) { _kept.Remove(ev.eventId); if (_down.ContainsKey(ev.eventId)) _down[ev.eventId] = (ev, Time.time, _down[ev.eventId].own); return true; }
        __result = false;
        return false;
    }

    /// <summary>A shot zombie on the way gets up before the player is past it.</summary>
    internal static bool GetsUp(List<Step> path, float stepTime)
    {
        if (_down.Count == 0 || !ShootingOn || (_keepDown && ModSettings.HoldShots)) return false;
        // It still ends the step it was shot in, and its first step after getting up can go to the row beside: so where it
        // lies now, and the squares around that (87,12 beside one that fell on 87,11, 2026-12-24).
        foreach (var z in _down.Values)
        {
            if (z.ev == null) continue;
            var at = z.ev.mapTransform.mapPosition;
            for (int i = Mathf.Min(path.Count, 9) - 1; i >= 0; i--)
                if (Distance(at - path[i].To) <= 1) { if (Time.time + (i + 2f) * stepTime + 0.2f > z.fell + DownFor) return true; break; }
        }
        return false;
    }

    /// <summary>How far straight ahead in a direction, or 0.</summary>
    private static int Ahead(Vector2Int off, RPGDir4 dir) =>
        off != Vector2Int.zero && (off.x == 0 || off.y == 0) && MapModel.DirOf(new Vector2Int(Math.Sign(off.x), Math.Sign(off.y))) == dir ? Distance(off) : 0;

    /// <summary>An enemy that walks a round.</summary>
    internal static bool Walks(TileEventBehaviour ev) => _all.TryGetValue(ev.eventId, out var d) && d.Ev == ev && !d.Still && (d.Routed || d.Trail.Count > 1);

    internal static void Tick()
    {
        var map = MapModel.Map;
        if (map == null || !Here(map.mapId)) { _map = -1; if (_all.Count > 0) _all.Clear(); Aim = RPGDir4.Undefined; _health = -1; SpeechRouter.Quiet(); return; }
        try { Watch(map); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Dangers] {ex}"); }
    }

    // The events of a level come up one after another in its first moments. The guide said "Go" before it knew the
    // zombie at the entrance (Minisode 1 map 24, 2,12, on 2026-12-23).
    private static float _here = -1f;
    private static int _known;
    /// <summary>All enemies of this level have been found, and seen to move.</summary>
    internal static bool Settled => _map < 0 || (_here >= 0f && Time.time - _here > 0.5f);

    private static float _letSpeak, _nearAt;
    private static int _explainedTimes;

    /// <summary>
    /// Something the player needs to hear to the end, such as what to do with
    /// a memento. Enemies further than three steps away wait for it; near ones
    /// do not, and the buzzing goes on.
    /// </summary>
    /// <param name="keep">What of it the player cannot do without: when a near enemy cuts it off, it follows the enemy's name.
    /// "Arrived at Gap to jump over. Walk down into it." was lost to "Zombie, 3 down." (Minisode 1 map 23, 2026-12-25).</param>
    /// <param name="later">Cut off by the guide between enemies, it is read once they are gone (PutOff).</param>
    internal static void LetSpeak(string text, string keep = "", bool later = false)
    {
        _keepLater = later;
        _letSpeak = Mathf.Max(_letSpeak, Time.realtimeSinceStartup + Seconds(text));
        _keep = keep; _keepAt = MapModel.PlayerTile;
    }

    private static bool _keepLater;
    /// <summary>"Go left" is about to cut off what to do with a memento.</summary>
    internal static void PutOff()
    {
        if (_keepLater && _keep.Length > 0 && Time.realtimeSinceStartup < _letSpeak - 0.5f) SpeechRouter.Later(_keep);
        _keep = "";
    }

    private static string _keep = "";
    private static Vector2Int? _keepAt;

    /// <summary>What an enemy's name cuts off right now and the player still needs, on the same square and with no new way begun.</summary>
    private static string Unheard()
    {
        string text = _keep; _keep = "";
        return text.Length > 0 && Time.realtimeSinceStartup < _letSpeak - 0.5f && !Guide.On && _keepAt == MapModel.PlayerTile ? text : "";
    }

    private static void Watch(MapHandler map)
    {
        float now = Time.realtimeSinceStartup;
        if (map.mapId != _map) { _map = map.mapId; _heldEvent = -1; _through = false; _all.Clear(); _down.Clear(); _kept.Clear(); _keepDown = false; _nextLook = 0f; _here = -1f; _known = 0; }
        Injuries();
        Throwers.Tick();
        if (now >= _nextLook)
        {
            _nextLook = now + (ShootingOn ? 0.1f : Settled ? 0.25f : 0.05f);
            Look(map);
            if (_all.Count != _known || (_here < 0f && MapWatcher.PlayerHasControl())) { _known = _all.Count; if (!Settled) _here = Time.time; }
        }
        foreach (var d in _all.Values)
        {
            if (d.Ev == null) continue;
            var at = d.Ev.mapTransform.mapPosition;
            d.Routed = !d.Still && d.Patrol.Read(d.Ev, at);
            if (at != d.At) { d.At = at; d.MovedAt = now; Learn(d, at); }
            else if (d.Period > 0f && Time.time - d.Trail[d.Trail.Count - 1].at > d.LongestStop + 0.5f) Forget(d);
        }
        Aim = RPGDir4.Undefined;
        if (ModSettings.Open) return; // everything stands still, and the settings are being read
        if (MapModel.PlayerTile is not { } me || !MapWatcher.PlayerHasControl()) return;

        var near = _all.Values.Where(d => d.Ev != null && Near(d, me, now))
            .OrderBy(d => Distance(d.At - me)).ToList();
        Shooting(near, me, now);
        foreach (var d in near.Take(4))
        {
            var off = d.At - me;
            int dist = Distance(off);
            if (ModSettings.Dangers && now >= d.NextPulse)
            {
                d.NextPulse = now + Mathf.Clamp(0.12f + dist * 0.07f, 0.15f, 0.8f);
                Pulse(off, dist, d.Still);
            }
        }
        if (near.Count > 0) _nearAt = now; else if (now - _nearAt > 1.5f && !Guide.Timing) SpeechRouter.Quiet();
        // Name what has just come near, nearest first, never faster than it can be heard.
        if (now < _nextSpeech || Guide.Timing) return;
        var news = near.FirstOrDefault(d => now - d.SaidAt > (d.Still ? 1000f : 12f) && (now >= _letSpeak || Distance(d.At - me) <= 3));
        if (news == null) return;
        news.SaidAt = now; _nextSpeech = now + 1.2f;
        string text = $"{T(news.Name)}, {(news.At == me ? T("right on you") : Scanner.Offset(me, news.At))}.";
        if (!_explained)
        {
            _explained = true;
            text += T(" A buzzing sound marks each danger: left or right ear, high is above you, low is below, faster is closer.");
            _nextSpeech = now + 8f;
            SpeechRouter.Warn(text);
            if (++_explainedTimes < 4) SpeechRouter.Explains(text, () => _explained = false);
            return;
        }
        SpeechRouter.Warn(text, Unheard());
    }

    // ---- Patrols ----

    // Enemies walk fixed rounds and pass through the player, so nothing changes
    // their timing. One hurts only on a tile it shares with the player
    // (CharacterController.CheckForOverlappingEventTouch and
    // PlayerController.TriggerCutscenesForMapPosition compare mapPosition,
    // which is the next tile from the moment a step begins). After it has made
    // the same round twice in the same time, where it will be is known.
    // That is only needed where the game's own route cannot be read (Patrol).

    private static void Learn(Danger d, Vector2Int at)
    {
        var trail = d.Trail;
        trail.Add((at, Time.time));
        if (trail.Count > 160) trail.RemoveRange(0, 40);
        int last = trail.Count - 1;
        for (int k = 2; 2 * k <= last; k++)
        {
            if (trail[last].tile != trail[last - k].tile) continue;
            float period = trail[last].at - trail[last - k].at;
            bool same = true;
            for (int i = 0; same && i <= k; i++)
                same = trail[last - i].tile == trail[last - i - k].tile && Mathf.Abs(trail[last - i].at - trail[last - i - k].at - period) < 0.25f + 0.06f * period; // the same tiles twice over is the proof
            if (!same) continue;
            d.Period = period; d.Round = k; d.LongestStop = 0f;
            for (int i = 0; i < k; i++) d.LongestStop = Mathf.Max(d.LongestStop, trail[last - i].at - trail[last - i - 1].at);
            return;
        }
        d.Period = 0f;
    }

    private static void Forget(Danger d) { d.Period = 0f; d.Trail.Clear(); }

    /// <summary>It walks, but its round is not known (yet).</summary>
    private static bool Learning(Danger d) => !d.Still && d.Period <= 0f && d.Trail.Count > 0 && Time.realtimeSinceStartup - d.MovedAt < 3f;

    // ---- Let through ----

    // The gap the guide had counted on can close in the last moment, and then no square near may stay free for long: sent on
    // from one to the next, the player stood in the olives' way with nothing to hear that would have helped, and lost all
    // four hearts (Minisode 1 map 24, 32,14 and 33,17, 2026-12-26). It was the guide that led them there, so then no enemy
    // touches them until they stand on a safe square again.
    private static bool _through;
    private static (int frame, Vector2Int tile) _throughSeen;
    /// <summary>For the tests: how often it came to that.</summary>
    internal static int LetThroughs { get; private set; }

    /// <summary>No enemy touches the player: until they stand on a square none of them comes to.</summary>
    internal static bool Through
    {
        get
        {
            if (!_through) return false;
            if (!Arcade || MapModel.PlayerTile is not { } me) return _through = false;
            if (_throughSeen == (Time.frameCount, me)) return true;
            _throughSeen = (Time.frameCount, me);
            return _through = OnRound(me);
        }
    }

    internal static bool LetThrough()
    {
        if (!Arcade || !ModSettings.HoldShots) return false;
        _through = true; _throughSeen = default; LetThroughs++;
        return Through;
    }

    /// <summary>What an enemy does to whoever it touches (RPGCutsceneTrigger.TriggerCutscene).</summary>
    public static bool Touching(RPGCutsceneTrigger __instance) =>
        !_through || __instance.GetComponent<TileEventBehaviour>() is not { } ev || !_all.TryGetValue(ev.eventId, out var d) || d.Ev != ev || !Through;

    /// <summary>An enemy's round leads over this tile, and it hurts there.</summary>
    internal static bool InLane(Vector2Int tile) => !Through && OnRound(tile);

    private static bool OnRound(Vector2Int tile)
    {
        foreach (var d in _all.Values)
        {
            if (Shootable(d) || Throwers.Thing(d.Ev)) continue;
            if (d.Routed) { if (d.Patrol.Lane(tile)) return true; continue; }
            int n = d.Period > 0f ? d.Round : Learning(d) ? d.Trail.Count : 0;
            for (int i = 1; i <= n; i++) if (d.Trail[d.Trail.Count - i].tile == tile) return true;
        }
        return false;
    }

    /// <summary>Where every enemy is over the next seconds, as far as that is known.</summary>
    internal static Traffic Traffic()
    {
        var plan = new Traffic();
        if (Through) return plan;
        float now = Time.time;
        foreach (var d in _all.Values)
        {
            if (d.Still || Throwers.Thing(d.Ev)) continue;
            if (Shootable(d))
            {
                // Not waited for, but nobody runs from a rolling ball into one (map 129, 107,12, 2026-12-24).
                // Where it goes next is chance; around where it is now it will be for a while.
                if (d.Ev == null) continue;
                foreach (var v in MapModel.Dirs.Select(x => MapModel.Step(d.At, x)).Append(d.At)) plan.Add(v, 0f, now + 5f);
                continue;
            }
            if (d.Routed) { d.Patrol.Enter(plan); continue; }
            if (d.Period > 0f)
            {
                int last = d.Trail.Count - 1;
                for (int i = 1; i <= d.Round; i++)
                {
                    float a = d.Trail[last - i].at, b = d.Trail[last - i + 1].at;
                    for (float m = Mathf.Max(0f, Mathf.Ceil((now - b) / d.Period)); a + m * d.Period < plan.Until; m++) plan.Add(d.Trail[last - i].tile, a + m * d.Period, b + m * d.Period);
                }
                continue;
            }
            // Its round is not known yet: every tile it was seen on counts as taken.
            if (Learning(d)) foreach (var tile in d.Trail.Select(v => v.tile).Distinct()) plan.Add(tile, 0f, float.MaxValue);
        }
        return plan;
    }

    /// <summary>For the test: the last tiles of every enemy near a tile, with the game time it came there.</summary>
    internal static string Near(Vector2Int tile) => string.Join("; ", _all.Values.Where(d => !d.Still && Distance(d.At - tile) <= 5 && d.Trail.Count > 0)
        .Select(d => $"{d.Ev.eventId} {(d.Routed ? "routed" : $"period {d.Period:F2}")}: {string.Join(" ", d.Trail.Skip(Math.Max(0, d.Trail.Count - 12)).Select(v => $"{v.tile.x},{v.tile.y}@{v.at:F2}"))}"));

    /// <summary>For the test: what is known about the enemies' rounds.</summary>
    internal static string Rounds() => string.Join("; ", _all.Values.Where(d => !d.Still && d.Trail.Count > 0).Select(d => $"{d.Ev.eventId} {(d.Routed ? $"routed, {d.Patrol.Right} right {d.Patrol.Wrong} wrong, worst {d.Patrol.Worst:F2} s" : d.Period > 0f ? $"{d.Round} steps in {d.Period:F2} s" : "no round")}"));

    // ---- Holding back a shot ----

    // Some shots leave no way through at all. On the way back from the heart of Minisode 1 map 24 the olives come
    // every 1.4 s and fly to 49,13 (at 60 frames a second and more), where the six steps out take 1.2 s and only 0.8 s
    // are free: nobody gets by unhurt. Then the guide has the next shots stay away. A thrower is an event that puts the
    // shot in place and sends it off, over and over (event 31 there; SetEventLocationCommand.OnCommandStart and
    // SetMoveRouteCommand.StartMoveRoute). Both are left out for that one launch; the thrower's waits go on.
    private static int _heldEvent = -1;
    /// <summary>For the tests: how many shots were held back.</summary>
    internal static int HeldShots { get; private set; }

    /// <summary>The next shots over any of these tiles stay away. False when none of them is on a shot's way.</summary>
    internal static bool Hold(IEnumerable<Vector2Int> tiles, int shots)
    {
        bool any = false;
        var way = tiles.ToList();
        foreach (var d in _all.Values) if (d.Routed && way.Any(d.Patrol.Lane)) any |= d.Patrol.Hold(shots);
        return any;
    }

    internal static void Attach(Harmony harmony)
    {
        var put = AccessTools.Method(typeof(SetEventLocationCommand), "OnCommandStart");
        var send = AccessTools.Method(typeof(SetMoveRouteCommand), "StartMoveRoute");
        if (put == null || send == null) { Plugin.Log.LogError("[Dangers] The commands that launch a shot were not found; none can be held back."); return; }
        harmony.Patch(put, prefix: new HarmonyMethod(typeof(Dangers), nameof(Putting)));
        harmony.Patch(send, prefix: new HarmonyMethod(typeof(Dangers), nameof(Sending)));
        var set = AccessTools.Method(typeof(GameVariable), "SetBoolValue");
        var run = AccessTools.Method(typeof(RPGCutsceneTrigger), "RunUpdate");
        var touch = AccessTools.Method(typeof(RPGCutsceneTrigger), "TriggerCutscene");
        if (touch == null) Plugin.Log.LogError("[Dangers] What an enemy's touch sets off was not found; nobody can be let through.");
        else harmony.Patch(touch, prefix: new HarmonyMethod(typeof(Dangers), nameof(Touching)));
        if (set == null || run == null) { Plugin.Log.LogError("[Dangers] What gets a zombie up was not found; none can be kept down."); return; }
        harmony.Patch(set, prefix: new HarmonyMethod(typeof(Dangers), nameof(GettingUp)));
        harmony.Patch(run, prefix: new HarmonyMethod(typeof(Dangers), nameof(LyingOn)));
    }

    public static bool Putting(SetEventLocationCommand __instance)
    {
        if (!Arcade || __instance.locationDesignation != SetEventLocationCommand.LocationDesignation.DirectDesignation) return true;
        if (!_all.TryGetValue(__instance.eventId, out var d) || !d.Patrol.HeldBack(__instance.pos)) return true;
        _heldEvent = __instance.eventId; HeldShots++;
        if (TestMode.On) Plugin.Log.LogInfo($"[Dangers] shot {_heldEvent} held back at {Time.time:F2}.");
        return false;
    }

    public static bool Sending(SetMoveRouteCommand __instance, CutsceneContext context, ref int __result)
    {
        if (__instance.moveRoute.targetEventType == TargetEventType.Player) ThrownBack(__instance, context);
        if (_heldEvent < 0 || !Arcade || __instance.moveRoute.targetEventType != TargetEventType.Other || __instance.moveRoute.targetEvent != _heldEvent) return true;
        _heldEvent = -1; __result = -1;
        return false;
    }

    /// <summary>A globe, a computer or spikes throw the player back: no variable tells of that, and nothing was said (map 63, 2026-12-26).</summary>
    private static void ThrownBack(SetMoveRouteCommand command, CutsceneContext context)
    {
        try
        {
            if (Minisode1 || _map != 63 || context.cutsceneParser.GetComponent<TileEventBehaviour>() is not { } by || !_all.TryGetValue(by.eventId, out var d)) return;
            if (!command.moveRoute.moveRouteData.Any(m => m.commandType is MoveRouteCommandType.OneStepBackward or MoveRouteCommandType.Jump)) return;
            HitCount++;
            SpeechRouter.Speak(d.Still ? T("Hit by spikes, thrown back.") : by.eventId == 13 ? T("Hit by a flying globe, pushed back.") : T("Hit by a flying computer, pushed back."));
            _nextSpeech = Time.realtimeSinceStartup + 1f;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Dangers] {ex}"); }
    }

    private static int Distance(Vector2Int v) => Mathf.Abs(v.x) + Mathf.Abs(v.y);

    private static bool Near(Danger d, Vector2Int me, float now)
    {
        var off = d.At - me;
        if (d.Still) return Distance(off) <= 6 && (off.x == 0 || off.y == 0);
        // Thrown things and horses wait somewhere else until their moment.
        return Mathf.Abs(off.x) <= Range && Mathf.Abs(off.y) <= Range && (now - d.MovedAt < 3f || Distance(off) <= 3);
    }

    // ---- Finding them ----

    private static void Look(MapHandler map)
    {
        var seen = new HashSet<int>();
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || !ev.enabled || !ev.gameObject.activeInHierarchy || EventInfo.Page(ev) < 0) continue;
            if (Name(ev, out bool still) is not { } name) continue;
            seen.Add(ev.eventId);
            var at = ev.mapTransform.mapPosition;
            if (_all.TryGetValue(ev.eventId, out var d) && d.Name == name && d.Ev == ev) continue;
            if (_down.TryGetValue(ev.eventId, out var lay))
            {
                _down.Remove(ev.eventId);
                if (TestMode.On) Plugin.Log.LogInfo($"[Dangers] zombie {ev.eventId} up again at {at}, {Time.time - lay.fell:F2} s.");
            }
            _all[ev.eventId] = new Danger { Ev = ev, Name = name, Still = still, At = at, MovedAt = _all.Count == 0 ? -10f : Time.realtimeSinceStartup };
        }
        foreach (var id in _all.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            if (_all[id] is { } z && z.Ev != null && Shootable(z)) _down[id] = (z.Ev, Time.time, z.Ev.GetSelfSwitchGameVariable(1));
            _all.Remove(id);
        }
    }

    private static string? Name(TileEventBehaviour ev, out bool still)
    {
        still = false;
        var t = EventInfo.Trigger(ev);
        if (t == null || (t.triggerType != RPGCutsceneTriggerType.PlayerTouch && t.triggerType != RPGCutsceneTriggerType.EventTouch)) return null;
        string look = EventInfo.Graphic(ev);
        bool thrown = false;
        foreach (var c in t.cutsceneParams.cutsceneGraph?.cutsceneScheme?.Commands ?? Enumerable.Empty<Command>())
        {
            if (c == null || c.page != t.cutsceneParams.page) continue;
            if (c is CallCommonEventCommand { callByVariable: false, commonEventIndex: 7 } && Minisode1)
                return look.StartsWith("silly monsters", StringComparison.OrdinalIgnoreCase) ? K("Olive") : K("Zombie");
            if (c is SetGameVariableCommand { targetGameVariableRef: { gameVariable: { } v } })
            {
                if (v.name == "player got hit by zombieva ") return K("Zombie");
                if (v.name == "roller hit") return K("Rolling ball");
                if (v.name == "horse hit") return K("Horse");
            }
            if (c is SetMoveRouteCommand m && m.moveRoute.targetEventType == TargetEventType.Player)
            {
                if (look.StartsWith("180-switch03", StringComparison.OrdinalIgnoreCase) && m.moveRoute.moveRouteData.Any(x => x.commandType == MoveRouteCommandType.Jump && x.vector2IntValue.x < 0))
                { still = true; return K("Spikes"); }
                thrown |= m.moveRoute.moveRouteData.Any(x => x.commandType == MoveRouteCommandType.OneStepBackward);
            }
        }
        // Map 63: a globe (event 13) and computers (19, 24, 26); events 17 and 32 are named "Shoot ..." in their variables.
        return thrown && !Minisode1 && _map == 63 && ev.eventId is 13 or 19 or 24 or 26 ? (ev.eventId == 13 ? K("Flying globe") : K("Flying computer")) : null;
    }

    // ---- Shooting (map 129) ----

    /// <summary>A map with enemies or traps (read by the story test).</summary>
    internal static bool OnThisMap => _map >= 0 && Here(_map);

    /// <summary>The hallway where the player can shoot, with shooting on (read by the story test).</summary>
    internal static bool ShootingOn => _map == 129 && !Minisode1 && CanShoot.Get() is { boolValue: true };

    private static Danger? _target;
    private static RPGDir4 _saidAim;

    private static void Shooting(List<Danger> near, Vector2Int me, float now)
    {
        if (_map != 129 || Minisode1 || CanShoot.Get() is not { boolValue: true }) return;
        // Nearest first, but the one already named stays the target until another is three squares nearer:
        // with one on each side the words changed several times a second, too fast to act on.
        // One on the way counts as three squares nearer too: those behind walk half as fast as the player.
        Danger? pick = null;
        int best = int.MaxValue;
        foreach (var d in near)
        {
            var o = d.At - me;
            if (d.Name != "Zombie" || o == Vector2Int.zero || (o.x != 0 && o.y != 0)) continue; // on the player's own square no shot reaches it
            int score = Distance(o) - (d == _target ? 3 : 0) - (Guide.Heading != RPGDir4.Undefined && Ahead(o, Guide.Heading) > 0 ? 3 : 0);
            if (score < best) { best = score; pick = d; }
        }
        _target = pick;
        if (pick == null) return;
        var off = pick.At - me;
        Aim = MapModel.DirOf(new Vector2Int(Math.Sign(off.x), Math.Sign(off.y)));
        if (now - pick.AimedAt <= 2.5f && Aim == _saidAim) return;
        _saidAim = Aim;
        pick.AimedAt = pick.SaidAt = now; _nextSpeech = now + 0.8f;
        SpeechRouter.Warn(Pad.InUse ? F($"Shoot {MapModel.Toward(Aim)}, right stick {Stick(Aim)}.") : F($"Shoot {MapModel.Toward(Aim)}, {Key(Aim)}."));
    }

    // The stick is pushed the way it is held, whatever direction words are chosen.
    private static string Stick(RPGDir4 dir) => dir == RPGDir4.Up ? T("up|stick") : dir == RPGDir4.Left ? T("left|stick") : dir == RPGDir4.Down ? T("down|stick") : T("right|stick");

    private static string Key(RPGDir4 dir) => dir == RPGDir4.Up ? "W" : dir == RPGDir4.Left ? "A" : dir == RPGDir4.Down ? "S" : "D";

    // ---- Being hurt ----

    private static bool _toldSettings, _toldKept;

    private static string NoneLeft()
    {
        if (_toldSettings) return T("No hearts left. The level starts over.");
        _toldSettings = true;
        return T("No hearts left. The level starts over. The mod settings, <M>, can slow this down or keep your hearts.");
    }

    private static void Injuries()
    {
        for (int i = 0; i < Hits.Length; i++)
        {
            bool hit = !Minisode1 && Hits[i].Get() is { boolValue: true };
            if (hit && !_wasHit[i]) { HitCount++; SpeechRouter.Speak(T(HitWords[i])); if (i == 0) TooMany(); _nextSpeech = Time.realtimeSinceStartup + 1f; }
            _wasHit[i] = hit;
        }
        if (!Minisode1 || Health.Get() is not { } h) return;
        int now = Mathf.RoundToInt(h.numValue);
        // A hit takes one heart of four (common event 7), and none are left at 0
        // (event 45): filled up at once, it never gets that far.
        if (ModSettings.KeepHearts && now is >= 1 and < 4)
        {
            h.SetNumValue(4f);
            if (_health > now) { HitCount++; SpeechRouter.Speak(_toldKept ? T("Hit.") : T("Hit. No heart lost.")); _toldKept = true; _nextSpeech = Time.realtimeSinceStartup + 1f; }
            else if (_health < 0) SpeechRouter.Speak(N(4, $"{4} heart.", $"{4} hearts."), interrupt: false);
            _health = 4;
            return;
        }
        if (now == _health) return;
        if (_health >= 0 && now < _health) HitCount++;
        string hearts = now <= 0 ? NoneLeft() : now == 1 ? HeartsLeft(1) : N(now, $"{now} heart.", $"{now} hearts.");
        if (_health >= 0) { SpeechRouter.Speak(now < _health ? F($"Hit. {hearts}") : hearts, interrupt: now < _health); _nextSpeech = Time.realtimeSinceStartup + 1f; }
        else if (now > 0) SpeechRouter.Speak(hearts, interrupt: false);
        _health = now;
    }

    /// <summary>For the C key.</summary>
    internal static string Status() => _map >= 0 && Minisode1 && _health >= 0 ? " " + HeartsLeft(_health) : "";

    private static string HeartsLeft(int n) => N(n, $"{n} heart left.", $"{n} hearts left.");

    // ---- Sound ----

    /// <summary>For the sound glossary: one pulse of a danger at that offset, and the time to the next one.</summary>
    internal static float Sample(Vector2Int off, bool still)
    {
        int dist = Distance(off);
        Pulse(off, dist, still);
        return Mathf.Clamp(0.12f + dist * 0.07f, 0.15f, 0.8f);
    }

    /// <summary>How many pulses were played (read by BugTest).</summary>
    internal static int Pulses { get; private set; }

    /// <summary>For BugTest: a floor tile two steps from an enemy.</summary>
    internal static Vector2Int? TileNearOne() => _all.Values.Where(d => !d.Still && d.Ev != null).SelectMany(d => MapModel.Dirs.Select(x => MapModel.Step(MapModel.Step(d.At, x), x)))
        .Where(t => MapModel.InBounds(t) && MapModel.Dirs.Any(x => MapModel.CanStep(t, x) == StepResult.Open)).Cast<Vector2Int?>().FirstOrDefault();

    private static void Pulse(Vector2Int off, int dist, bool still)
    {
        Pulses++;
        if (_voices == null)
        {
            var go = new GameObject("MoonAccess Dangers") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _voices = Enumerable.Range(0, 6).Select(_ => { var s = go.AddComponent<AudioSource>(); s.spatialBlend = 0f; s.playOnAwake = false; return s; }).ToArray();
            var data = new float[Rate / 10];
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)Rate, w = 0f;
                for (int k = 1; k <= 7; k += 2) w += Mathf.Sin(2f * Mathf.PI * 220f * k * t) / k; // a buzz, unlike the pure wall and mole tones
                data[i] = w * 0.6f * Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * 28f);
            }
            _pulse = AudioClip.Create("danger", data.Length, 1, Rate, false);
            _pulse.SetData(data, 0);
        }
        var voice = _voices[_voice = (_voice + 1) % _voices.Length];
        voice.panStereo = Mathf.Clamp(off.x / 4f, -1f, 1f);
        // Up is a smaller y here.
        voice.pitch = (still ? 2.2f : 1f) * Mathf.Pow(2f, Mathf.Clamp(-off.y, -6, 6) / 6f);
        voice.PlayOneShot(_pulse!, Mathf.Lerp(0.4f, 0.08f, (dist - 1) / 12f) * ModSettings.Volume);
    }
}
