using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>Which tiles enemies are on, and when, over the next seconds; all known rounds laid out once.</summary>
internal sealed class Traffic
{
    internal const float Ahead = 20f;
    internal readonly float Until = Time.time + Ahead;
    // Per tile, in order of time and without overlaps once it has been asked for.
    private readonly Dictionary<Vector2Int, List<(float from, float to)>> _slots = new();
    private readonly HashSet<Vector2Int> _loose = new();
    internal bool Any => _slots.Count > 0;

    internal void Add(Vector2Int tile, float from, float to)
    {
        if (!_slots.TryGetValue(tile, out var list)) _slots[tile] = list = new List<(float, float)>();
        list.Add((from, to));
        _loose.Add(tile);
    }

    private List<(float from, float to)>? On(Vector2Int tile)
    {
        if (!_slots.TryGetValue(tile, out var list)) return null;
        if (!_loose.Remove(tile)) return list;
        list.Sort((x, y) => x.from.CompareTo(y.from));
        int n = 0;
        for (int i = 1; i < list.Count; i++)
        {
            if (list[i].from <= list[n].to) list[n] = (list[n].from, Mathf.Max(list[n].to, list[i].to));
            else list[++n] = list[i];
        }
        list.RemoveRange(n + 1, list.Count - n - 1);
        return list;
    }

    /// <summary>The first slot that ends after a moment.</summary>
    private static int After(List<(float from, float to)> list, float time)
    {
        int low = 0, high = list.Count;
        while (low < high) { int mid = (low + high) / 2; if (list[mid].to > time) high = mid; else low = mid + 1; }
        return low;
    }

    internal bool Busy(Vector2Int tile, float from, float to)
    {
        if (On(tile) is not { } list) return false;
        if (to > Until) return true;
        int i = After(list, from);
        return i < list.Count && list[i].from < to;
    }

    /// <summary>When the next enemy comes to a tile that is free now.</summary>
    internal float FreeUntil(Vector2Int tile, float from)
    {
        if (On(tile) is not { } list) return Until;
        int i = After(list, from);
        return i < list.Count ? Mathf.Min(Until, list[i].from) : Until;
    }
}

/// <summary>
/// Finds a way across tiles that enemies walk over, in space and time
/// together: which steps, started within the next moment, never share a tile
/// with an enemy. It ends on a later tile of the route that no enemy visits.
/// Where no single dash gets there, it stops in between on tiles that stay
/// free long enough to stand, hear the next "Go" and leave again.
///
/// It looks at every start over the next seconds, not only at leaving now, and
/// a few milliseconds per frame: looking for a start "now" could take 0.8 s,
/// which froze the game and then missed the moments in between (Minisode 1
/// map 25, the hits of 2026-12-23).
/// </summary>
internal sealed class Crossing
{
    private const int MaxSteps = 40, MaxNodes = 30000;

    /// <summary>What is asked of the player.</summary>
    /// <param name="First">Earliest and</param>
    /// <param name="Latest">latest moment the first step may begin after "Go".</param>
    /// <param name="KeyChange">The most it may take to change to another arrow key; it may also take no time.</param>
    internal readonly struct Pace
    {
        internal readonly float First, Latest, KeyChange;
        /// <summary>How much of a second of the game passes in a second of the player's.</summary>
        internal readonly float Scale;
        internal Pace(float first, float latest, float keyChange, float scale = 1f) { First = first * scale; Latest = latest * scale; KeyChange = keyChange * scale; Scale = scale; }
        // What a person needs stays the same when the player slows the game down, so in the game's time it gets shorter.
        // A turn is spoken as the step before it begins. At full speed that step takes 0.2 s; slowed down it takes
        // longer, and more of the change to the other key is done by the time it ends.
        internal Pace At(float scale, float stepTime) =>
            new(First / Scale, Latest / Scale, Mathf.Clamp(KeyChange / Scale + 0.2f - stepTime / scale, 0.05f, KeyChange / Scale), scale);
    }

    private readonly Routes _routes;
    private readonly Dictionary<(Vector2Int, int), Step?> _steps = new();

    internal Crossing(Vector2Int from) => _routes = new Routes(from);

    private sealed class Node
    {
        internal Step? Step;
        internal Node? Before;
        internal bool Stop;             // stand on this tile until Time - First
        internal Vector2Int At;
        internal int Dir = -1, Count, Stops;
        internal float Time, Late;      // the first and the last moment the player can be there
        internal float Go, Leave;       // when "Go" is said at the start, and when it is said again here
    }

    private Step? Take(Vector2Int tile, int dir)
    {
        if (!_steps.TryGetValue((tile, dir), out var s)) _steps[(tile, dir)] = s = _routes.Take(tile, MapModel.Dirs[dir]);
        return s;
    }

    /// <summary>A way that was found: the steps, after how many of them to stand still and until when, the route place it leads to, and when to say "Go".</summary>
    internal sealed class Way
    {
        internal List<Step> Steps = new();
        internal List<int> Stops = new();
        internal List<float> Until = new();   // one for each stop, the last stop first like Stops
        internal int End;
        internal float Go;
        internal Pace Pace;
    }

    /// <summary>One look for a way, done bit by bit.</summary>
    internal sealed class Search
    {
        private readonly Crossing _c;
        private readonly Dictionary<Vector2Int, int> _ends;
        private readonly Pace _pace;
        private readonly float _stepTime;
        private readonly bool _mayStop, _anyStop;
        private readonly float _rest;
        private readonly HashSet<TileEventBehaviour> _through;
        private readonly Traffic _traffic = Dangers.Traffic();
        private readonly SortedDictionary<(float, int), Node> _open = new();
        private readonly HashSet<(Vector2Int, int, int, int)> _seen = new();
        private readonly Dictionary<(Vector2Int, float), float> _stood = new(); // tile and end of its free time: the earliest stop already looked at
        private readonly Dictionary<Vector2Int, bool> _lane = new();
        private int _id, _nodes;
        internal bool Done { get; private set; }
        internal Way? Found { get; private set; }
        /// <summary>For anyStop: the tile that stays free longest, though not long enough to stand on; and until when.</summary>
        internal Way? Best => _best == null ? null : Result(_best, -1, _pace);
        internal float BestFree { get; private set; }
        private Node? _best;
        internal float Spent { get; private set; }

        /// <param name="ends">Tiles that end the crossing, with their place on the route.</param>
        /// <param name="window">"Go" may come from now until this many seconds from now.</param>
        /// <param name="through">What the route sets off anyway, its goal first of all. A heart that lies on an enemy's round
        /// (Minisode 1 map 24, 23,22) was refused as "sets something off", and "Go" never came (2026-12-23).</param>
        /// <param name="rest">A goal on an enemy's round has to stay free this long after the player got there.</param>
        /// <param name="lead">The step before this one goes on for that long: nobody can set out sooner.</param>
        /// <param name="anyStop">Any tile will do that stays free long enough to stand on: the player has to get away from here.</param>
        internal Search(Crossing c, Vector2Int from, Dictionary<Vector2Int, int> ends, Pace pace, float stepTime, float window, bool mayStop, bool anyStop = false, IEnumerable<TileEventBehaviour>? through = null, float rest = 0f, float lead = 0f)
        {
            _rest = rest;
            _c = c; _ends = ends; _pace = pace; _stepTime = stepTime; _mayStop = mayStop; _anyStop = anyStop; _through = new HashSet<TileEventBehaviour>(through ?? Enumerable.Empty<TileEventBehaviour>());
            float now = Time.time, free = _traffic.FreeUntil(from, now);
            if (_traffic.Busy(from, now, now + 0.01f)) free = now;
            for (float go = now + lead; go <= now + lead + window + 0.001f && go + pace.Latest + 0.06f < free; go += 0.1f)
                Push(new Node { At = from, Go = go, Time = go + pace.First, Late = go + pace.Latest });
        }

        private void Push(Node n) => _open.Add((n.Time + n.Stops * 0.8f, _id++), n);
        private bool Lane(Vector2Int tile)
        {
            if (!_lane.TryGetValue(tile, out bool lane)) _lane[tile] = lane = Dangers.InLane(tile);
            return lane;
        }

        /// <summary>Go on for that long; true when there is an answer (Found, or none).</summary>
        internal bool Run(float ms)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!Done)
            {
                if (_open.Count == 0 || _nodes++ > MaxNodes) { Done = true; break; }
                var top = _open.First();
                _open.Remove(top.Key);
                Look(top.Value);
                if ((_nodes & 7) == 0 && clock.Elapsed.TotalMilliseconds > ms) break;
            }
            Spent = Mathf.Max(Spent, (float)clock.Elapsed.TotalMilliseconds);
            return Done;
        }

        private void Look(Node n)
        {
            if (n.Step != null && !n.Stop && _ends.TryGetValue(n.At, out int end) && (_rest <= 0f || !Lane(n.At) || _traffic.FreeUntil(n.At, n.Time) > n.Late + _rest)) { Found = Result(n, end, _pace); Done = true; return; }
            if (_anyStop && n.Stop) { Found = Result(n.Before!, -1, _pace); Done = true; return; }
            for (int d = 0; d < 4; d++)
            {
                if (_c.Take(n.At, d) is not { } s || !s.Crosses.All(_through.Contains)) continue;
                // A safe tile that is not further on the route only leads back to waiting, unless it is a niche beside
                // an enemy's round: the olives of Minisode 1 map 25 (9,26 to 10,36) can only be passed by standing in
                // those (8,29, 11,33 and 8,37), and without them the guide gave up there (2026-12-23).
                if (!_ends.ContainsKey(s.To) && !Lane(s.To) && !(_mayStop && Lane(n.At))) continue;
                if (Arrive(s, d, n.Dir, n.Time, n.Late, n.Count, _pace, _stepTime, _traffic) is not { } t) continue;
                var next = new Node { Step = s, Before = n, At = s.To, Dir = d, Count = n.Count + 1, Stops = n.Stops, Go = n.Go, Time = t.first, Late = t.late };
                if (next.Count < MaxSteps && _seen.Add((s.To, d, Mathf.RoundToInt(next.Time * 10f), Mathf.RoundToInt((next.Late - next.Time) * 10f)))) Push(next);
            }
            if (!_mayStop || n.Step == null || n.Stop || n.Stops >= 8) return;
            // Stand here: the word "Wait" has to be heard first, and then "Go" again.
            float free = _traffic.FreeUntil(n.At, n.Time);
            if (_anyStop && free > BestFree) { BestFree = free; _best = n; }
            if (_anyStop && free < n.Late + 2.5f * _pace.Scale) return;
            float start = Mathf.Ceil((n.Late + 0.3f * _pace.Scale) * 5f) / 5f, stop = free - _pace.Latest - 0.1f;
            if (_stood.TryGetValue((n.At, free), out float before)) stop = Mathf.Min(stop, before - 0.1f);
            if (start >= stop) return;
            _stood[(n.At, free)] = start;
            for (float t = start; t < stop; t += 0.2f)
                Push(new Node { Before = n, Stop = true, At = n.At, Stops = n.Stops + 1, Go = n.Go, Leave = t, Time = t + _pace.First, Late = t + _pace.Latest });
        }
    }

    /// <summary>The first and the last moment the player can be on the next tile, or null when an enemy may be met.</summary>
    private static (float first, float late)? Arrive(Step s, int dir, int before, float go, float late, int count, Pace pace, float stepTime, Traffic traffic)
    {
        bool turn = before >= 0 && before != dir;
        float spare = 0.06f + 0.004f * count;
        if (turn) late += pace.KeyChange;
        // While changing keys the player still stands on this tile.
        if (turn && traffic.Busy(s.From, go - spare, late + spare)) return null;
        float time = s.Carries ? 2.5f * stepTime : stepTime;
        if (traffic.Busy(s.To, go - spare, late + time + spare)
            || (s.On != s.From && s.Carries && traffic.Busy(s.On, go - spare, late + time + spare))) return null;
        return (go + time, late + time);
    }

    /// <summary>With what is known of the enemies now: does a way still work if "Go" is said now?</summary>
    internal static bool Holds(Way way, Vector2Int from, float stepTime)
    {
        var traffic = Dangers.Traffic();
        float now = Time.time, go = now + way.Pace.First, late = now + way.Pace.Latest;
        if (traffic.Busy(from, now, late + 0.06f)) return false;
        int before = -1;
        for (int i = 0; i < way.Steps.Count; i++)
        {
            int dir = System.Array.IndexOf(MapModel.Dirs, way.Steps[i].Dir);
            if (Arrive(way.Steps[i], dir, before, go, late, i, way.Pace, stepTime, traffic) is not { } t) return false;
            (go, late) = t; before = dir;
            int stop = way.Stops.IndexOf(i + 1);
            if (stop < 0) continue;
            float leave = way.Until[stop] + now - way.Go;
            if (traffic.Busy(way.Steps[i].To, go, leave + way.Pace.Latest + 0.06f)) return false;
            go = leave + way.Pace.First; late = leave + way.Pace.Latest; before = -1;
        }
        return true;
    }

    private static Way Result(Node n, int end, Pace pace)
    {
        var way = new Way { End = end, Go = n.Go, Pace = pace };
        for (var at = n; at.Before != null; at = at.Before)
        {
            if (at.Stop) { way.Stops.Add(way.Steps.Count); way.Until.Add(at.Leave); } // counted from the end
            else way.Steps.Add(at.Step!);
        }
        way.Steps.Reverse();
        for (int i = 0; i < way.Stops.Count; i++) way.Stops[i] = way.Steps.Count - way.Stops[i];
        return way;
    }
}
