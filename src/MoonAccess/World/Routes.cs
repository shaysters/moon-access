using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>One key press on a route, and where it really puts the player.</summary>
internal sealed class Step
{
    internal RPGDir4 Dir;            // the arrow key
    internal Vector2Int From, On, To; // before, the tile stepped onto, and where the player comes to rest
    internal RPGDir4 Facing;
    internal bool Jumps;
    internal readonly List<TileEventBehaviour> Crosses = new(); // scenes and doors this sets off
    internal readonly List<TileEventBehaviour> Flips = new();   // jumps that do something else the next time
    /// <summary>The game moves the player on by itself (see Pushes).</summary>
    internal bool Carries => On != To;
    internal bool Slants => Carries && !Jumps && To.x != On.x && To.y != On.y;
}

/// <summary>
/// Ways to walk from one tile to every other tile of the map. Every step
/// is one the game itself allows (MapModel.CanStep), and ends where the game
/// leaves the player: slanted stairs, jumps and walk-through doorways carry
/// the player on (Pushes).
///
/// Walking onto some tiles starts a scene or leaves the map
/// (PlayerController.CheckForOverlappingTouchTriggerEvents, run at the end
/// of every step, PlayerController.cs AtEndPosition). A route goes around
/// those tiles whenever there is any way around, however long, and lists
/// the ones it cannot avoid. Among equal routes, fewest steps wins, then
/// fewest turns.
/// </summary>
internal sealed class Routes
{
    private const int TurnCost = 1, StepCost = 1000;
    private const long TouchCost = 100_000_000L, LeaveCost = 10_000_000_000L;

    internal readonly Vector2Int Start;
    // Best cost to stand on a tile having pressed direction d (0-3) last, and the step that led there.
    private readonly Dictionary<(Vector2Int tile, int dir), (long cost, int steps, int fromDir, Step? step)> _best = new();
    private readonly Dictionary<Vector2Int, int> _bestDir = new();

    /// <summary>Tiles whose touch event would fire when stepped on: event, and whether it leaves the map.</summary>
    internal readonly Dictionary<Vector2Int, (TileEventBehaviour ev, bool leaves)> Touch;
    private readonly Dictionary<Vector2Int, TileEventBehaviour> _pushes;

    internal Routes(Vector2Int start, int facing = -1)
    {
        Start = start;
        Touch = EventInfo.TouchTiles();
        _pushes = Pushes.Find();
        // Tiles that only move the player on are no story to go around.
        foreach (var kv in _pushes)
            if (Touch.TryGetValue(kv.Key, out var same) && same.ev == kv.Value && Pushes.Quiet(kv.Value)) Touch.Remove(kv.Key);
        // Enemies walk on: where one is now says nothing about the way (Guide times the crossing).
        foreach (var tile in Touch.Where(kv => Dangers.Walks(kv.Value.ev)).Select(kv => kv.Key).ToList()) Touch.Remove(tile);
        // Past such a line the player is on the next map, or was turned back: no way leads on from there. Map 38 has
        // two roads that only met along the top row, and the guide led to the turning back again and again (the 2011
        // game's run of 2026-12-24; here the same).
        var exits = EventInfo.ExitLines(ends: true);
        exits.RemoveAll(rule => rule(start));
        var steps = new Dictionary<(Vector2Int, int), Step?>();
        var heap = new Heap();
        _best[(start, facing)] = (0, 0, -1, null);
        _bestDir[start] = facing;
        heap.Push(0, start, facing);
        var done = new HashSet<(Vector2Int, int)>();
        while (heap.Pop(out long cost, out var tile, out int dir))
        {
            if (!done.Add((tile, dir))) continue;
            if (!_bestDir.ContainsKey(tile)) _bestDir[tile] = dir; // popped cheapest first
            if (exits.Any(rule => rule(tile))) continue;
            int n = _best[(tile, dir)].steps;
            for (int d = 0; d < 4; d++)
            {
                if (!steps.TryGetValue((tile, d), out var step)) steps[(tile, d)] = step = Take(tile, MapModel.Dirs[d]);
                if (step == null) continue;
                var next = step.To;
                if (next == start || done.Contains((next, d))) continue;
                if (step.Flips.Any(ev => Used(ev, tile, dir))) continue;
                long c = cost + StepCost + (dir >= 0 && dir != d ? TurnCost : 0);
                foreach (var ev in step.Crosses) c += Touch.TryGetValue(ev.mapTransform.mapPosition, out var t) && t.leaves ? LeaveCost : TouchCost;
                if (Throwers.QuickRow(step.On)) c += TouchCost;
                if (Dangers.Spikes(step.On)) c += 3 * TouchCost;
                if (step.Crosses.Count == 0 && exits.Any(rule => rule(next))) c += LeaveCost;
                if (_best.TryGetValue((next, d), out var old) && old.cost <= c) continue;
                _best[(next, d)] = (c, n + 1, dir, step);
                heap.Push(c, next, d);
            }
        }
    }

    /// <summary>
    /// The way to here has used that jump already, and it does something else by now. The kitchen table
    /// (map 56, event 11) puts the player up on it and, once they are up, down again: read as "up" a second
    /// time it seemed to lead from the table onto the candy cane, and the guide sent the player back down
    /// from right beside it, over and over (curious-main, 2026-12-24).
    /// </summary>
    private bool Used(TileEventBehaviour ev, Vector2Int tile, int dir)
    {
        while (_best[(tile, dir)] is { step: { } step } best)
        {
            if (step.Flips.Contains(ev)) return true;
            tile = step.From; dir = best.fromDir;
        }
        return false;
    }

    /// <summary>What pressing that key on that tile does, or null when the player stays there.</summary>
    internal Step? Take(Vector2Int tile, RPGDir4 dir)
    {
        var next = MapModel.Step(tile, dir);
        if (!MapModel.InBounds(next)) return null;
        var can = MapModel.CanPlan(tile, dir);
        var step = new Step { Dir = dir, From = tile, On = next, To = next, Facing = dir };
        if (can != StepResult.Open)
        {
            // Walking against it starts it (PlayerController.CheckForBlockingTouchTriggerEvents),
            // unless something else is what stands in the way.
            if (!_pushes.TryGetValue(next, out var wall) || can == StepResult.BlockedByPlayer
                || (can == StepResult.BlockedByEvent && wall.CanPassThroughEvent(isPlayerMovement: true))) return null;
            step.On = tile;
            if (!Carry(step, wall, tile) || step.To == tile) return null;
            return step;
        }
        if (_pushes.TryGetValue(next, out var push)) Carry(step, push, next);
        else if (Touch.TryGetValue(next, out var t)) step.Crosses.Add(t.ev);
        return step;
    }

    /// <returns>False when nobody can tell where this ends.</returns>
    private bool Carry(Step step, TileEventBehaviour push, Vector2Int at)
    {
        for (int i = 0; i < 4; i++)
        {
            if (!Pushes.Quiet(push)) step.Crosses.Add(push);
            if (Pushes.Flips(push)) step.Flips.Add(push);
            if (Pushes.After(push, at, step.Facing) is not { } land)
            {
                if (!step.Crosses.Contains(push)) step.Crosses.Add(push);
                return false;
            }
            step.To = land.At; step.Facing = land.Facing; step.Jumps |= land.Jump;
            // The last forced step can start what lies there (PlayerController.AtEndPosition:
            // ReleasePlayerFromMoveRouteIfCompleted, then CheckForOverlappingTouchTriggerEvents).
            if (!land.Fires || land.At == at) return true;
            at = land.At;
            if (!_pushes.TryGetValue(at, out push))
            {
                if (Touch.TryGetValue(at, out var t)) step.Crosses.Add(t.ev);
                return true;
            }
        }
        return false;
    }

    internal bool Reaches(Vector2Int tile) => _bestDir.ContainsKey(tile);
    internal IEnumerable<Vector2Int> Tiles => _bestDir.Keys;
    internal int Steps(Vector2Int tile) => Reaches(tile) ? _best[(tile, _bestDir[tile])].steps : -1;
    internal long Cost(Vector2Int tile) => Reaches(tile) ? _best[(tile, _bestDir[tile])].cost : long.MaxValue;

    /// <summary>The steps to a tile, or null when there is no way.</summary>
    internal List<Step>? PathTo(Vector2Int tile)
    {
        if (!Reaches(tile)) return null;
        var path = new List<Step>();
        int dir = _bestDir[tile];
        while (tile != Start)
        {
            var best = _best[(tile, dir)];
            path.Add(best.step!);
            tile = best.step!.From;
            dir = best.fromDir;
        }
        path.Reverse();
        return path;
    }

    /// <summary>The note of a stretch, which can hold both, in the player's language.</summary>
    internal static string Say(string note) => note.Length == 0 ? "" : note.Replace(" with a jump", T(" with a jump")).Replace(" over a slope", T(" over a slope"));

    /// <summary>Straight stretches of a path, and what the ground does on them.</summary>
    internal static List<(RPGDir4 dir, int steps, string note)> Legs(IEnumerable<Step> path)
    {
        var legs = new List<(RPGDir4 dir, int steps, string note)>();
        foreach (var s in path)
        {
            string note = s.Jumps ? K(" with a jump") : s.Slants ? K(" over a slope") : "";
            if (legs.Count == 0 || legs[legs.Count - 1].dir != s.Dir) { legs.Add((s.Dir, 1, note)); continue; }
            var last = legs[legs.Count - 1];
            legs[legs.Count - 1] = (s.Dir, last.steps + 1, last.note.Contains(note) ? last.note : last.note + note);
        }
        return legs;
    }

    /// <summary>What the path sets off before its last tile, in walking order.</summary>
    internal static List<TileEventBehaviour> Crosses(List<Step> path) => path.Take(path.Count - 1).SelectMany(s => s.Crosses).ToList();

    /// <summary>Touch tiles the route from here to there sets off on the way (for the route test).</summary>
    internal static List<Vector2Int> LastCrossed(Vector2Int from, Vector2Int to)
    {
        var path = new Routes(from, Guide.Facing()).PathTo(to);
        return path == null || path.Count == 0 ? new List<Vector2Int>() : Crosses(path).Select(e => e.mapTransform.mapPosition).ToList();
    }

    private sealed class Heap
    {
        private readonly List<(long cost, long order, Vector2Int tile, int dir)> _a = new();
        private long _order;

        private static bool Less((long cost, long order, Vector2Int, int) a, (long cost, long order, Vector2Int, int) b) =>
            a.cost != b.cost ? a.cost < b.cost : a.order < b.order;

        internal void Push(long cost, Vector2Int tile, int dir)
        {
            _a.Add((cost, _order++, tile, dir));
            int i = _a.Count - 1;
            while (i > 0 && Less(_a[i], _a[(i - 1) / 2])) { (_a[i], _a[(i - 1) / 2]) = (_a[(i - 1) / 2], _a[i]); i = (i - 1) / 2; }
        }

        internal bool Pop(out long cost, out Vector2Int tile, out int dir)
        {
            cost = 0; tile = default; dir = -1;
            if (_a.Count == 0) return false;
            (cost, _, tile, dir) = _a[0];
            _a[0] = _a[_a.Count - 1];
            _a.RemoveAt(_a.Count - 1);
            for (int i = 0; ;)
            {
                int m = i, l = 2 * i + 1;
                if (l < _a.Count && Less(_a[l], _a[m])) m = l;
                if (l + 1 < _a.Count && Less(_a[l + 1], _a[m])) m = l + 1;
                if (m == i) return true;
                (_a[i], _a[m]) = (_a[m], _a[i]);
                i = m;
            }
        }
    }
}
