using System;
using System.Collections.Generic;
using System.Linq;
using MoonAccess.Describe;
using MoonAccess.Speech;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MoonAccess.World;

/// <summary>
/// Browse what is on the map, and ask where you are. Keys (none are used by
/// the game, from its own binding table; Ctrl, Alt and Shift are, so no
/// key needs a modifier):
///   Page Down / Page Up   next / previous item
///   End / Home            next / previous category
///   K                     say the chosen item again, from where you are now;
///                         in dialogue and menus, the last line
///   C                     where am I
///   N                     say the whole way to the chosen item
///   G                     guided walking to it, on or off
///   O                     wall tones on or off
/// They work while the player has control (the game's own CanAcceptInput).
/// In scenes and conversations Page Down and Page Up go through the people
/// on the screen (Sight.Around). Controller buttons: Pad.cs.
/// </summary>
internal static class Scanner
{
    internal sealed class Entry
    {
        internal Kind Kind;
        internal string Name = "";      // English, as the code compares it
        internal string Said => T(Name);
        internal List<TileEventBehaviour> Events = new();
        internal Vector2Int Tile;      // where the thing is
        internal Vector2Int Stand;     // where to stand to use it
        internal bool Silent;          // a person the player cannot talk to now
        internal bool Sealed;          // no floor beside it at all, from anywhere
        internal bool WatchOnly => (Silent || Sealed) && Steps < 0; // in view, but nobody can walk up to it
        internal bool Hurts => Events.Any(Dangers.Walks); // an enemy walking its round: nothing to walk to
        internal int Steps = -1;       // walking distance to Stand; -1 = no way there
        // A names-file "spot": listed while its event is on this page, -1 being no page at all (map 41,
        // the lift platform switched off). NoSpot for everything else.
        internal const int NoSpot = int.MinValue;
        internal int SpotPage = NoSpot;
        internal bool Square;          // only a place to stand, with no event of its own: the way back to safety (Guide.LeadBack)
        internal Vector2Int At => Square ? Tile : Events[0].mapTransform.mapPosition;
        internal bool RidesPast;       // goes round a loop and acts on touch: stand on the loop and wait (Riders)
    }

    /// <summary>Is the thing still there to go to? A spot stays while its event waits on its page.</summary>
    internal static bool Present(Entry e)
    {
        if (e.Square) return true;
        var ev = e.Events[0];
        if (e.SpotPage == Entry.NoSpot) return EventInfo.Classify(ev, out _, out _);
        return ev != null && ev.enabled && ev.gameObject.activeInHierarchy && EventInfo.Page(ev) == e.SpotPage;
    }

    private static readonly (string name, Kind? kind)[] Categories =
    {
        (K("Everything"), null), (K("People"), Kind.Person), (K("Exits"), Kind.Exit), (K("Things"), Kind.Thing), (K("Story triggers"), Kind.Story),
    };

    private static int _category;
    private static int _selectedEvent = -1;
    private static int _map = -1;

    internal static void Tick()
    {
        if (Pad.Pressed() is { } button) OnKey(button);
        var kb = Keyboard.current;
        if (kb == null) return;
        foreach (var key in new[] { Key.PageDown, Key.PageUp, Key.End, Key.Home, Key.K, Key.C, Key.O, Key.N, Key.G, Key.F })
            if (KeyLayout.Pressed(kb, key)) OnKey(key);
    }

    internal static void OnKey(Key key)
    {
        Speech.CutCheck.Key();
        if (MenuNarrator.Typing) return;
        if (DialogueNarrator.Showing) { if (key == Key.K) DialogueNarrator.Repeat(); else LookAround(key); return; }
        if (MenuNarrator.Showing) { if (key == Key.K) MenuNarrator.Repeat(); return; }
        if (PuzzleNarrator.Playing) { PuzzleNarrator.OnKey(key); return; }
        if (MapModel.Map == null || MapModel.Player == null) return;
        if (!MapWatcher.PlayerHasControl()) { LookAround(key); return; }
        try
        {
            if (_map != MapModel.Map.mapId) { _map = MapModel.Map.mapId; _selectedEvent = -1; _category = 0; }
            switch (key)
            {
                case Key.PageDown: Move(1); break;
                case Key.PageUp: Move(-1); break;
                case Key.End: MoveCategory(1); break;
                case Key.Home: MoveCategory(-1); break;
                case Key.K: Repeat(); break;
                case Key.C: SpeechRouter.Speak(WhereAmI()); break;
                case Key.O: WallTones.Toggle(); break;
                case Key.N: Route(); break;
                case Key.G: if (Guide.Next(Chosen()) is { } next) Guide.Begin(next); else Guide.Toggle(Guide.On ? null : Chosen()); break;
                case Key.F: AutoWalk.Toggle(AutoWalk.On ? null : Chosen()); break;
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Scanner] {key}: {ex}"); }
    }

    private static void LookAround(Key key)
    {
        if (MapModel.Map == null || key is not (Key.PageDown or Key.PageUp)) return;
        try { Sight.Around(key == Key.PageDown ? 1 : -1); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Scanner] {ex}"); }
    }

    private static List<Entry> InCategory(List<Entry> all) =>
        Categories[_category].kind is { } k ? all.Where(e => e.Kind == k).ToList() : all.Where(e => e.Kind != Kind.Story && !e.Silent && !e.Hurts).ToList();

    private static void Move(int by)
    {
        var list = InCategory(Build());
        if (list.Count == 0)
        {
            // Story triggers are kept out of Everything; say when they are all there is.
            int story = _category == 0 ? Build().Count(e => e.Kind == Kind.Story) : 0;
            SpeechRouter.Speak(story > 0 ? F($"{T(Categories[_category].name)}: nothing here. Story triggers: {story}. <press End> to hear them.") : F($"{T(Categories[_category].name)}: nothing here."));
            return;
        }
        int i = list.FindIndex(e => e.Events.Any(x => x.eventId == _selectedEvent));
        i = i < 0 ? (by > 0 ? 0 : list.Count - 1) : (i + by + list.Count) % list.Count;
        _selectedEvent = list[i].Events[0].eventId;
        SpeechRouter.Speak($"{Describe(list[i])} {Of(i + 1, list.Count)}");
    }

    private static void MoveCategory(int by)
    {
        var all = Build();
        for (int n = 0; n < Categories.Length; n++)
        {
            _category = (_category + by + Categories.Length) % Categories.Length;
            var list = InCategory(all);
            if (list.Count == 0) continue;
            _selectedEvent = list[0].Events[0].eventId;
            SpeechRouter.Speak($"{T(Categories[_category].name)}, {list.Count}. {Describe(list[0])}");
            return;
        }
        SpeechRouter.Speak(T("Nothing to list on this map."));
    }

    private static void Repeat()
    {
        var e = Chosen();
        SpeechRouter.Speak(e != null ? Describe(e, looks: true) : T(NothingChosen));
    }

    private static Entry? Chosen() => Build().FirstOrDefault(x => x.Events.Any(v => v.eventId == _selectedEvent));

    private static void Route()
    {
        if (Guide.On) { Guide.Again(); return; }
        var e = Chosen();
        if (e == null) SpeechRouter.Speak(T(NothingChosen));
        else Guide.Review(e);
    }

    /// <summary>What to try when there is no way: some ways open only once a scene has played (map 2, the doctor calls you back before the stairs).</summary>
    internal static string Hint()
    {
        int n = Build().Count(e => e.Kind == Kind.Story && e.Steps >= 0);
        return n == 0 ? "" : N(n, $" A story trigger may open the way. The list has one, under Story triggers.", $" A story trigger may open the way. The list has {n}, under Story triggers.");
    }

    internal static readonly string NothingChosen = K("Nothing chosen. <press PageDown> to look around.");

    /// <param name="looks">Also how a person stands and looks.</param>
    internal static string Describe(Entry e, bool looks = false)
    {
        var from = MapModel.PlayerTile ?? Vector2Int.zero;
        string where = Offset(from, e.Tile);
        string look = e.Kind == Kind.Person && !e.Hurts && (looks || e.WatchOnly) ? " " + Sight.Look(e.Events[0]) : "";
        string reach = e.WatchOnly ? T("Out of reach, you can only look.") : e.Steps < 0 ? T("No way there from here.")
            : e.Steps == 0 ? (e.Stand == e.Tile ? T("You are on it.") : T("Next to you."))
            : Guide.Count(e.Steps);
        string name = e.Hurts ? F($"{e.Said}, an enemy that hurts you") : e.Silent && !e.WatchOnly ? F($"{e.Said}, nothing to say") : e.Said;
        return ((where.Length > 0 ? $"{name}. {where}. {reach}" : $"{name}. {reach}") + look).TrimEnd();
    }

    internal static string Offset(Vector2Int from, Vector2Int to)
    {
        return MapModel.Offset(from, to);
    }

    /// <summary>Everything worth listing now, nearest first, things with no way there last.</summary>
    internal static List<Entry> Build() => MapModel.PlayerTile is { } t ? Build(t) : new List<Entry>();

    /// <summary>
    /// The claimed standing tile is on the thing, or beside it with the step
    /// onto it refused, or beside a tile that moves the player on at once, so
    /// nobody can stay on it (the guide then says "Walk right into it").
    /// </summary>
    internal static bool StandIsRight(Entry e) => e.Steps < 0 || e.RidesPast || e.Stand == e.Tile
        || ((e.Stand - e.Tile).sqrMagnitude == 1
            && (MapModel.CanStep(e.Stand, MapModel.DirOf(e.Tile - e.Stand)) != StepResult.Open || Pushes.Find().ContainsKey(e.Tile)));

    /// <param name="everyone">Test: also people too far from the floor to be listed.</param>
    internal static List<Entry> Build(Vector2Int start, bool everyone = false)
    {
        var result = new List<Entry>();
        var map = MapModel.Map;
        if (map == null) return result;
        var routes = new Routes(start);
        List<Func<Vector2Int, bool>>? exits = null;
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || !EventInfo.Classify(ev, out var kind, out var name)) continue;
            var tile = ev.mapTransform.mapPosition;
            if (!MapModel.InBounds(tile)) continue;
            var e = new Entry { Kind = kind, Name = name, Tile = tile, Stand = tile, Silent = kind == Kind.Person && !EventInfo.Usable(ev) };
            e.Events.Add(ev);
            if (kind == Kind.Exit && EventInfo.Graphic(ev).StartsWith("direction arrows")) FollowArrow(e, ev, exits ??= EventInfo.ExitLines(), routes);
            FindStand(e, routes);
            e.Sealed = e.Steps < 0 && !MapModel.Dirs.Any(d => MapModel.InBounds(MapModel.Step(tile, d)) && CanEnter(MapModel.Step(tile, d)));
            // One thing can cover several tiles, each its own event; but two neighbours that say
            // different things are two things (the books in the study, map 3).
            var says = kind == Kind.Person ? "" : EventInfo.Says(ev);
            var same = kind == Kind.Person ? null : result.FirstOrDefault(r => r.Kind == kind && r.Name == name
                && r.Events.Any(x => (x.mapTransform.mapPosition - tile).sqrMagnitude == 1) && (says.Length == 0 || EventInfo.Says(r.Events[0]) is var had && (had.Length == 0 || had == says)));
            if (same == null) { result.Add(e); continue; }
            same.Events.Add(ev);
            if (e.Steps >= 0 && (same.Steps < 0 || e.Steps < same.Steps)) { same.Tile = e.Tile; same.Stand = e.Stand; same.Steps = e.Steps; }
        }
        // Squares the story waits for you to reach (names file "spot" lines).
        foreach (var s in Catalogue.Spots(map.mapId))
        {
            var ev = map.tileEvents.FirstOrDefault(x => x != null && x.eventId == s.ev);
            if (ev == null || !ev.enabled || !ev.gameObject.activeInHierarchy || EventInfo.Page(ev) != s.page || !MapModel.InBounds(s.at)) continue;
            var e = new Entry { Kind = Kind.Story, Name = s.name, Tile = s.at, Stand = s.at, SpotPage = s.page };
            e.Events.Add(ev);
            FindStand(e, routes);
            result.Add(e);
        }
        // People with nothing to say are listed where the player can meet them,
        // and those nobody can walk up to while the screen shows them (River in
        // front of the altar, map 47). Unused characters and things are parked in
        // the map's outer rows or in the black outside a room (map 36, the flowers).
        if (!everyone) result.RemoveAll(e => e.WatchOnly ? !Sight.InView(e.Events[0]) : e.Silent && AtRim(e.Tile, map.size));
        return result.OrderBy(e => e.Hurts).ThenBy(e => e.Silent).ThenBy(e => e.Steps < 0).ThenBy(e => e.Steps)
            .ThenBy(e => (e.Tile - start).sqrMagnitude).ThenBy(e => e.Events[0].eventId).ToList();
    }

    private static bool AtRim(Vector2Int t, Vector2Int size) => t.x <= 0 || t.y <= 0 || t.x >= size.x - 1 || t.y >= size.y - 1;

    /// <summary>
    /// An arrow only points the way; the map is left at a row or column
    /// further on. Aim at the walkable tile nearest the arrow, in the
    /// arrow's direction, where the game's own exit rule holds.
    /// </summary>
    private static void FollowArrow(Entry e, TileEventBehaviour ev, List<Func<Vector2Int, bool>> exits, Routes routes)
    {
        var arrow = e.Tile;
        // An arrow whose own page moves the player on to another map is the way out itself: the exit rule
        // beyond it may wait for later (map 39: the arrow at 20,3 leads to the lighthouse; the rule at the
        // top row only once "been to lighthouse"). Aimed past it, the guide went round the arrow and
        // nothing happened.
        var trigger = EventInfo.Trigger(ev);
        if (trigger?.cutsceneParams.cutsceneGraph?.cutsceneScheme?.Commands is { } commands
            && commands.Any(c => c != null && c.page == trigger.cutsceneParams.page && c is TransferPlayerCommand)) return;
        var way = MapModel.Offset(ev.eventStateData.spriteInfo.rpgDir4);
        var best = routes.Tiles.Where(t => Vector2.Dot(t - arrow, way) > 0 && exits.Any(rule => rule(t) && !rule(arrow)))
            .OrderBy(t => Math.Abs(t.x - arrow.x) + Math.Abs(t.y - arrow.y)).ThenBy(t => routes.Cost(t)).Cast<Vector2Int?>().FirstOrDefault();
        if (best is { } b) e.Tile = b;
    }

    /// <summary>
    /// Where to stand: on the tile if the player can walk onto it, else on
    /// the best tile beside it to walk to from which the step onto it is refused. The
    /// game acts on the tile the player faces only when that step is not
    /// allowed (PlayerController.CheckForActionButtonTriggerEvents).
    /// </summary>
    internal static void FindStand(Entry e, Routes routes)
    {
        e.Steps = -1; e.Stand = e.Tile; e.RidesPast = false;
        if (e.Kind == Kind.Person && e.Events.Count > 0 && Riders.Loop(e.Events[0]) is { } loop)
        {
            Vector2Int? near = null;
            foreach (var t in loop) if (routes.Reaches(t) && (near == null || routes.Cost(t) < routes.Cost(near.Value))) near = t;
            if (near is { } n) { e.Stand = n; e.Steps = routes.Steps(n); e.RidesPast = true; return; }
        }
        if (routes.Reaches(e.Tile)) { e.Steps = routes.Steps(e.Tile); return; }
        long best = long.MaxValue;
        RPGDir4? must = null, never = null;
        if (e.Events.Count > 0) EventInfo.Facing(e.Events[0], out must, out never);
        foreach (var d in MapModel.Dirs)
        {
            var beside = MapModel.Step(e.Tile, d);
            if (!routes.Reaches(beside) || routes.Cost(beside) >= best) continue;
            // The player faces the thing from here: the opposite way to d.
            var face = MapModel.DirOf(e.Tile - beside);
            if (must is { } m && face != m || never is { } n && face == n) continue;
            best = routes.Cost(beside); e.Steps = routes.Steps(beside); e.Stand = beside;
        }
    }

    /// <summary>
    /// Test mode: a tile in the biggest connected walking area that touches
    /// something in the list, and the size of that area.
    /// </summary>
    internal static Vector2Int BestStart(out int area)
    {
        var best = Vector2Int.zero;
        area = 0;
        var seen = new HashSet<Vector2Int>();
        foreach (var ev in MapModel.Map!.tileEvents)
        {
            if (ev == null || !EventInfo.Classify(ev, out _, out _)) continue;
            var t = ev.mapTransform.mapPosition;
            // The object's own tile only counts if it can be walked onto.
            foreach (var from in MapModel.Dirs.Select(d => MapModel.Step(t, d)).Concat(new[] { t }))
            {
                if (!MapModel.InBounds(from) || seen.Contains(from) || !CanEnter(from)) continue;
                var r = MapModel.Reachable(from);
                seen.UnionWith(r.Keys);
                if (r.Count > area) { area = r.Count; best = from; }
            }
        }
        return best;
    }

    private static bool CanEnter(Vector2Int t) => MapModel.Dirs.Any(d =>
        MapModel.InBounds(MapModel.Step(t, d)) && MapModel.CanStep(MapModel.Step(t, d), MapModel.DirOf(t - MapModel.Step(t, d))) == StepResult.Open);

    internal static string WhereAmI()
    {
        var map = MapModel.Map!;
        var tile = MapModel.PlayerTile!.Value;
        var parts = new List<string>();
        if (Catalogue.MapName(map.mapId) is { } name) parts.Add(T(name) + ".");
        parts.Add(F($"{tile.x + 1} across, {tile.y + 1} down, on a map {map.size.x} by {map.size.y}."));
        parts.Add(MapModel.FacingWords(MapModel.Player!.characterAnimator.GetDirection()));
        foreach (var d in MapModel.Dirs) parts.Add(MapModel.Look(d, Beside(tile, d)));
        var seen = Build(tile).Where(e => e.WatchOnly).Select(e => e.Said).Distinct().ToList();
        if (seen.Count > 0) parts.Add(F($"In view but out of reach: {string.Join(", ", seen)}."));
        if (MemoryLinks.Now() is { } links) parts.Add(links);
        if (Dangers.Status() is { Length: > 0 } hearts) parts.Add(hearts.Trim());
        if (TimeLine.Now() is { } time) parts.Add(time);
        return string.Join(" ", parts);
    }

    private static string Beside(Vector2Int tile, RPGDir4 dir)
    {
        var next = MapModel.Step(tile, dir);
        if (!MapModel.InBounds(next)) return T("edge of the map");
        var step = MapModel.CanStep(tile, dir);
        foreach (var ev in MapModel.Map!.GetAllTileEvents(next))
            if (EventInfo.Classify(ev, out var kind, out var name) && kind != Kind.Story)
                return step == StepResult.Open ? F($"open, {T(name)}") : T(name);
        return step switch
        {
            StepResult.Open => T("open"),
            StepResult.BlockedByEvent => T("something in the way"),
            _ => T("wall"),
        };
    }
}
