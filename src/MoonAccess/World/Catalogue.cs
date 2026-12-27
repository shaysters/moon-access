using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace MoonAccess.World;

internal enum Kind { Person, Exit, Thing, Story, Hidden }

/// <summary>
/// Spoken names for maps, events and graphics.
///
/// Names/*.txt (one per game, embedded in the DLL) is hand-written from
/// evidence: the developer's own map names and what each event does (MapDump).
///   map ID NAME            name of a map
///   scene ID TEXT          said on arriving, for story scenes nobody walks in
///   scene ID @EVENT TEXT   said once that event's figure can be seen
///   cue MAP EVENT NUMBER TEXT  said when that command of a scene starts
///   ID EVENTS KIND NAME    events on a map (comma list); KIND is person,
///                          exit, thing, story or hidden
/// Events without a line fall back to their visible graphic, then to a
/// plain description. Names never tell the player more than a sighted
/// player would see.
/// </summary>
internal static class Catalogue
{
    private static readonly Dictionary<int, string> _maps = new();
    private static readonly Dictionary<(int map, int ev), (Kind kind, string name)> _events = new();
    private static readonly HashSet<(int map, int ev)> _always = new();
    private static readonly List<(int map, int ev, int page, UnityEngine.Vector2Int at, string name)> _spots = new();

    internal static IEnumerable<(int ev, int page, UnityEngine.Vector2Int at, string name)> Spots(int map) { Load(); return _spots.Where(s => s.map == map).Select(s => (s.ev, s.page, s.at, s.name)); }

    internal static bool Always(int map, int ev) { Load(); return _always.Contains((map, ev)); }
    private static readonly Dictionary<int, List<(int ev, string text)>> _scenes = new();
    private static readonly Dictionary<(int map, int ev, int number), string> _cues = new();
    private static readonly HashSet<int> _cueMaps = new();
    // "away MAP EV X,Y": while the event stands there it is parked out of the scene, not listed.
    private static readonly HashSet<(int map, int ev, int x, int y)> _away = new();
    // "gone MAP EV/PAGE": on that page there is nothing to see and pressing does nothing the player notices.
    private static readonly HashSet<(int map, int ev, int page)> _gone = new();
    private static bool _loaded;

    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        string product = Application.productName;
        string file = product.EndsWith("Minisode 1") ? "minisode1.txt" : product.EndsWith("Minisode 2") ? "minisode2.txt" : "main.txt";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MoonAccess.Names." + file);
        if (stream == null) { Plugin.Log.LogError($"[Catalogue] {file} is missing from the DLL."); return; }
        using var reader = new StreamReader(stream);
        int n = 0;
        while (reader.ReadLine() is { } line)
        {
            n++;
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            try
            {
                if (line.StartsWith("map "))
                {
                    var p = line.Split(new[] { ' ' }, 3);
                    _maps[int.Parse(p[1])] = p[2];
                    continue;
                }
                // "spot MAP EV/PAGE X,Y Name": a square the story waits for you to reach, watched by an always-running
                // page that compares your position (no object stands there). Listed as a story trigger while that
                // event is on that page. Each one is read from the event's own commands.
                if (line.StartsWith("spot "))
                {
                    var p = line.Split(new[] { ' ' }, 5);
                    var ep = p[2].Split('/');
                    var xy = p[3].Split(',');
                    _spots.Add((int.Parse(p[1]), int.Parse(ep[0]), int.Parse(ep[1]), new UnityEngine.Vector2Int(int.Parse(xy[0]), int.Parse(xy[1])), p[4]));
                    continue;
                }
                if (line.StartsWith("gone "))
                {
                    var p = line.Split(' '); var ep = p[2].Split('/');
                    _gone.Add((int.Parse(p[1]), int.Parse(ep[0]), int.Parse(ep[1])));
                    continue;
                }
                if (line.StartsWith("away "))
                {
                    var p = line.Split(' ');
                    var xy = p[3].Split(',');
                    _away.Add((int.Parse(p[1]), int.Parse(p[2]), int.Parse(xy[0]), int.Parse(xy[1])));
                    continue;
                }
                if (line.StartsWith("cue "))
                {
                    var p = line.Split(new[] { ' ' }, 5);
                    _cues.Add((int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3])), p[4]);
                    _cueMaps.Add(int.Parse(p[1]));
                    continue;
                }
                if (line.StartsWith("scene "))
                {
                    var p = line.Split(new[] { ' ' }, 3);
                    int id = int.Parse(p[1]), ev = -1;
                    string text = p[2];
                    if (text[0] == '@') { int gap = text.IndexOf(' '); ev = int.Parse(text.Substring(1, gap - 1)); text = text.Substring(gap + 1); }
                    if (!_scenes.TryGetValue(id, out var list)) _scenes[id] = list = new();
                    list.Add((ev, text));
                    continue;
                }
                var q = line.Split(new[] { ' ' }, 4);
                // "exit!": listed even while its page has nothing to do yet (a lift platform the game only
                // switches on once you step beside it: Minisode 2 map 39, event 16).
                bool always = q[2].EndsWith("!");
                var kind = (Kind)Enum.Parse(typeof(Kind), q[2].TrimEnd('!'), ignoreCase: true);
                foreach (var ev in q[1].Split(','))
                {
                    _events[(int.Parse(q[0]), int.Parse(ev))] = (kind, q.Length > 3 ? q[3] : "");
                    if (always) _always.Add((int.Parse(q[0]), int.Parse(ev)));
                }
            }
            catch (Exception ex) { Plugin.Log.LogError($"[Catalogue] {file} line {n}: {ex.Message}"); }
        }
        Plugin.Log.LogInfo($"[Catalogue] {file}: {_maps.Count} map names, {_events.Count} events, {_cues.Count} scene cues.");
    }

    internal static bool HasCues(int map) { Load(); return _cueMaps.Contains(map); }
    internal static string? Cue(int map, int ev, int number) { Load(); return _cues.TryGetValue((map, ev, number), out var t) ? t : null; }

    internal static string? MapName(int id) { Load(); return _maps.TryGetValue(id, out var n) ? n : null; }

    private static readonly List<(int ev, string text)> None = new();
    internal static List<(int ev, string text)> Scenes(int id) { Load(); return _scenes.TryGetValue(id, out var l) ? l : None; }

    /// <summary>True while the event stands where the game parks it out of the scene (an "away" line).</summary>
    internal static bool Gone(int map, int ev, int page) { Load(); return _gone.Contains((map, ev, page)); }
    internal static bool Away(int map, int ev, int x, int y) { Load(); return _away.Contains((map, ev, x, y)); }

    internal static bool Event(int map, int ev, out Kind kind, out string name)
    {
        Load();
        bool ok = _events.TryGetValue((map, ev), out var v);
        kind = v.kind; name = v.name ?? "";
        // "Path right" and the like name a way across the screen: said in the chosen direction words.
        if (name.StartsWith("Path ") && name.Substring(5) is "up" or "down" or "left" or "right")
            name = MapModel.PathName(name[5] switch { 'u' => RPGDir4.Up, 'd' => RPGDir4.Down, 'l' => RPGDir4.Left, _ => RPGDir4.Right });
        return ok;
    }

    // Graphic key prefix → what a sighted player sees. First match wins, so
    // longer prefixes come first. Characters the story has not introduced
    // when they first appear get a plain description instead of a name.
    private static readonly (string prefix, string name)[] People =
    {
        // Sheets that hold several different characters: only an entry in
        // the names file can tell who it is (checked against map pictures).
        ("john 2 - teen - chair", "Someone sitting"), ("river 5 - old - poses", "Someone sitting"),
        ("river 5 - old - bed", "Someone"), ("static priest", "Someone"), ("john 1 - boy sit", "Child sitting"),
        ("john 1 boy sit", "Child sitting"), ("dr watts - edge", "Someone"), ("lily - blanket", "Someone"),
        ("dinner sit", "Someone sitting"),
        ("dr rosalene - zombie", "Zombie Dr. Rosalene"), ("silly eva", "Zombie Dr. Rosalene"),
        ("doc roxanne winters", "Dr. Roxanne Winters"), ("doc robert lin", "Dr. Robert Lin"),
        ("doc taima mcmillan", "Dr. Taima McMillan"), ("doc willis mcmillan", "Dr. Willis McMillan"),
        ("doc logan boswell", "Dr. Logan Boswell"), ("doc eddie doyle", "Dr. Eddie Doyle"),
        ("doc lisa vazquez", "Dr. Lisa Vazquez"), ("aaron jones", "Aaron Jones"), ("jamie jones", "Jamie Jones"),
        ("traci r. jones", "Traci Jones"), ("tommy", "Tommy"), ("sarah", "Sarah"),
        ("dr rosalene", "Dr. Rosalene"), ("dr watts", "Dr. Watts"), ("dr. rosalene", "Dr. Rosalene"), ("dr. watts", "Dr. Watts"),
        ("rrr dr watts", "Dr. Watts"), ("rrr dr rosalene", "Dr. Rosalene"),
        // Bystanders in memories are drawn as pale figures without features.
        ("horse run - john", "John on a horse"), ("horse - john", "John on a horse"),
        ("horse run - river", "River on a horse"), ("horse - river", "River on a horse"),
        ("horse run - watts", "Dr. Watts on a horse"), ("static horse walk", "Faceless rider"),
        ("static doctor", "Faceless doctor"), ("doctor", "Doctor"), ("lily", "Lily"),
        ("children piano", "Children at the piano"),
        ("john 1", "Boy"), ("john 2", "John, as a teenager"), ("john 3", "John, as a young man"),
        ("john 4", "John, middle-aged"), ("john 5", "John, older"), ("john 6", "John, very old"),
        ("joey 1", "Boy"), ("joey 2", "Teenage boy"), ("joey", "Man"),
        ("river 1", "Girl"), ("river 2", "Teenage girl"), ("river", "River"),
        ("static nicolas", "Nicolas"), ("static isabelle", "Isabelle"), ("static priest", "Priest"),
        ("static teen girl", "Faceless girl"), ("static boy", "Faceless boy"), ("static woman", "Faceless woman"),
        ("static j-mother", "Woman"), ("static man", "Faceless man"), ("boy", "Boy"), ("girl", "Girl"),
    };

    private static readonly (string prefix, string name)[] Objects =
    {
        ("roadkill", "Dead squirrel"), ("168-small10", "Squirrel"), ("186-bulletin", "Sign"),
        ("182-rock", "Boulder"), ("183-rock", "Boulder"), ("soccer ball", "Soccer ball"),
        ("porte", "Door"), ("170-door", "Door"), ("171-door", "Door"), ("door steel", "Steel door"),
        ("cinema doors", "Cinema door"), ("elevt", "Elevator"), ("memory editor", "Memory machine"),
        ("light (x4size)", "Glowing light"), ("0transdoor", "Door"),
        ("silly blocks", "Block"), // Neil's arcade game: the blocks that switches and scenes move
    };

    internal static string? Person(string graphic) => Match(People, graphic);
    internal static string? Object(string graphic) => Match(Objects, graphic);

    private static string? Match((string prefix, string name)[] table, string graphic)
    {
        if (graphic.Length == 0) return null;
        foreach (var (prefix, name) in table)
            if (graphic.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return name;
        return null;
    }
}
