using System.Collections.Generic;
using System.Linq;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Where an enemy that walks a fixed route will be, and when.
///
/// The game keeps every running move route with the command it is at
/// (MoveRouteManager.GetMoveRouteStateData, the public method its save files
/// use). A command starts the moment its step begins, and that is also when
/// mapPosition becomes the next tile (CharacterController.SetMovement,
/// MapTransform.TransitioningToPosition). So from the tile and the command the
/// rest of the round follows: the steps from MoveRouteRunner.Execute, the
/// pauses from the Wait commands. How long one step takes is measured.
///
/// Routes with chance, chasing, jumps or walls in the way are not read here
/// (Read returns false); Dangers then learns the round by watching.
/// </summary>
internal sealed class Patrol
{
    private const float Ahead = MoonAccess.World.Traffic.Ahead + 1f; // seconds that are worked out
    private static readonly List<MoveRouteManagerStateData> _none = new();
    private static List<MoveRouteManagerStateData> _running = _none;
    private static int _frame = -1;
    private static float _frameTime = 1f / 60f;

    private MoveRouteData[]? _route;
    private bool _repeat, _readable;
    private int _index, _told, _since;               // _since: moves seen since it was last in step
    private float _movedAt = -1f, _step, _nextAt;   // when the last step began, how long one takes, when the next is due
    private Vector2Int _at, _nextTile;
    private readonly List<(Vector2Int tile, float from, float to)> _visits = new();
    private readonly HashSet<Vector2Int> _lane = new();

    // Between two steps the game has already counted on to the next command while the event is still on the old square
    // (MoveRouteManager.WaitForMoveRoute, IncrementCurrentMoveRoute: the command itself can run a frame later). Read in
    // that frame, the whole round came out one square off: the player was told to wait for Dr. Watts on a horse where he
    // never passes, and stood there for a minute (map 29, 17,18, whole game of 2026-12-25). A step seen to begin ties the
    // two together: from then on it is known where every command of the round leads.
    private Vector2Int[]? _after; // where each command of a round leads, seen from its start
    private Vector2Int? _home;    // the start of the round, once a step was seen to begin
    private int _readAt = -2;
    /// <summary>Its squares are certain.</summary>
    internal bool Sure => _home != null;
    internal bool Quiet; // for the tests
    /// <summary>Readings with the command ahead of the square, put right (for the tests).</summary>
    internal int PutRight { get; private set; }

    // Something sent off again and again on a route it walks once (the arcade's shots):
    // when it was sent off, and where it was how long after that.
    private readonly List<float> _launches = new();
    private readonly List<(Vector2Int tile, float from, float to)> _flight = new();
    private float _every;
    // All tiles of such a shot's way. _lane only holds what is still ahead of the one in flight: once it was past
    // a tile the guide took that tile for free and sent the player into the next shot (Minisode 1 maps 24 and 25,
    // the hits of 2026-12-23).
    private readonly HashSet<Vector2Int> _line = new();
    // The game takes a shot away before its route ends (map 25 event 21: "Wait 0.6s", then it is put elsewhere),
    // and it flies slower than its speed says at the start (0.128 s a tile, not 0.095). So the last three flights
    // are kept as they were seen: tiles none of them came to are never reached, and safe to stand on.
    private MoveRouteData[]? _shotRoute;
    private readonly List<List<(Vector2Int tile, float from, float to)>> _flights = new();
    private readonly List<(Vector2Int tile, float at)> _flown = new(); // the one in the air: tile, and how long after it was sent off
    private bool _flying;
    private int _shots;
    // Shots the mod holds back (Dangers.Hold): the coming launches that will not happen, and whether the last one did not.
    private int _holds;
    private bool _heldLast;
    private Vector2Int _from;                        // where a shot is sent off
    private const float Again = 6.5f; // longer than the longest time between two shots that counts as a rhythm (Launch)
    private bool Shooting => Dangers.Arcade && _launches.Count > 0 && _line.Count > 1 && Time.time < _launches[_launches.Count - 1] + Again;

    /// <summary>Steps that went where and when they were expected, and those that did not (for the test).</summary>
    internal int Right { get; private set; }
    internal int Wrong { get; private set; }
    internal float Worst { get; private set; }

    /// <summary>Its times are known, not only its tiles.</summary>
    internal bool Synced => _movedAt >= 0f;
    internal bool Lane(Vector2Int tile) => Shooting ? _line.Contains(tile) : _lane.Contains(tile);
    internal IReadOnlyCollection<Vector2Int> Tiles => _lane;
    /// <summary>Seconds one whole round takes, or 0.</summary>
    internal float RoundTime { get; private set; }

    /// <summary>Follow the enemy; call every frame. False when it has no route that can be worked out.</summary>
    internal bool Read(TileEventBehaviour ev, Vector2Int at)
    {
        if (Time.frameCount != _frame)
        {
            _frame = Time.frameCount;
            _frameTime = Mathf.Lerp(_frameTime, Mathf.Min(Time.deltaTime, 0.1f), 0.05f);
            _running = GameManagementBehaviour<MoveRouteManager>.HasInstance()
                ? GameManagementBehaviour<MoveRouteManager>.Instance.GetMoveRouteStateData().moveRouteControllerStateData ?? _none : _none;
        }
        int found = _running.FindIndex(r => r.moveRoute.targetEventType == TargetEventType.Self ? r.startedEventId == ev.eventId
            : r.moveRoute.targetEventType == TargetEventType.Other && r.moveRoute.targetEvent == ev.eventId);
        if (found < 0)
        {
            _route = null; _at = at;
            return Shooting || (_every > 0f && Time.time < _launches[_launches.Count - 1] + 1.5f * _every);
        }
        var now = _running[found];
        if (now.moveRoute.moveRouteData != _route)
        {
            _route = now.moveRoute.moveRouteData; _repeat = now.moveRoute.repeatAction;
            _readable = ev.eventStateData.through && _route.All(c => Known(c.commandType));
            _index = now.currentCommandIndex; _at = at; _movedAt = -1f; _step = 0f;
            _after = null; _home = null;
            if (_readable && _repeat && !_route.Any(c => c.commandType == MoveRouteCommandType.TeleportTo))
            {
                var sum = Vector2Int.zero;
                var after = _route.Select(c => sum += Delta(c.commandType)).ToArray();
                if (sum == Vector2Int.zero) _after = after; // only a round that ends where it began
            }
            if (_readable) Work(ev);
            if (_readable && !_repeat) Launch(); else { _launches.Clear(); _line.Clear(); _every = 0f; }
            if (!Quiet) Plugin.Log.LogInfo($"[Patrol] {ev.eventId} at {at}, command {_index}{(_repeat ? "" : ", once")}{(_readable ? "" : ", not readable")}: {string.Join(" ", _route.Select(c => c.commandType == MoveRouteCommandType.Wait ? $"Wait{c.floatValue:F2}" : c.commandType.ToString()))}");
        }
        if (!_readable) return false;
        _index = now.currentCommandIndex;
        bool watched = Time.frameCount - _readAt <= 1; // a change of square then is a step that has just begun
        _readAt = Time.frameCount;
        if (_after != null && _index < _after.Length)
        {
            if (at != _at && watched) _home = at - _after[_index];
            else if (_home is { } home && home + _after[_index] != at)
                for (int k = 1; k <= 3; k++)
                {
                    int before = (_index - k + _after.Length) % _after.Length;
                    if (home + _after[before] != at) continue;
                    _index = before; PutRight++;
                    break;
                }
        }
        if (at != _at)
        {
            if (!_repeat && _flying)
            {
                float since = Time.time - _launches[_launches.Count - 1];
                if (Mathf.Abs(at.x - _at.x) + Mathf.Abs(at.y - _at.y) > 2) { _flying = false; Landed(since); } // taken away
                else _flown.Add((at, since));
            }
            float time = Time.time;
            if (_movedAt >= 0f)
            {
                float late = time - _nextAt;
                if (at == _nextTile && Mathf.Abs(late) < 0.2f) Right++; else Wrong++;
                if (at == _nextTile) Worst = Mathf.Max(Worst, Mathf.Abs(late));
                float took = time - _movedAt - (_nextAt - _movedAt - _step);
                // The first step of a route can take half its time (0.19 s instead of 0.37 on Minisode 1 map 30).
                if (at == _nextTile && _since > 1 && took > 0.03f && took < 1.5f) _step = Mathf.Lerp(_step, took, 0.3f);
            }
            _since = _movedAt >= 0f ? _since + 1 : 1;
            _at = at; _movedAt = time;
            Work(ev);
            if (_told++ < 3) Plugin.Log.LogInfo($"[Patrol] {ev.eventId} came to {at} at {time:F2}, command {_index}, step {_step:F3}, next {_nextTile} at {_nextAt:F2}, {Right} right, {Wrong} wrong.");
        }
        else if (_movedAt >= 0f && Time.time > _nextAt + 0.35f && _nextAt > 0f) { if (_told++ < 3) Plugin.Log.LogInfo($"[Patrol] {ev.eventId} held up at {at}, {Time.time:F2}, due {_nextAt:F2}"); _movedAt = -1f; Work(ev); } // held up: wait for its next step
        return true;
    }

    /// <summary>The next shots stay away, if this is something that is sent off in a known rhythm.</summary>
    internal bool Hold(int shots)
    {
        if (_every <= 0f || !Shooting) return false;
        _holds = Mathf.Max(_holds, shots);
        return true;
    }

    /// <summary>It is about to be sent off from there: true when this shot is held back. The rhythm goes on.</summary>
    internal bool HeldBack(Vector2Int from)
    {
        if (_holds <= 0 || from != _from) return false;
        _holds--; _heldLast = true; _flying = false;
        _launches.Add(Time.time);
        if (_launches.Count > 4) _launches.RemoveAt(0);
        return true;
    }

    private void Launch()
    {
        _launches.Add(Time.time); _heldLast = false; _from = _at;
        if (_launches.Count > 4) _launches.RemoveAt(0);
        _flight.Clear();
        // The game may hand out a fresh copy of the same route for every shot: compare what is in it.
        if (_shotRoute == null || !_route.Select(c => (c.commandType, c.vector2IntValue)).SequenceEqual(_shotRoute.Select(c => (c.commandType, c.vector2IntValue)))) { _shotRoute = _route; _flights.Clear(); }
        _flying = true;
        _flown.Clear(); _flown.Add((_at, 0f));
        _line.Clear();
        if (_flights.Count > 0)
        {
            foreach (var g in _flights.SelectMany(f => f).GroupBy(v => v.tile))
            {
                _line.Add(g.Key);
                _flight.Add((g.Key, g.Min(v => v.from) - 0.02f, g.Max(v => v.to) + 0.02f));
            }
        }
        else
            foreach (var v in _visits)
            {
                _line.Add(v.tile);
                if (v.to < float.MaxValue) _flight.Add((v.tile, v.from - Time.time, v.to - Time.time));
            }
        int n = _launches.Count;
        float last = n > 2 ? _launches[n - 1] - _launches[n - 2] : 0f;
        _every = n > 2 && last < 6f && Mathf.Abs(last - (_launches[n - 2] - _launches[n - 3])) < 0.25f ? (_launches[n - 1] - _launches[0]) / (n - 1) : 0f;
        if (_shots++ < 5) Plugin.Log.LogInfo($"[Patrol] shot {_shots}, every {_every:F2} s, line {string.Join(" ", _flight.Select(v => $"{v.tile.x},{v.tile.y}@{v.from:F2}-{v.to:F2}"))}.");
    }

    /// <summary>A flight is over: keep where it was, and when.</summary>
    private void Landed(float since)
    {
        var seen = new List<(Vector2Int tile, float from, float to)>();
        for (int i = 0; i < _flown.Count; i++) seen.Add((_flown[i].tile, _flown[i].at, i + 1 < _flown.Count ? _flown[i + 1].at : since));
        // It had nearly come to the next tile: another time it may get there.
        int n = _flown.Count;
        if (n > 1 && since - _flown[n - 1].at > 0.5f * (_flown[n - 1].at / (n - 1))) seen.Add((2 * _flown[n - 1].tile - _flown[n - 2].tile, since, since + 0.05f));
        _flights.Add(seen);
        if (_flights.Count > 3) _flights.RemoveAt(0);
    }

    /// <summary>Put where it will be into the plan of the next seconds.</summary>
    internal void Enter(Traffic traffic)
    {
        if (_every > 0f)
        {
            float last = _launches[_launches.Count - 1];
            for (int k = _heldLast ? 1 : 0; last + k * _every < traffic.Until; k++)
                if (k == 0 || k > _holds) foreach (var v in _flight) traffic.Add(v.tile, last + k * _every + v.from - 0.02f * k, last + k * _every + v.to + 0.02f * k);
            return;
        }
        if (Shooting)
        {
            // Its rhythm is not known yet: the next shot can come at any time.
            foreach (var tile in _line) traffic.Add(tile, 0f, float.MaxValue);
            return;
        }
        if (_movedAt < 0f)
        {
            // Not seen moving yet: any tile of its round, unless its route has no steps at all.
            foreach (var tile in _lane) traffic.Add(tile, 0f, float.MaxValue);
            return;
        }
        foreach (var v in _visits)
        {
            float doubt = 0.01f * Mathf.Max(0f, v.from - Time.time);
            traffic.Add(v.tile, v.from - doubt, v.to < float.MaxValue ? v.to + doubt : v.to);
        }
    }

    private static bool Known(MoveRouteCommandType c) => c is not (MoveRouteCommandType.None or MoveRouteCommandType.MoveAtRandom or MoveRouteCommandType.MoveTowardPlayer
        or MoveRouteCommandType.MoveAwayFromPlayer or MoveRouteCommandType.OneStepForward or MoveRouteCommandType.OneStepBackward or MoveRouteCommandType.Jump);

    private static Vector2Int Delta(MoveRouteCommandType c) => c switch
    {
        MoveRouteCommandType.MoveDown => new(0, 1),
        MoveRouteCommandType.MoveUp => new(0, -1),
        MoveRouteCommandType.MoveLeft => new(-1, 0),
        MoveRouteCommandType.MoveRight => new(1, 0),
        MoveRouteCommandType.MoveLowerLeft => new(-1, 1),
        MoveRouteCommandType.MoveLowerRight => new(1, 1),
        MoveRouteCommandType.MoveUpperLeft => new(-1, -1),
        MoveRouteCommandType.MoveUpperRight => new(1, -1),
        _ => default,
    };

    /// <summary>MoveRouteManager.GetAutonomousWaitTime: a pause before every command of a slow mover.</summary>
    private static float Pause(MoveFrequency f) => Mathf.Max(0, 5 - (int)f) * 0.5f; // the arcade's enemies have 6: no pause

    private void Work(TileEventBehaviour ev)
    {
        _visits.Clear(); _lane.Clear();
        _nextAt = 0f; _nextTile = _at;
        var route = _route!;
        if (_step <= 0f)
        {
            // MoveRouteRunner.GetResultFromWaitTime and MoveRouteManager.WaitForMoveRoute: whole frames.
            float t = 1f / ev.characterController.calculatedMoveSpeed - 1f / 60f;
            _step = Mathf.Max(1f, Mathf.Ceil(t / _frameTime)) * _frameTime;
        }
        float start = _movedAt >= 0f ? _movedAt : Time.time, time = start, came = start, step = _step;
        var freq = ev.eventStateData.moveFrequency;
        var speed = ev.eventStateData.moveSpeed;
        var tile = _at;
        _lane.Add(tile);
        bool stopped = false;
        int i = _index, rounds = 0;
        float began = 0f;
        // The command it is at has begun; what is left of it is its time.
        time += Length(route[i], step, freq, ref speed, ref step, ref freq);
        for (int n = 0; n < 4000; n++)
        {
            if (++i >= route.Length)
            {
                if (!_repeat) { stopped = true; break; }
                i = 0; rounds++;
                if (rounds == 1) began = time; else if (rounds == 2) RoundTime = time - began;
            }
            if (rounds > 1 && time > start + Ahead) break;
            var c = route[i];
            var to = c.commandType == MoveRouteCommandType.TeleportTo ? c.vector2IntValue : tile + Delta(c.commandType);
            if (to != tile)
            {
                time += Pause(freq);
                if (_nextAt <= 0f) { _nextAt = time; _nextTile = to; }
                if (came < start + Ahead) _visits.Add((tile, came, time));
                tile = to; came = time;
                _lane.Add(tile);
                time += Length(c, step, MoveFrequency.Highest, ref speed, ref step, ref freq);
            }
            else time += Length(c, step, freq, ref speed, ref step, ref freq);
        }
        _visits.Add((tile, came, stopped ? float.MaxValue : Mathf.Max(time, came)));
    }

    private static float Length(MoveRouteData c, float oneStep, MoveFrequency pause, ref MoveSpeed speed, ref float step, ref MoveFrequency freq)
    {
        float before = Pause(pause);
        switch (c.commandType)
        {
            case MoveRouteCommandType.Wait: return before + Mathf.Max(c.floatValue, 0f) + _frameTime * 0.5f;
            case MoveRouteCommandType.Script: return before;
            case MoveRouteCommandType.ChangeSpeed:
                step *= RPGMakerUtils.GetMoveSpeedEnumMultiplier(speed) / RPGMakerUtils.GetMoveSpeedEnumMultiplier(c.speedValue);
                speed = c.speedValue;
                return before + _frameTime;
            case MoveRouteCommandType.ChangeFrequency: freq = c.frequencyValue; return before + _frameTime;
        }
        var d = Delta(c.commandType);
        return d == default ? before + _frameTime : before + oneStep * d.magnitude;
    }
}
