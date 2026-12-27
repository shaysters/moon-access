using System.Collections.Generic;
using System.Linq;
using MoonAccess.Speech;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Main game, map 110 ("John's memories, laid out in a row"): six Johns in a row, each with four mementos
/// at his corners, two squares up or down and two left or right. Pressing Action on a John turns his four
/// mementos round him (the John events 3 to 7 move the corner events 8-11, 16-19, 24/29-31, 32-35, 37-40).
/// The game's hint: two mementos that match have to stand side by side at the edges. The
/// light starts at the very old John on the right; "Imbued meter 0-5~" goes up by one each time it passes
/// to the next John (the checking events 46, 48, 50 and the one at line 165 of the map dump set it to 1-4).
/// The game shows all of this in pictures only, so this says:
/// - which memento is at each corner of a John, when you face him and after he turns them;
/// - which mementos line up between two Johns;
/// - when the light passes on.
/// The memento pictures are one sheet, "Mementos", cut into 16 (Mementos_0 at the top left, row by row;
/// the sprite rectangles read from the game's assets), and each picture was looked at.
/// </summary>
internal static class MementoRow
{
    private static readonly string[] Things =
    {
        K("blue and orange paper rabbit"), K("umbrella"), K("toy platypus"), K("wild flowers"),
        K("jar of olives"), K("note"), K("yellow paper rabbit"), K("toy platypus lying down"),
        K("backpack"), K("Animorphs book"), K("dead squirrel"), K("handbag"),
        K("clock"), K("toy platypus"), K("backpack"), K("soccer ball"),
    };

    private static readonly GameVar Light = new("Imbued meter 0-5~");
    private static int _map = -1, _light = -1, _faced = -1;
    private static float _next;
    private static readonly Dictionary<int, string> _seen = new(); // John's event id → his corners when last said
    private static readonly Dictionary<int, int> _turns = new();   // turns per John since the light last moved (test player)
    private static List<John>? _johns;

    private sealed class John
    {
        internal TileEventBehaviour Ev = null!;
        internal string Name = "";
        internal Vector2Int At;
        internal int[] Corners = new int[4]; // top left, bottom left, top right, bottom right; -1 = none there now
        internal bool Settled => Corners.All(c => c >= 0);
        internal string Key => string.Join(",", Corners);
    }

    internal static void Tick()
    {
        float now = Time.unscaledTime;
        if (now < _next) return;
        _next = now + 0.2f;
        if (MapModel.Map is not { } map) { _map = -1; return; }
        if (map.mapId != _map) { _map = map.mapId; _seen.Clear(); _faced = -1; _light = -1; }

        var johns = _johns = Johns(map);
        if (johns == null) return;

        // The light passing on.
        int light = Light.Get() is { } v ? Mathf.RoundToInt(v.numValue) : 0;
        if (_light >= 0 && light > _light)
        {
            var order = johns.OrderByDescending(j => j.At.x).ToList();
            for (int n = _light + 1; n <= light && n < order.Count; n++)
                Say(F($"The light passes from {T(order[n - 1].Name)} to {T(order[n].Name)}."));
        }
        if (light != _light) _turns.Clear();
        _light = light;

        var faced = Faced(johns);
        // A John who turned his mementos: said once they are all back at the corners.
        foreach (var j in johns.Where(j => j.Settled))
        {
            int id = j.Ev.eventId;
            if (_seen.TryGetValue(id, out var was) && was != j.Key)
            {
                _seen[id] = j.Key;
                _turns[id] = (_turns.TryGetValue(id, out int t) ? t : 0) + 1;
                Say($"{Corners(j)} {Lines(johns, j)}".TrimEnd());
                if (faced == j) _faced = id; // not said again for facing him
                continue;
            }
            _seen[id] = j.Key;
        }

        // Facing a John: his corners, once each time you face him.
        if (faced == null) { _faced = -1; return; }
        if (faced.Ev.eventId == _faced || !faced.Settled) return;
        _faced = faced.Ev.eventId;
        Say($"{Corners(faced)} {Lines(johns, faced)}".TrimEnd());
    }

    /// <summary>The Johns of the row with their corners, or null on any other map.</summary>
    private static List<John>? Johns(MapHandler map)
    {
        var mementos = new Dictionary<Vector2Int, int>();
        var people = new List<TileEventBehaviour>();
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || !ev.enabled || !ev.gameObject.activeInHierarchy || EventInfo.Page(ev) < 0) continue;
            string g = EventInfo.Graphic(ev);
            if (g == "mementos")
            {
                var s = ev.GetComponentInChildren<SpriteRenderer>();
                if (s != null && s.sprite != null && s.sprite.name.StartsWith("Mementos_") && int.TryParse(s.sprite.name.Substring(9), out int i) && i >= 0 && i < Things.Length)
                    mementos[ev.mapTransform.mapPosition] = i;
            }
            else if (g.StartsWith("john ")) people.Add(ev);
        }
        if (mementos.Count < 8) return null;
        var list = new List<John>();
        foreach (var ev in people)
        {
            var at = ev.mapTransform.mapPosition;
            // Only a John with mementos round him (the corners are two squares away).
            if (!mementos.Keys.Any(m => Mathf.Abs(m.x - at.x) <= 2 && Mathf.Abs(m.y - at.y) <= 2)) continue;
            var j = new John { Ev = ev, At = at, Name = EventInfo.Classify(ev, out _, out var n) && n.Length > 0 ? n : K("John") };
            var c = new[] { at + new Vector2Int(-2, -2), at + new Vector2Int(-2, 2), at + new Vector2Int(2, -2), at + new Vector2Int(2, 2) };
            for (int k = 0; k < 4; k++) j.Corners[k] = mementos.TryGetValue(c[k], out int i) ? i : -1;
            list.Add(j);
        }
        return list.Count > 1 ? list : null;
    }

    /// <summary>
    /// Test player only: the John to turn next, by what the mod says, as a player would. The light is at
    /// the n-th John from the right; turn the next one along until a memento matches across the gap, and
    /// after four turns with no match, turn the John the light is at once (the Johns do not lock while the
    /// row is being solved: "light up john", which their last pages wait for, rises only in the final scene).
    /// Null when there is nothing to turn (no row, the light at the end, or a match waiting for the game).
    /// </summary>
    internal static bool Row => _johns != null && MapModel.Map?.mapId == _map && _light >= 0 && _light < 4;

    internal static TileEventBehaviour? TestTarget()
    {
        if (_johns == null || MapModel.Map?.mapId != _map || _light < 0) return null;
        var order = _johns.OrderByDescending(j => j.At.x).ToList();
        if (_light + 1 >= order.Count || _light >= 4) return null;
        John r = order[_light], l = order[_light + 1];
        if (!l.Settled || !r.Settled) return null;
        if ((l.Corners[2] >= 0 && l.Corners[2] == r.Corners[0]) || (l.Corners[3] >= 0 && l.Corners[3] == r.Corners[1])) return null;
        int lt = _turns.TryGetValue(l.Ev.eventId, out int a) ? a : 0;
        if (lt >= 4) { _turns[l.Ev.eventId] = 0; return r.Ev; }
        return l.Ev;
    }

    private static string Corners(John j)
    {
        string Part(int k) => j.Corners[k] >= 0 ? T(Things[j.Corners[k]]) : T("nothing");
        string a = Part(0), b = Part(1), c = Part(2), d = Part(3);
        return $"{T(j.Name)}. " + ModSettings.Directions switch
        {
            1 => F($"West side: north {a}, south {b}. East side: north {c}, south {d}."),
            2 => F($"9 o'clock side: 12 o'clock {a}, 6 o'clock {b}. 3 o'clock side: 12 o'clock {c}, 6 o'clock {d}."),
            _ => F($"Left side: top {a}, bottom {b}. Right side: top {c}, bottom {d}."),
        };
    }

    /// <summary>The mementos that match across the gap on either side of this John.</summary>
    private static string Lines(List<John> johns, John j)
    {
        var parts = new List<string>();
        var left = johns.Where(o => o.At.x < j.At.x).OrderByDescending(o => o.At.x).FirstOrDefault();
        var right = johns.Where(o => o.At.x > j.At.x).OrderBy(o => o.At.x).FirstOrDefault();
        void Pair(John? l, John? r)
        {
            if (l == null || r == null) return;
            if (l.Corners[2] >= 0 && l.Corners[2] == r.Corners[0]) parts.Add(Match(l.Corners[2], l == j ? r : l, top: true));
            if (l.Corners[3] >= 0 && l.Corners[3] == r.Corners[1]) parts.Add(Match(l.Corners[3], l == j ? r : l, top: false));
        }
        Pair(left, j);
        Pair(j, right);
        return string.Join(" ", parts);
    }

    private static string Match(int thing, John other, bool top)
    {
        string what = T(Things[thing]), who = T(other.Name);
        return ModSettings.Directions switch
        {
            1 => top ? F($"Matching {what} with {who}, at the north.") : F($"Matching {what} with {who}, at the south."),
            2 => top ? F($"Matching {what} with {who}, at 12 o'clock.") : F($"Matching {what} with {who}, at 6 o'clock."),
            _ => top ? F($"Matching {what} with {who}, at the top.") : F($"Matching {what} with {who}, at the bottom."),
        };
    }

    private static John? Faced(List<John> johns)
    {
        if (MapModel.PlayerTile is not { } me || MapModel.Player == null) return null;
        int f = Guide.Facing();
        if (f < 0) return null;
        var front = MapModel.Step(me, MapModel.Dirs[f]);
        return johns.FirstOrDefault(j => j.At == front);
    }

    private static void Say(string text)
    {
        Plugin.Log.LogInfo($"[MementoRow] {text}");
        SpeechRouter.Speak(text, interrupt: false);
    }
}
