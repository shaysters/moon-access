using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Route review (N) and guided walking (G) to the item chosen in the
/// scanner. The player walks; the mod only says where to go.
///
/// While guiding, each straight stretch is spoken as "3 up, then left".
/// The next stretch is spoken as the last step before the turn begins.
/// Holding the arrow key does not overrun the turn or the goal: the player
/// stops there until the key is let go or another direction is pressed.
/// That is a prefix on PlayerController.SetMovement (PlayerController.cs:339)
/// answering "already in motion" (CharacterController.cs:51), which makes
/// PlayerController.Update do nothing at all that frame.
///
/// Leaving the route finds a new way from where the player is. People who
/// walk into the way are noticed, too. In scenes the guide keeps quiet, and
/// it ends when the map changes or the goal goes away.
///
/// Where an enemy's round crosses the way (Dangers), the guide stops the
/// player on the last tile no enemy walks over and says "Wait". It says "Go"
/// when the whole crossing stays free, counted from a person's reaction to the
/// word until the next safe tile.
/// </summary>
internal static class Guide
{
    internal static bool On { get; private set; }

    private static Scanner.Entry? _goal;
    private static int _map;
    private static List<Step> _path = new();   // steps left
    private static Vector2Int _tile;              // where the steps start
    private static Vector2Int _goalEventTile;
    private static float _nextCheck, _stillSince = -1f, _noWayAt = -1f;
    private static bool _carried;      // a jump is putting the player down on the route
    private static bool _sayLeg, _offRoute, _noWay, _noWaySaid, _hadControl;

    // Crossing an enemy's round.
    private static bool _waiting, _going, _explained;
    private static int _explainedTimes;
    private static bool _exposed;                       // waiting on a tile that enemies do visit
    private static HashSet<int> _stops = new();         // how many steps are left where to wait again
    private static int _pace;
    private static float _goAt = -10f, _goUntil, _nextLook, _stepTime = 0.25f, _steppedAt = -10f, _waitSince, _newsSince = -1f;

    // The stop at a turn: the direction still held, and when it was last asked for.
    private static RPGDir4 _hold = RPGDir4.Undefined;
    private static int _holdFrame;

    /// <summary>The direction to press now, or Undefined (read by the route test).</summary>
    internal static RPGDir4 Wanted => On && !_noWay && !_waiting && !_halt && _path.Count > 0 ? _path[0].Dir : RPGDir4.Undefined;
    /// <summary>The player waits for "Go", or just heard it: nothing else should talk now.</summary>
    internal static bool Timing => On && (_waiting || Time.time - _goAt < 1.2f * Scale);
    internal static string TimingState => $"step {_stepTime:F2} s, last Go at {_goAt:F2}, good until {_goUntil:F2}, pace {_pace}, slowest search {Slowest:F0} ms";
    internal static bool Arrived { get; private set; }
    internal static int Replans { get; private set; }

    internal static void Attach(Harmony harmony)
    {
        var set = AccessTools.Method(typeof(PlayerController), "SetMovement", new[] { typeof(Vector2Int), typeof(SetMovementFlags) });
        if (set == null) { Plugin.Log.LogError("[Guide] PlayerController.SetMovement not found; no stop at turns."); return; }
        harmony.Patch(set, prefix: new HarmonyMethod(typeof(Guide), nameof(SetMovementPrefix)));
    }

    public static bool SetMovementPrefix(Vector2Int movement, SetMovementFlags movementFlags, ref float __result)
    {
        if (_hold == RPGDir4.Undefined || !StepFeedback.InPlayerUpdate || !movementFlags.HasFlag(SetMovementFlags.ValidateMovement)) return true;
        if (MapModel.DirOf(movement) != _hold) { _hold = RPGDir4.Undefined; return true; }
        _holdFrame = Time.frameCount;
        __result = global::CharacterController.AlreadyInMotionSetMovement;
        return false;
    }

    // "Go" can come at once, while the player still holds the key that brought them here. If that is the way on,
    // they walk on. Without this the key did nothing until it was let go (Neil's game, 2026-12-23).
    private static void WalkOn() { if (_path.Count > 0 && _path[0].Dir == _hold) _hold = RPGDir4.Undefined; }

    // ---- Route review ----

    /// <summary>Speak the whole way to an item.</summary>
    internal static void Review(Scanner.Entry e)
    {
        if (Refuse(e)) return;
        var from = MapModel.PlayerTile!.Value;
        var routes = new Routes(from, Facing());
        var path = routes.PathTo(e.Stand);
        if (path == null) { SpeechRouter.Speak(F($"{e.Said}. No way there from here.{Scanner.Hint()}")); return; }
        if (path.Count == 0) { SpeechRouter.Speak($"{e.Said}. {AtGoal(e, T("You are there"))}"); return; }
        string legs = string.Join(", ", Routes.Legs(path).Select(l => $"{MapModel.Steps(l.steps, l.dir)}{Routes.Say(l.note)}"));
        SpeechRouter.Speak($"{e.Said}. {legs}. {Count(path.Count)} {Warning(path)}{Finish(e, path[path.Count - 1].Facing)}".TrimEnd());
    }

    /// <summary>Enemies walk on and hurt: a way that ends on one never gets free.</summary>
    private static bool Refuse(Scanner.Entry e)
    {
        if (e.WatchOnly) { SpeechRouter.Speak(F($"{e.Said} is out of reach. You can only look.")); return true; }
        if (!e.Hurts) return false;
        SpeechRouter.Speak(F($"{e.Said} is an enemy that walks around and hurts you. The guide does not lead there."));
        return true;
    }

    internal static string Count(int n) => N(n, $"{n} step.", $"{n} steps.");

    private static string Finish(Scanner.Entry e, RPGDir4 arriving) =>
        e.Stand == e.Tile ? "" : MapModel.DirOf(e.Tile - e.Stand) == arriving ? T("It is then straight ahead.") : F($"It is then {MapModel.Side(MapModel.DirOf(e.Tile - e.Stand))}.");

    /// <summary>Things the way sets off that it could not go around.</summary>
    private static string Warning(List<Step> path)
    {
        var names = new List<string>();
        foreach (var ev in Routes.Crosses(path))
        {
            string name = EventInfo.Classify(ev, out var kind, out var n) ? (kind == Kind.Story ? T("a story trigger") : T(n)) : "";
            if (name.Length > 0 && !names.Contains(name)) names.Add(name);
        }
        return names.Count == 0 ? "" : F($"The only way crosses {string.Join(T(" and "), names)}. ");
    }

    // ---- Guided walking ----

    internal static void Toggle(Scanner.Entry? e)
    {
        if (On) { Stop(T("Guide off.")); return; }
        if (e == null) { SpeechRouter.Speak(Scanner.NothingChosen); return; }
        Begin(e);
    }

    /// <param name="walked">AutoWalk holds the keys: no directions are read out.</param>
    /// <param name="sure">AutoWalk: the player knows what the way crosses.</param>
    /// <returns>There is a way, or the player is there already.</returns>
    internal static bool Begin(Scanner.Entry e, bool walked = false, bool sure = true, string? intro = null)
    {
        Arrived = Asked = false;
        if (!walked) AutoWalk.Off();
        if (Refuse(e)) return false;
        _goal = e; _stops.Clear();
        _map = MapModel.Map!.mapId;
        _goalEventTile = e.At;
        _hold = RPGDir4.Undefined;
        Replans = 0;
        var warning = Plan(out bool ok);
        if (!ok) { SpeechRouter.Speak(F($"{e.Said}. No way there from here.{Scanner.Hint()}")); _goal = null; return false; }
        if (_path.Count <= 1) Company.Keep(e, _path.Count == 0 ? _tile : null);
        if (_path.Count == 0)
        {
            Arrived = true; _goal = null;
            if (walked) AutoWalk.Arrive(e, () => $"{e.Said}. {AtGoal(e, T("You are there"))}");
            else SpeechRouter.Speak($"{e.Said}. {AtGoal(e, T("You are there"))}");
            return true;
        }
        if (walked && !sure && warning.Length > 0)
        {
            // Starting a scene is the player's own choice, so it is not walked into on the first press.
            Asked = true; _goal = null;
            SpeechRouter.Speak(F($"{e.Said}. {warning}<press F> again to walk there anyway."));
            return false;
        }
        On = true;
        _halt = false; _haltAgain = 0f;
        _hadControl = true; _sayLeg = _offRoute = _noWay = _noWaySaid = false; _stillSince = _noWayAt = -1f;
        _exposed = Dangers.InLane(_tile); _waiting = _exposed || Gate() == 0 || !Dangers.Settled || Throwers.Now != Throwers.State.None;
        if (_waiting) { _hold = MapModel.Player!.characterAnimator.GetDirection(); _holdFrame = Time.frameCount; } // a key still down from before
        _going = false; _pace = 0; _held = 0; _waitSince = Time.time; _found = null; _search = null; _tried = false; _nextLook = 0f;
        _touch = !e.Square && e.Stand == e.Tile && EventInfo.Trigger(e.Events[0]) is { } by && (by.triggerType == RPGCutsceneTriggerType.PlayerTouch || by.triggerType == RPGCutsceneTriggerType.EventTouch);
        Remember();
        if (intro != null)
        {
            string text = $"{intro} {F($"Now back to a safe square, {Count(_path.Count)}")} {(walked ? (_waiting ? Passing : "") : Leg())}".TrimEnd();
            SpeechRouter.Direction(text, urgent: false);
            Dangers.LetSpeak(text);
        }
        else SpeechRouter.Speak(walked ? $"{F($"Walking to {e.Said}, {Count(_path.Count)}")} {warning}{(_waiting ? Passing : "")}".TrimEnd()
            : $"{F($"Guiding to {e.Said}, {Count(_path.Count)}")} {warning}{Leg()}");
        return true;
    }

    // ---- Back to safety ----

    // Some hearts and mementos lie where an enemy walks, at the end of a dead end. Told "an enemy comes past here in 8
    // seconds", a player who heard that to its end and then chose where to go was hit: the only way out was shut long
    // before the 8 seconds were over (Minisode 1 map 24, 23,22, 2026-12-25). So the guide leads straight on, to the last
    // safe square of the way there.
    private static bool _touch;           // the goal does all it does when it is stepped on
    private static Vector2Int? _safe;     // the last square of the way that no enemy comes to
    private static int _safeMap = -1;
    internal static bool StayAtGoal;      // the route check wants to end on the goal itself
    internal static int LedBack;          // for the tests

    private static void Remember()
    {
        if (_safeMap != _map) { _safeMap = _map; _safe = null; }
        if (!Dangers.InLane(_tile)) _safe = _tile;
    }

    /// <summary>The safe square the guide is leading back to now.</summary>
    internal static Scanner.Entry? Back => On && _goal is { Square: true } ? _goal : null;
    private static int _backFrom;
    private static string _backName = "";
    /// <summary>On the way back the player has chosen something else already: G and F lead there, and do not stop the guide.</summary>
    internal static Scanner.Entry? Next(Scanner.Entry? chosen) => Back != null && chosen != null && chosen.Events.All(ev => ev.eventId != _backFrom) ? chosen : null;

    private static bool LeadBack(Scanner.Entry goal, bool walked)
    {
        if (StayAtGoal || !_touch || goal.Kind != Kind.Thing || _safeMap != _map || _safe is not { } safe || safe == _tile || !Dangers.InLane(_tile)) return false;
        if (Dangers.Traffic().FreeUntil(_tile, Time.time) - Time.time > 15f * Scale) return false;
        if (new Routes(_tile, Facing()).PathTo(safe) is not { Count: > 0 and <= 40 }) return false;
        _backFrom = goal.Events[0].eventId; _backName = goal.Said; LedBack++;
        return Begin(new Scanner.Entry { Kind = Kind.Story, Name = K("Safe square"), Tile = safe, Stand = safe, Square = true }, walked, intro: F($"Arrived at {goal.Said}."));
    }

    // ---- A zombie to shoot on the way (map 129) ----

    /// <summary>Which way the route goes on from here, or Undefined.</summary>
    internal static RPGDir4 Heading => On && !_noWay && _path.Count > 0 ? _path[0].Dir : RPGDir4.Undefined;

    private static bool _halt;
    private static float _haltSince, _haltAgain;
    internal static int Halts; // for the tests

    /// <summary>Stand still until it is shot; "Shoot right" comes from Dangers. A key still down stops the player too, and works again once let go.</summary>
    private static bool Halt()
    {
        bool halt = false;
        if (!_noWay && !_waiting && !_going && _path.Count > 0 && !Dangers.InLane(_tile))
        {
            var dir = _path[0].Dir;
            int leg = _path.TakeWhile(s => s.Dir == dir).Count();
            // More keep coming, so not for ever; but never on into one that is right there (87,12, 2026-12-24).
            bool close = Dangers.ToShoot(dir, Mathf.Min(leg, 1));
            float stood = _halt ? Time.time - _haltSince : 0f;
            if (stood > 3f * Scale) Dangers.TooMany();
            if (stood > 25f * Scale || (stood > 8f * Scale && !close)) _haltAgain = Time.time + 2f * Scale;
            halt = (close && stood <= 25f * Scale) || (Time.time >= _haltAgain && (Dangers.ToShoot(dir, leg) || Dangers.GetsUp(_path, _stepTime)));
        }
        if (halt && !_halt)
        {
            _haltSince = Time.time; Halts++;
            _hold = _path[0].Dir; _holdFrame = Time.frameCount;
            Plugin.Log.LogInfo($"[Guide] stops at {_tile} for a zombie ahead.");
        }
        if (!halt && _halt)
        {
            Plugin.Log.LogInfo($"[Guide] goes on at {_tile} after {Time.time - _haltSince:F1} s.");
            _halt = false;
            Say(Leg(), leg: true);
        }
        _halt = halt;
        return halt;
    }

    private static string Passing => T("Waiting for an enemy to pass.");
    /// <summary>AutoWalk did not start: the way crosses something the player was told about just now.</summary>
    internal static bool Asked { get; private set; }
    /// <summary>What the player has to do next, for when they take over from AutoWalk.</summary>
    internal static string Now => !On ? "" : _noWay ? F($"No way to {_goal!.Said} right now.") : _going ? F($"Go {MapModel.Toward(_path[0].Dir)}.") : Leg();
    /// <summary>The game is moving the player along the way: a slope, a gap, a doorway.</summary>
    internal static bool Carrying => On && (_carried || (!_noWay && _path.Count > 0 && _path[0].Carries));
    /// <summary>The new way after a scene is said with the key that walks on.</summary>
    internal static bool OfferWalk;

    internal static void Stop(string? say)
    {
        if (!On) return;
        On = _waiting = _going = _halt = OfferWalk = false;
        AutoWalk.Off();
        _goal = null;
        _hold = RPGDir4.Undefined;
        Plugin.Log.LogInfo($"[Guide] stopped: {say ?? "silently"}");
        if (say != null) SpeechRouter.Speak(say);
    }

    /// <summary>Say again what to do now, with how much is left.</summary>
    internal static void Again() =>
        SpeechRouter.Speak(AutoWalk.On && !_noWay ? (_waiting ? $"{Passing} {N(_path.Count, $"{_path.Count} step left to {_goal!.Said}.", $"{_path.Count} steps left to {_goal!.Said}.")}"
                : N(_path.Count, $"Walking {_path.Count} step left to {_goal!.Said}.", $"Walking {_path.Count} steps left to {_goal!.Said}."))
            : _noWay ? F($"No way to {_goal!.Said} right now.") : _going ? F($"Go {MapModel.Toward(_path[0].Dir)}.") : $"{Leg()} {Count(_path.Count)}");

    private static string Plan(out bool ok)
    {
        var routes = new Routes(MapModel.PlayerTile!.Value, Facing());
        // The goal may have moved, and another side of it may be nearer now.
        if (_goal!.At != _goalEventTile)
        {
            _goalEventTile = _goal.At;
            _goal.Tile = _goalEventTile;
            _goal.Events.RemoveRange(1, _goal.Events.Count - 1);
        }
        Scanner.FindStand(_goal, routes);
        var path = _goal.Steps < 0 ? null : routes.PathTo(_goal.Stand);
        _tile = routes.Start;
        ok = path != null;
        _path = path ?? new List<Step>();
        return ok ? Warning(_path) : "";
    }

    internal static int Facing() => Array.IndexOf(MapModel.Dirs, MapModel.Player!.characterAnimator.GetDirection());

    private static string Leg()
    {
        var legs = Routes.Legs(_path);
        if (legs.Count == 0) return "";
        if (_waiting) return T("Wait.");
        int gate = Gate(), stop = _stops.Count == 0 ? 0 : _path.Count - _stops.Max();
        if (stop > 0 && (gate <= 0 || stop < gate)) gate = stop;
        stop = _path.FindIndex(s => Throwers.SetsOff(s.To)) + 1;
        if (stop > 0 && stop < _path.Count && (gate <= 0 || stop < gate)) gate = stop;
        if (gate > 0 && gate <= legs[0].steps)
        {
            var before = Routes.Legs(_path.Take(gate))[0];
            return F($"{MapModel.Steps(before.steps, before.dir)}{Routes.Say(before.note)}, then wait.");
        }
        string first = $"{MapModel.Steps(legs[0].steps, legs[0].dir)}{Routes.Say(legs[0].note)}";
        return legs.Count > 1 ? F($"{Capital(first)}, then {MapModel.Toward(legs[1].dir)}.") : F($"{Capital(first)}, then you are there.");
    }


    private static string AtGoal(Scanner.Entry e, string start)
    {
        if (e.RidesPast)
        {
            // Dr. Watts takes 47 seconds for one round (map 29): without the time nobody knows how long to stand there.
            int s = Mathf.CeilToInt(Riders.Round(e.Events[0]) / 5f) * 5;
            return s > 0 ? N(s, $"You are on the way {e.Said} goes round. Wait here: they come through this square within {s} second.", $"You are on the way {e.Said} goes round. Wait here: they come through this square within {s} seconds.")
                : F($"You are on the way {e.Said} goes round. Wait here: they come through this square.");
        }
        if (WalkedOff(e)) return F($"{e.Said} has just walked on. <press G> to be guided there.");
        if (e.Stand == e.Tile) return F($"{start}. You are on it.");
        var dir = MapModel.DirOf(e.Tile - e.Stand);
        var t = EventInfo.Trigger(e.Events[0]);
        bool walkInto = t != null && (t.triggerType == RPGCutsceneTriggerType.PlayerTouch || t.triggerType == RPGCutsceneTriggerType.EventTouch);
        if (walkInto) return F($"{start}. Walk {MapModel.Toward(dir)} into it.");
        return MapModel.Player!.characterAnimator.GetDirection() == dir
            ? F($"{start}. You are facing it.") : F($"{start}. Press {MapModel.KeyName(dir)} to face it.");
    }

    internal static void Tick()
    {
        // The held key was let go: the player could have moved but nothing asked.
        if (_hold != RPGDir4.Undefined)
        {
            if (!MapWatcher.PlayerCanMove()) _holdFrame = Time.frameCount;
            else if (Time.frameCount - _holdFrame > 2) _hold = RPGDir4.Undefined;
        }
        if (!On || ModSettings.Open) return;
        try { Follow(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Guide] {ex}"); Stop(T("Guide off.")); }
    }

    private static void Follow()
    {
        var map = MapModel.Map;
        if (map == null || map.mapId != _map || MapModel.Player == null) { Stop(null); return; }
        var goal = _goal!;
        var now = MapModel.PlayerTile!.Value;
        // The game is moving the player on: over a slope, a gap, a doorway.
        if (!_noWay && _path.Count > 0 && _path[0].Carries)
        {
            var step = _path[0];
            if (now == step.To) { _tile = now; _hadControl = _carried = true; Advance(goal); return; }
            if ((now == step.On || now == step.From) && !MapWatcher.PlayerHasControl()) { _hadControl = false; return; }
            if (now == step.On && now != step.From && !MapWatcher.PlayerCanMove()) return;
        }
        if (!MapWatcher.PlayerHasControl()) { _hadControl = false; return; }
        if (!_hadControl && _carried && now == _tile) _hadControl = true; // the end of a jump, no scene
        _carried = false;
        if (!_hadControl)
        {
            // A scene ended. It may have moved the player or the goal.
            _hadControl = true;
            if (!Scanner.Present(goal)) { if (goal.SpotPage != Scanner.Entry.NoSpot) Finished(goal, RPGDir4.Undefined); else Stop(F($"{goal.Said} is gone. Guide off.")); return; }
            Replan();
            if (!_noWay && _path.Count == 0) { Finished(goal, RPGDir4.Undefined); return; } // it left the player on the goal
            _sayLeg = !(goal.Square && _waiting); // picked up, and the way back has just been said
        }

        if (now != _tile)
        {
            var moved = MapModel.DirOf(now - _tile);
            bool onRoute = !_noWay && _path.Count > 0 && now == _path[0].To;
            _tile = now;
            Remember();
            // How long a step takes at this walking speed.
            float took = Time.time - _steppedAt;
            if (took is > 0.08f and < 0.5f) Stepped(took);
            _steppedAt = Time.time;
            if (onRoute)
            {
                Advance(goal);
                if (!On) return;
            }
            else
            {
                Plugin.Log.LogInfo($"[Guide] off the route at {now}, going {MapModel.DirWord(moved)}.");
                if (!_offRoute && !_noWay) Say(T("Off the route."), leg: true);
                _offRoute = true;
                Replan();
                if (!_noWay && _path.Count == 0) { Finished(goal, moved); return; }
            }
        }

        if (Halt()) return;
        AroundSpikes();
        Cross();
        float t = Time.realtimeSinceStartup;
        if (!MapWatcher.PlayerCanMove()) { _stillSince = -1f; return; }
        if (_stillSince < 0f) _stillSince = t;
        if (t >= _nextCheck)
        {
            _nextCheck = t + 0.4f;
            if (!Scanner.Present(goal)) { if (goal.SpotPage != Scanner.Entry.NoSpot) Finished(goal, RPGDir4.Undefined); else Stop(F($"{goal.Said} is gone. Guide off.")); return; }
            if (_noWay || goal.At != _goalEventTile || !StillOpen())
            {
                var before = _path.ToList();
                bool waited = _waiting, tried = _tried; float since = _waitSince; int pace = _pace;
                Replan();
                // Still waiting: the wait goes on. Starting it again each time a zombie strolled across the way
                // threw the search for a gap away and said "New way. Wait." twice a second.
                if (waited && !_noWay && _path.Count > 0 && (_exposed || Gate() == 0)) { _waiting = true; _waitSince = since; _pace = pace; _tried = tried; }
                // An enemy or a passer-by in a narrow place moves on by itself: only a way that stays shut is news.
                if (_noWay) { if (!_noWaySaid && t - _noWayAt > 1.2f) { Say(F($"No way to {goal.Said} right now.")); _noWaySaid = true; } }
                else if (_path.Count == 0) { Finished(goal, RPGDir4.Undefined); return; }
                else if (!_path.Select(s => (s.Dir, s.To)).SequenceEqual(before.Select(s => (s.Dir, s.To)))) _sayLeg = !(waited && _waiting);
            }
        }
        // After leaving the route, wait until the player stands still.
        if ((_offRoute || _sayLeg) && !_noWay && t - _stillSince > 0.2f)
        {
            Say(F($"New way. {Leg()}{(OfferWalk ? T(" <F> walks on.") : "")}"), leg: true);
            _offRoute = _sayLeg = OfferWalk = false;
        }
    }

    // A pause between two keys makes a step look longer, never shorter: the second fastest of the last ones is the true
    // time. With the mean of them the guide took a player for slower than they were after a few pauses, and led them
    // into the zombie walking ahead of them (Minisode 1 map 30, 25,6, at 30 percent speed, 2026-12-23).
    private static readonly List<float> _took = new();
    private static void Stepped(float took)
    {
        _took.Add(took);
        if (_took.Count > 8) _took.RemoveAt(0);
        var sorted = _took.OrderBy(v => v).ToList();
        _stepTime = sorted[Mathf.Min(1, sorted.Count - 1)];
    }

    /// <summary>The next step of the route is done, or as good as done.</summary>
    private static void Advance(Scanner.Entry goal)
    {
        var walked = _path[0].Dir;
        _path.RemoveAt(0);
        bool stop = _stops.Remove(_path.Count);
        if (_path.Count == 1) Company.Keep(goal, null);
        if (_path.Count == 0) { Finished(goal, walked); return; }
        if (Throwers.Now != Throwers.State.None) { _hold = walked; _holdFrame = Time.frameCount; HoldStill(); return; }
        if (stop || Gate() == 0)
        {
            _hold = walked; _holdFrame = Time.frameCount;
            _waiting = true; _going = false; _waitSince = Time.time; _found = null; _search = null; _tried = false;
            _exposed = Dangers.InLane(_tile);
            if (!_exposed) _pace = 0;
            if (_exposed || !FreeNow())
            {
                if (AutoWalk.On) { if (!_exposed) Say(Passing); }
                else if (_explained || _exposed) Say(T("Wait."), urgent: _exposed);
                else
                {
                    string text = T("Wait. An enemy crosses the way ahead. No enemy comes to this square, and you will hear Go when there is time.");
                    Say(text);
                    _explained = true;
                    if (++_explainedTimes < 4) SpeechRouter.Explains(text, () => _explained = false);
                }
            }
            _nextLook = 0f;
            return;
        }
        _exposed = false;
        bool over = _going && _stops.Count == 0 && !Dangers.InLane(_tile);
        if (over) _going = false;
        if (_path[0].Dir != walked) { _hold = walked; _holdFrame = Time.frameCount; Say(Leg(), urgent: _going, leg: true); } // between enemies it cannot wait for news
        else if (over) Say(Leg(), leg: true);
    }

    // ---- Booby traps (main game, map 63) ----

    private static List<Vector2Int> _spikes = new();
    private static List<Step>? _spikesPath;

    /// <summary>
    /// Spikes come up three squares ahead of whoever steps on a hidden place, or somewhere else once they have sprung.
    /// The way on is planned around them at once, with the player still walking.
    /// </summary>
    private static void AroundSpikes()
    {
        if (_noWay || _path.Count == 0 || _path[0].Carries || Throwers.Now != Throwers.State.None) return; // first out of the way of what comes
        var spikes = Dangers.AllSpikes();
        if (spikes.SequenceEqual(_spikes) && ReferenceEquals(_spikesPath, _path)) return;
        _spikes = spikes; _spikesPath = _path;
        if (spikes.Count == 0 || !_path.Any(s => spikes.Contains(s.On))) return;
        var walked = _path[0].Dir;
        var before = _path.Select(s => (s.Dir, s.To)).ToList();
        Replan();
        _spikesPath = _path;
        if (_noWay || _path.Count == 0 || before.SequenceEqual(_path.Select(s => (s.Dir, s.To))) || _path.Take(3).All(s => s.Dir == walked)) return;
        if (_path[0].Dir != walked && !_waiting) { _hold = walked; _holdFrame = Time.frameCount; }
        Say(Leg(), urgent: true, leg: true);
    }

    /// <summary>On the column of a trap: stand until it is known which row the thing comes down, and until it is past.</summary>
    private static void HoldStill()
    {
        _waiting = true; _going = _exposed = false; _waitSince = Time.time; _found = null; _search = null; _tried = false;
        Say(T("Wait."), urgent: true, leg: true);
    }

    /// <summary>True while something thrown is on its way.</summary>
    private static bool Thrown()
    {
        var state = Throwers.Now;
        if (state == Throwers.State.None) return false;
        if (!MapWatcher.PlayerCanMove()) return true;
        if (state == Throwers.State.Wait) { if (!_waiting) HoldStill(); }
        else if ((!_going || Time.time > _goUntil) && Throwers.Aside(_tile) is { } step && new Routes(step.To).PathTo(_goal!.Stand) is { } rest)
        {
            _path = rest.Prepend(step).ToList();
            _stops.Clear();
            Go();
        }
        return true;
    }

    // ---- Enemies crossing the way ----

    private static bool Lane(Step s) => Dangers.InLane(s.On) || Dangers.InLane(s.To);

    /// <summary>How many steps to the tile where an enemy's round begins to cross the way; -1 if none does.</summary>
    private static int Gate()
    {
        for (int i = 0; i < _path.Count; i++)
            if (!Dangers.InLane(_path[i].From) && Lane(_path[i])) return i;
        return -1;
    }

    private static Crossing? _crossing;
    private static Vector2Int _crossingFrom;

    // The longer the wait, the shorter a moment has to do: some rounds never leave more.
    private static readonly Crossing.Pace[] Paces = { new(0.2f, 0.9f, 0.35f), new(0.25f, 0.7f, 0.25f), new(0.3f, 0.6f, 0.15f), new(0.35f, 0.5f, 0.1f) };
    // AutoWalk presses the key in the frame of "Go". Timed like a person it set out a third of a second too early, into the
    // zombie that was only just leaving the square (Minisode 1 map 23, 25,8 and 19,8, 2026-12-23).
    private static Crossing.Pace WalkerPace => new(0f, 0.08f, 0.05f, Scale);
    private static Crossing.Pace PaceNow => AutoWalk.On ? WalkerPace : Paces[_pace].At(Scale, _stepTime);

    /// <summary>The speed the player has set for the action parts: how much of the game passes in one of their seconds.</summary>
    private static float Scale => ModSettings.ActionSpeed;
    private static float _paceScale = 1f;
    private static bool _toldSlower;
    /// <summary>How long the player has been waiting, in their own time.</summary>
    private static float Waited => (Time.time - _waitSince) / Scale;

    // Where shots leave no fair moment, some are held back (Dangers.Hold): how many after "Go", one more each time that is not enough.
    private static int _held;
    private static float _heldAt;
    private static bool _toldHeld;
    /// <summary>The tiles up to the first safe one behind the enemies' rounds.</summary>
    private static List<Vector2Int> Ahead()
    {
        var tiles = new List<Vector2Int>(); bool lane = _exposed;
        foreach (var s in _path) { if (Lane(s)) lane = true; else if (lane) break; tiles.Add(s.To); }
        return tiles;
    }

    /// <summary>No start was found: may a shot be held back, and is there one? A person's gap is fair down to 0.25 to 0.7 s for the first key.</summary>
    private static bool HoldOne()
    {
        if (!ModSettings.HoldShots || _held >= 3 || Waited < 3f || !(AutoWalk.On || _pace >= 2 || _held > 0)) return false;
        if (_held > 0 && Time.time - _heldAt < 0.7f * Scale) return false;
        if (!Dangers.Hold(Ahead(), _held + 1)) return false;
        _held++; _heldAt = Time.time; _pace = 0; _tried = false; _paceAt = Time.time; _waitSince = Time.time - 3f * Scale;
        Plugin.Log.LogInfo($"[Guide] no way between the shots at {_tile}: {_held} held back.");
        if (!_toldHeld && !_exposed)
        {
            _toldHeld = true;
            string text = T("No safe gap between the shots here. The mod holds one back for you.");
            Say(text);
            _nextLook = Time.time + Seconds(text) * Scale; // to be heard before "Go"
        }
        return true;
    }

    private const float Window = 6f, Slice = 3f; // seconds ahead in which a start is looked for; milliseconds of a frame spent on it
    private static Crossing.Search? _search;
    private static Crossing.Way? _found;         // "Go" is due at its time
    private static int _foundFor = -1;           // how long the route was when the search began
    private static float _paceAt, _nextFlee;
    private static Crossing.Search? _walker;     // would AutoWalk get through where the player cannot?
    private static Vector2Int _walkerFrom;
    /// <summary>For DangerTest: the guide has just said that F gets through.</summary>
    internal static bool WalkOffered;
    internal static int WalkOffers;
    private static float _nextNote; private static int _searches, _founds, _fell; // for the tests
    private static bool _tried;                  // the shortest moments were looked for, all of them

    /// <summary>
    /// Look for the steps over the enemies' rounds to a later safe tile of the
    /// route, with time to hear "Go", press the key and walk them.
    /// </summary>
    private static Crossing.Search Begin(float window, Crossing.Pace? as_ = null)
    {
        if (_crossing == null || _crossingFrom != _tile) { _crossing = new Crossing(_tile); _crossingFrom = _tile; }
        var ends = new Dictionary<Vector2Int, int>();
        bool lane = _exposed;
        for (int i = 0; i < _path.Count; i++)
        {
            lane |= Lane(_path[i]);
            if (!Dangers.InLane(_path[i].To) || i == _path.Count - 1) { ends[_path[i].To] = i; if (lane && ends.Count > 12) break; }
        }
        if (_held > 0 && window > 0f) Dangers.Hold(Ahead(), _held); // they stay away until "Go", and then for as long as planned
        float waited = Waited;
        _pace = Mathf.Max(_pace, waited < 6f ? 0 : waited < 11f ? 1 : waited < 16f ? 2 : 3);
        _found = null; _foundFor = _path.Count;
        return new Crossing.Search(_crossing, _tile, ends, as_ ?? PaceNow, _stepTime, window, mayStop: _exposed || waited > 2f, through: _path.SelectMany(s => s.Crosses), rest: _pace == 3 ? 0f : (waited < 4f ? 5f : 2.5f) * Scale, lead: AutoWalk.On ? StepLeft : 0f);
    }

    // The game puts the player on the next square when a step begins. AutoWalk sets out from there only when that step
    // has ended; without this it was timed one step too early (hit on Minisode 1 map 30, 26,35, 2026-12-24). A
    // person's time to answer "Go" is at least as long.
    private static float StepLeft => Mathf.Max(0f, _steppedAt + _stepTime - Time.time);

    /// <summary>Just come to a crossing: can the player go on at once?</summary>
    private static bool FreeNow()
    {
        _search = Begin(0f);
        _search.Run(6f);
        _found = _search.Found; _search = null;
        return _found != null;
    }

    internal static float Slowest { get; private set; }

    private static void Cross()
    {
        if (_noWay || _path.Count == 0 || Thrown() || Time.time < _nextLook || (_waiting && !Dangers.Settled)) return;
        // An enemy found only now comes to this square. Not only while waiting: the balls of map 129 start to roll when the
        // player is already in their way, and nothing was said (123,11, 2026-12-24).
        if (!_going && !_exposed) _exposed = Dangers.InLane(_tile);
        if (Gate() != 0 && !_exposed)
        {
            _nextLook = Time.time + 0.07f;
            if (_waiting) { _waiting = false; _goAt = Time.time; WalkOn(); Say(F($"Go. {Leg()}"), leg: true); }
            return;
        }
        if (_waiting && Scale != _paceScale)
        {
            // The speed was changed in the settings: long moments may do again.
            _paceScale = Scale; _pace = 0; _waitSince = Time.time; _tried = false; _found = null; _search = null;
        }
        if (_waiting)
        {
            // "Go" has to be heard at once: on a safe square it waits until the news has been read.
            // That time does not count as waiting (it would shorten the moment the player gets for the crossing),
            // but the wait before it does: starting again at 0 kept "never free for long" from ever being said.
            if (!_exposed && SpeechRouter.NewsSpeaking)
            {
                if (_newsSince < 0f) _newsSince = Time.time;
                return;
            }
            if (_newsSince >= 0f) { _waitSince += Time.time - Mathf.Max(_newsSince, _waitSince); _newsSince = -1f; }
            if (_foundFor != _path.Count || _crossingFrom != _tile) { _found = null; _search = null; }
            if (TestMode.On && Time.time > _nextNote)
            {
                _nextNote = Time.time + 3f;
                Plugin.Log.LogInfo($"[Guide] waiting {Waited:F1} s at {_tile}, exposed {_exposed}, pace {_pace}, tried {_tried}, found {(_found == null ? "no" : $"in {_found.Go - Time.time:F2} s")}, searches {_searches} done, {_founds} found, {_fell} fell through, plans {Replans}, way {string.Join(" ", _path.Take(6).Select(s => $"{s.To.x},{s.To.y}"))}.");
            }
            // An olive can be a frame or two early or late. Asked only at the planned moment itself, 13 of 14 gaps
            // had just closed or not quite opened (Minisode 1 map 24, 29,6, on 2026-12-24); so look around it.
            if (_found is { } due && Time.time >= due.Go - 0.06f)
            {
                // The enemies have been watched since: only a way that still works counts.
                if (!(NoGaps && _exposed) && Crossing.Holds(due, _tile, _stepTime))
                {
                    _path = due.Steps.Concat(_path.Skip(due.End + 1)).ToList();
                    _stops = new HashSet<int>(due.Stops.Select(n => _path.Count - n));
                    Go();
                    return;
                }
                if (Time.time < due.Go + 0.08f && !(_exposed && Fleeing())) return;
                _found = null; _nextFlee = 0f;
                _fell++;
            }
            if (_found == null)
            {
                _search ??= Begin(Window);
                if (_search.Run(Slice))
                {
                    _found = _search.Found; _searches++; if (_found != null) _founds++;
                    // No start in all that time: a shorter moment has to do.
                    if (_found == null && HoldOne()) { _search = null; return; }
                    if (_found == null) { if (_pace == Paces.Length - 1) _tried = true; else if (Time.time - Mathf.Max(_waitSince, _paceAt) > 3f * Scale) { _pace++; _paceAt = Time.time; } }
                }
                Slowest = Mathf.Max(Slowest, _search.Spent);
                if (_search.Done) _search = null;
            }
            if (_pace == Paces.Length - 1 && !_toldSlower && !_exposed && _found == null && Slower.Length > 0)
            {
                _toldSlower = true;
                Say(T("The gaps here are very short.") + Slower);
            }
            if (_found != null && !_exposed && Waited < 35f) return;
            if (_exposed && Time.time >= _nextFlee && Fleeing()) Flee();
            else if (Waited > 21f && _tried && _found == null || Waited > 35f && !_exposed)
            {
                // Too short for a person's hands, but maybe not for AutoWalk: look once more with its timing
                // (Minisode 1 map 24, 36,21 and 33,17, on 2026-12-24).
                bool walks = false;
                if (!AutoWalk.On)
                {
                    if (_walker == null || _walkerFrom != _tile) { _walker = Begin(Window, WalkerPace); _walkerFrom = _tile; _search = null; }
                    if (!_walker.Run(Slice)) return;
                    walks = _walker.Found != null;
                    _walker = null;
                }
                WalkOffers += walks ? 1 : 0; WalkOffered = walks;
                if (AutoWalk.On) { AutoWalk.HandOver(null); OfferWalk = false; } // a walk that may cost a hit is the player's to take
                _waiting = _exposed = false; _going = true; _goAt = Time.time; _goUntil = float.MaxValue; WalkOn();
                Say(walks ? F($"The gaps here are too short to walk by hand. <F> walks you through.{Slower} Or go {MapModel.Toward(_path[0].Dir)} when you think it is right. You may be hit once.")
                    : F($"The way is never free for long.{Slower} You may be hit once here. Listen, and go {MapModel.Toward(_path[0].Dir)} when you think it is right."));
            }
        }
        else if (!_going) { _waiting = true; _waitSince = Time.time; _pace = 0; _held = 0; _tried = false; if (!FreeNow()) Say(AutoWalk.On ? Passing : T("Wait.")); }
        else if (Time.time > _goUntil) { _waiting = true; _going = false; _waitSince = Time.time; _tried = false; Say(T("Wait."), leg: true); }
    }

    // Some crossings have no gap at full speed that leaves a person time to react: the five olives of Minisode 1
    // map 24 only ever leave 0.15 s for the first key and 0.1 s for each turn, at 30 percent 0.7 s and 0.35 s
    // (worked out from their rounds, 2026-12-23).
    private static string Slower => ModSettings.ActionSlowest ? "" : T(" The mod settings, <M>, can slow this part down.");

    /// <summary>-moonaccess-nogaps, for DangerTest: no gap among the enemies lasts until "Go".</summary>
    internal static bool NoGaps;

    private static bool Fleeing()
    {
        _nextFlee = Time.time + 0.07f;
        return Dangers.Traffic().Busy(_tile, Time.time, Mathf.Min(Time.time + 0.5f + 0.6f * Scale, (_found?.Go ?? float.MaxValue) + 0.5f));
    }

    /// <summary>An enemy comes to this tile and there is no way through yet: on to a tile that stays free for a while.</summary>
    private static void Flee()
    {
        if (_crossing == null || _crossingFrom != _tile) { _crossing = new Crossing(_tile); _crossingFrom = _tile; }
        var flight = new Crossing.Search(_crossing, _tile, new Dictionary<Vector2Int, int>(), AutoWalk.On ? PaceNow : new Crossing.Pace(0.3f, 0.6f, 0.1f, Scale), _stepTime, 0f, mayStop: true, anyStop: true, lead: AutoWalk.On ? StepLeft : 0f);
        flight.Run(15f);
        // Nowhere to stand for long: then where it takes longest until an enemy comes, and from there on. Going on along
        // the old way led straight into one (Minisode 1 map 30, 25,6, and map 24, 22,22, on 2026-12-23).
        var way = flight.Found ?? (flight.BestFree > Dangers.Traffic().FreeUntil(_tile, Time.time) + 0.3f ? flight.Best : null);
        if (way == null || way.Steps.Count == 0 || new Routes(way.Steps[way.Steps.Count - 1].To).PathTo(_goal!.Stand) is not { } rest)
        {
            _nextFlee = Time.time + 0.1f; // nowhere is better than here
            if (Dangers.Traffic().Busy(_tile, Time.time, Time.time + 0.25f) && Dangers.LetThrough())
            {
                Plugin.Log.LogInfo($"[Guide] no way out at {_tile}, {Time.time:F2}: let through.");
                _waiting = _exposed = _going = false; _found = null; _search = null; _stops.Clear(); _goAt = Time.time; WalkOn();
                string text = T("There is no safe gap here. No enemy can hurt you until the next safe square.");
                Say(AutoWalk.On ? text : $"{text} {F($"Go. {Leg()}")}");
            }
            return;
        }
        _path = way.Steps.Concat(rest).ToList();
        _stops = new HashSet<int> { rest.Count };
        Go();
    }

    /// <summary>For DangerTest: "Go" said so far, and how many of them while news was still being read.</summary>
    internal static int Gos, GosOverNews;
    /// <summary>For DangerTest: waiting for "Go" on a square no enemy comes to.</summary>
    internal static bool WaitsInSafety => On && _waiting && !_exposed;

    private static void Go()
    {
        _waiting = false; _going = true; _found = null; _search = null; _walker = null; _tried = false; WalkOn();
        _goAt = Time.time; _goUntil = Time.time + (Paces[_pace].Latest + 0.1f) * Scale;
        Plugin.Log.LogInfo($"[Guide] go at {_goAt:F2} from {_tile}: {_path.Count} steps, stops at {string.Join(",", _stops.OrderByDescending(n => n))}, step {_stepTime:F3} s, pace {_pace}{(_exposed ? ", exposed" : "")}.");
        Gos++; if (SpeechRouter.NewsSpeaking && !_exposed) GosOverNews++;
        Say(F($"Go {MapModel.Toward(_path[0].Dir)}."), urgent: true, leg: true);
    }

    private static void Replan()
    {
        Replans++;
        Plan(out bool ok);
        _noWay = !ok;
        if (ok) { _noWaySaid = false; _noWayAt = -1f; }
        else if (_noWayAt < 0f) _noWayAt = Time.realtimeSinceStartup;
        _stops.Clear(); _going = false; _nextLook = 0f; _pace = 0; _found = null; _search = null; _walker = null; _tried = false;
        // Left among the enemies, after a hit or off the way: get out from here in the same careful way.
        _exposed = ok && _path.Count > 0 && Dangers.InLane(_tile);
        _waiting = _exposed || (ok && _path.Count > 0 && Throwers.Now != Throwers.State.None); _waitSince = Time.time;
        // A key still down from before a turn stays stopped, unless the new way goes on in that direction. Let go of here,
        // it carried the player on past the turn when someone strolled into the way (map 27, 4,10, 2026-12-25).
        WalkOn();
    }

    /// <summary>Somebody else holds the keys now: what was worked out for the other one's timing does not count any more.</summary>
    internal static void NewWalker()
    {
        if (!On) return;
        _found = null; _search = null;
        if (_waiting) { _pace = 0; _tried = false; _waitSince = Time.time; }
        else if (_going && MapModel.PlayerTile is { } tile && Dangers.InLane(tile)) { _tile = tile; Replan(); }
    }

    /// <summary>The guide is on, and on its way to this one.</summary>
    internal static bool LeadsTo(TileEventBehaviour ev) => On && _goal is { Square: false } && _goal.Events[0] == ev;

    /// <summary>Someone who walks about is not where the way was planned to any more.</summary>
    private static bool WalkedOff(Scanner.Entry e) => e.Kind == Kind.Person && !e.RidesPast && e.SpotPage == Scanner.Entry.NoSpot && e.Events[0].mapTransform.mapPosition != e.Tile;

    private static void Finished(Scanner.Entry goal, RPGDir4 walked)
    {
        if (On && WalkedOff(goal))
        {
            Replan();
            if (_noWay || _path.Count > 0)
            {
                if (_noWay || _path[0].Dir != walked) { _hold = walked; _holdFrame = Time.frameCount; }
                _sayLeg = true;
                return;
            }
        }
        Company.Keep(goal, _tile);
        On = _waiting = _going = _halt = false;
        Arrived = true;
        _goal = null;
        // Somebody walked up to the player, or a scene put them there: whatever key is down now ends here, too.
        _hold = walked != RPGDir4.Undefined ? walked : _hold != RPGDir4.Undefined ? _hold : MapModel.Player!.characterAnimator.GetDirection();
        _holdFrame = Time.frameCount;
        OfferWalk = false;
        if (LeadBack(goal, AutoWalk.On)) return;
        if (AutoWalk.On) AutoWalk.Arrive(goal, () => There(goal));
        else Say(There(goal));
    }

    private static string There(Scanner.Entry goal)
    {
        if (goal.Square)
        {
            string safe = F($"You reached {_backName}, and you are safe here."); // "Go" may have cut off that it was reached
            Dangers.LetSpeak(safe, safe);
            return safe;
        }
        string there = AtGoal(goal, F($"Arrived at {goal.Said}|start of a sentence")), keep = there;
        if (goal.Kind == Kind.Thing && Dangers.InLane(_tile))
        {
            int left = Mathf.FloorToInt((Dangers.Traffic().FreeUntil(_tile, Time.time) - Time.time) / Scale);
            // First of all: said last, "in 5 seconds" was only heard when they were over, and the enemy was there
            // (Minisode 1 map 24, 23,22, whole game of 2026-12-25).
            there = (left is >= 1 and < 15 ? N(left, $"An enemy comes past here in {left} second. ", $"An enemy comes past here in {left} seconds. ") : T("An enemy comes past here. ")) + there;
        }
        Dangers.LetSpeak(there, keep);
        return there;
    }

    private static bool StillOpen()
    {
        // A jump is walked against, so its first step is refused all along.
        // Who strolls about further on has moved by the time a waiting player may go.
        foreach (var s in _path.Take(_waiting ? 3 : 12))
            if ((s.On != s.From && MapModel.CanPlan(s.From, s.Dir) != StepResult.Open) || (!s.Carries && s.Crosses.Count == 0 && Dangers.Spikes(s.On))) return false;
        return true;
    }

    // Spoken by the guide as the player walks.
    /// <param name="leg">Only of use to somebody holding the keys: not said while AutoWalk does.</param>
    private static void Say(string text, bool urgent = false, bool leg = false)
    {
        if (leg && AutoWalk.On) return;
        if (urgent) Dangers.PutOff();
        SpeechRouter.Direction(text, urgent);
    }
}
