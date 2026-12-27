using System.Collections.Generic;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// People who go round a fixed loop and act when they touch the player: on the horse
/// ride (map 29) John and River gallop a repeating custom route at about seven squares a
/// second, on EventTouch pages that give the yellow and red memory links. Nobody can catch
/// them, but they pass through the player: CharacterController.CheckForOverlappingEventTouch
/// (CharacterController.cs:335) starts the page when the event steps onto the player's
/// square. So the place to go is any square of the loop, and the player waits there.
/// The loop comes from the running route, as for the arcade's enemies (Patrol).
/// </summary>
internal static class Riders
{
    private static readonly Dictionary<int, Patrol> _patrols = new();
    private static int _map = -1;
    private static float _nextLook;

    /// <summary>
    /// Whoever goes round is watched all the time, not only when the player asks: a step has to be seen to begin before
    /// it is certain which squares belong to the round (Patrol).
    /// </summary>
    internal static void Tick()
    {
        var map = MapModel.Map;
        if (map == null || Dangers.OnThisMap) return; // the enemies there are followed by Dangers
        if (map.mapId != _map || Time.realtimeSinceStartup >= _nextLook)
        {
            _nextLook = Time.realtimeSinceStartup + 0.5f;
            foreach (var ev in map.tileEvents) if (ev != null && ev.enabled) Loop(ev);
        }
        foreach (var (id, p) in _watched) if (id != null) p.Read(id, id.mapTransform.mapPosition);
        if (TestMode.On) Check();
    }

    private static readonly List<(TileEventBehaviour ev, Patrol p)> _watched = new();

    // Test: a look at a rider in passing, as before 2026-12-25, against the one followed all along; and does every
    // rider stay on the squares worked out for them?
    private static float _nextCheck, _nextNote;
    private static int _looks, _off, _seen, _strayed;
    private static void Check()
    {
        float now = Time.realtimeSinceStartup;
        foreach (var (ev, p) in _watched)
            if (ev != null && p.Sure && p.Tiles.Count > 2) { _seen++; if (!p.Lane(ev.mapTransform.mapPosition)) _strayed++; }
        if (now < _nextCheck) return;
        _nextCheck = now + 0.31f;
        foreach (var (ev, p) in _watched)
        {
            if (ev == null || !p.Sure || p.Tiles.Count <= 2) continue;
            var fresh = new Patrol { Quiet = true };
            if (!fresh.Read(ev, ev.mapTransform.mapPosition)) continue;
            _looks++;
            if (!new HashSet<Vector2Int>(fresh.Tiles).SetEquals(p.Tiles)) _off++;
        }
        if (_looks == 0 || now < _nextNote) return;
        _nextNote = now + 20f;
        Plugin.Log.LogInfo($"[Riders] map {_map}: {_looks} looks in passing, {_off} with the round out of place; followed all along: off their round in {_strayed} of {_seen} frames; {string.Join(", ", _watched.ConvertAll(w => $"{w.ev?.eventId} put right {w.p.PutRight}"))}.");
    }

    /// <summary>The squares of its loop, or null when it is not something to wait for.</summary>
    internal static IReadOnlyCollection<Vector2Int>? Loop(TileEventBehaviour ev)
    {
        var map = MapModel.Map;
        if (map == null || ev == null) return null;
        if (map.mapId != _map) { _patrols.Clear(); _watched.Clear(); _map = map.mapId; }
        var t = EventInfo.Trigger(ev);
        if (t == null || t.triggerType != RPGCutsceneTriggerType.EventTouch || !ev.eventStateData.through) return null;
        if (!_patrols.TryGetValue(ev.eventId, out var p)) _patrols[ev.eventId] = p = new Patrol();
        if (!p.Read(ev, ev.mapTransform.mapPosition)) return null;
        if (p.Tiles.Count <= 2) return null;
        if (!_watched.Exists(w => w.ev == ev)) _watched.Add((ev, p));
        return p.Tiles;
    }

    /// <summary>How long it can take until it comes by, in seconds, or 0.</summary>
    internal static float Round(TileEventBehaviour ev) => Loop(ev) != null ? _patrols[ev.eventId].RoundTime : 0f;
}
