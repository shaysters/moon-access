using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// What a sighted player can see of a person: whether they are on the screen
/// at all, which way they face and what they look like (Names/people.txt).
///
/// Developers park figures in the black space outside a room, where the
/// map's upper tiles cover them (Minisode 2 map 17, Lily at 11,17), so
/// standing near the floor proves nothing. A person counts as seen when
/// drawing them changes the picture.
/// </summary>
internal static class Sight
{
    // ---- Seen or not ----

    private static int _map = -1;
    private static readonly Dictionary<(int ev, Vector2Int tile, int sprite), bool> _drawn = new();

    /// <summary>The whole screen is black: a fade (ScreenFade.cs) or a black tint (ScreenTintController.cs).</summary>
    internal static bool Dark
    {
        get
        {
            try
            {
                if (ScreenFade.Instance != null && ScreenFade.fadeAlpha > 0.7f) return true;
                var image = GameManagementBehaviour<ScreenTintController>.Instance?.mapImage;
                if (image == null || !image.enabled) return false;
                var tint = image.material.GetVector("_Tint");
                return tint.x < -0.7f && tint.y < -0.7f && tint.z < -0.7f;
            }
            catch { return false; }
        }
    }

    private static SpriteRenderer? Figure(TileEventBehaviour ev)
    {
        var s = ev.GetComponentInChildren<SpriteRenderer>();
        return s != null && s.enabled && s.sprite != null && s.color.a > 0.15f && ev.eventStateData.opacity > 0.15f && !ev.eventStateData.transparent ? s : null;
    }

    /// <summary>In the part of the map the screen shows now, and not hidden behind anything.</summary>
    internal static bool InView(TileEventBehaviour ev)
    {
        var cam = Camera.main;
        if (cam == null || Figure(ev) is not { } s) return false;
        var p = cam.WorldToViewportPoint(s.bounds.center);
        return p.x is >= 0f and <= 1f && p.y is >= 0f and <= 1f && Drawn(ev);
    }

    internal static bool Drawn(TileEventBehaviour ev)
    {
        if (Figure(ev) is not { } s) return false;
        int map = MapModel.Map?.mapId ?? -1;
        if (map != _map) { _map = map; _drawn.Clear(); }
        var key = (ev.eventId, ev.mapTransform.mapPosition, s.sprite.GetInstanceID());
        if (_drawn.TryGetValue(key, out bool seen)) return seen;
        try { seen = Changes(s); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Sight] {ex.Message}"); seen = false; }
        return _drawn[key] = seen;
    }

    /// <summary>Draw the spot with and without the figure, off the screen, and compare.</summary>
    private static bool Changes(SpriteRenderer s)
    {
        const int size = 32;
        var main = Camera.main;
        var before = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(size, size, 24);
        var go = new GameObject("MoonAccess sight camera");
        var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
        try
        {
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.enabled = false;
            cam.orthographic = true;
            cam.rect = new Rect(0, 0, 1, 1);
            cam.targetTexture = rt;
            cam.aspect = 1f;
            var b = s.bounds;
            cam.orthographicSize = Mathf.Max(b.extents.x, b.extents.y);
            cam.transform.rotation = main.transform.rotation;
            cam.transform.position = new Vector3(b.center.x, b.center.y, main.transform.position.z);
            var with = Shot(cam, rt, tex);
            s.enabled = false;
            Color32[] without;
            try { without = Shot(cam, rt, tex); } finally { s.enabled = true; }
            int changed = 0;
            for (int i = 0; i < with.Length; i++)
                if (Math.Abs(with[i].r - without[i].r) + Math.Abs(with[i].g - without[i].g) + Math.Abs(with[i].b - without[i].b) > 24) changed++;
            return changed > size * size / 50; // a figure fills a good part of its frame, seen through glass or not
        }
        finally
        {
            RenderTexture.active = before;
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(go);
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    private static Color32[] Shot(Camera cam, RenderTexture rt, Texture2D tex)
    {
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        return tex.GetPixels32();
    }

    // ---- Looks ----

    private static Dictionary<string, string>? _looks;
    private static readonly HashSet<string> _poses = new(StringComparer.OrdinalIgnoreCase); // sheets whose row is no direction

    // Sheets that hold several people: who a single drawing is.
    private static readonly Dictionary<string, string> _who = new(StringComparer.OrdinalIgnoreCase);

    private static string Cell(TileEventBehaviour ev)
    {
        var info = ev.eventStateData.spriteInfo;
        return $"{EventInfo.Graphic(ev).Trim()} @{info.rpgDir4.ToString().ToLowerInvariant()} {info.frame}";
    }

    private static Dictionary<string, string> Looks()
    {
        if (_looks != null) return _looks;
        _looks = new(StringComparer.OrdinalIgnoreCase);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MoonAccess.Names.people.txt");
        if (stream == null) { Plugin.Log.LogError("[Sight] people.txt is missing from the DLL."); return _looks; }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            int at = line.IndexOf(" = ", StringComparison.Ordinal);
            if (line.Length == 0 || line[0] == '#' || at < 0) continue;
            string name = line.Substring(0, at).Trim();
            int who = name.IndexOf(" is ", StringComparison.Ordinal);
            if (who > 0) { string cell = name.Substring(0, who).Trim(); _who[cell.TrimStart('*').Trim()] = name.Substring(who + 4).Trim(); name = cell; }
            if (name[0] == '*') { name = name.Substring(1).Trim(); _poses.Add(name.Split('@')[0].Trim()); }
            if (_looks.ContainsKey(name)) Plugin.Log.LogError($"[Sight] '{name}' is in people.txt twice.");
            _looks[name] = line.Substring(at + 3).Trim();
        }
        return _looks;
    }

    private static readonly HashSet<string> _unknown = new();

    /// <summary>Which way they face, and what they look like. Empty when nothing is known.</summary>
    internal static string Look(TileEventBehaviour ev)
    {
        string graphic = EventInfo.Graphic(ev).Trim();
        if (graphic.Length == 0) return "";
        var looks = Looks();
        var info = ev.eventStateData.spriteInfo;
        string cell = Cell(ev);
        if (!looks.TryGetValue(cell, out var text) && !looks.TryGetValue(graphic, out text))
        {
            if (_unknown.Add(graphic)) Plugin.Log.LogInfo($"[Sight] no words for the figure '{graphic}' {info.rpgDir4} {info.frame}.");
            return "";
        }
        string facing = _poses.Contains(graphic) || info.rpgDir4 == RPGDir4.Undefined ? "" : MapModel.FacingWords(info.rpgDir4) + " ";
        return (facing + T(text)).Trim();
    }

    // ---- Looking around ----

    private static int _at = -1;

    /// <summary>
    /// Page Down and Page Up while the player cannot walk, in scenes and
    /// conversations: the people on the screen, from left to right.
    /// </summary>
    internal static void Around(int by)
    {
        if (TestMode.On) Why();
        if (Dark) { Speech.SpeechRouter.Speak(T("The screen is dark.")); return; }
        var here = new List<(TileEventBehaviour ev, string name)>();
        foreach (var ev in MapModel.Map!.tileEvents)
            if (ev != null && Person(ev) is { } name && InView(ev)) here.Add((ev, name));
        if (here.Count == 0) { Speech.SpeechRouter.Speak(T("Nobody else in view.")); return; }
        here = here.OrderBy(p => p.ev.mapTransform.mapPosition.x).ThenBy(p => p.ev.mapTransform.mapPosition.y).ToList();
        int i = here.FindIndex(p => p.ev.eventId == _at);
        i = i < 0 ? (by > 0 ? 0 : here.Count - 1) : (i + by + here.Count) % here.Count;
        var (one, who) = here[i];
        _at = one.eventId;
        Speech.SpeechRouter.Speak($"{T(who)}. {Place(one)} {Look(one)} {Of(i + 1, here.Count)}");
    }

    /// <summary>The name of a person, also of one the list calls by something else: who sits on a bench is "Bench" there.</summary>
    internal static string? Person(TileEventBehaviour ev)
    {
        bool listed = Catalogue.Event(MapModel.Map!.mapId, ev.eventId, out var listedAs, out _);
        bool person = EventInfo.Classify(ev, out var kind, out var name) && kind == Kind.Person;
        if (person && listed && listedAs == Kind.Person) return name;
        if (!ev.enabled || !ev.gameObject.activeInHierarchy || ev.gameObject.name.StartsWith("\\cat_actor")) return null;
        if (EventInfo.Page(ev) < 0) return null; // no active page
        if (listed && listedAs == Kind.Hidden) return null;
        Looks();
        // "is -": the drawing on a person's sheet is no person (Lily's sheet holds the rising shuttle).
        if (_who.TryGetValue(Cell(ev), out var who)) return who == "-" ? null : who;
        return person ? name : Catalogue.Person(EventInfo.Graphic(ev));
    }

    /// <summary>Who this one drawing is, on a sheet that holds several people; null when people.txt does not say.</summary>
    internal static string? WhoIs(TileEventBehaviour ev)
    {
        if (EventInfo.Graphic(ev).Length == 0) return null;
        Looks();
        return _who.TryGetValue(Cell(ev), out var who) && who != "-" ? who : null;
    }

    /// <summary>Test mode only: what the answer rests on.</summary>
    private static void Why()
    {
        string tint = "none";
        try { var image = GameManagementBehaviour<ScreenTintController>.Instance?.mapImage; if (image != null) tint = $"{(image.enabled ? "on" : "off")} {image.material.GetVector("_Tint")}"; } catch (Exception ex) { tint = ex.Message; }
        var all = new List<string>();
        foreach (var ev in MapModel.Map!.tileEvents)
        {
            if (ev == null || EventInfo.Graphic(ev).Length == 0) continue;
            bool known = EventInfo.Classify(ev, out var kind, out var name);
            var s = Figure(ev);
            var p = s == null ? Vector3.zero : Camera.main.WorldToViewportPoint(s.bounds.center);
            if (s != null && p.x is >= -0.1f and <= 1.1f && p.y is >= -0.1f and <= 1.1f && all.Count < 25) all.Add($"{ev.eventId} '{EventInfo.Graphic(ev)}' {(known ? kind + " " + name : "unnamed")} at {p.x:F2},{p.y:F2} drawn {Drawn(ev)}");
        }
        Plugin.Log.LogInfo($"[Sight] map {MapModel.Map.mapId}: fade {ScreenFade.fadeAlpha:F2} {ScreenFade.screenFadeState}, transition {AlphaGraphicFader.Instance?.currentState} covering {AlphaGraphicFader.Instance?.faderVisible}, tint {tint}; {string.Join("; ", all)}");
    }

    /// <summary>From the player if the scene shows them, else from the middle of the screen.</summary>
    private static string Place(TileEventBehaviour ev)
    {
        var tile = ev.mapTransform.mapPosition;
        var player = MapModel.Player;
        var me = player == null ? null : player.GetComponentInChildren<SpriteRenderer>();
        if (me != null && me.enabled && me.sprite != null && me.color.a > 0.15f && MapModel.PlayerTile is { } from && from != tile
            && Camera.main.WorldToViewportPoint(me.bounds.center) is { x: >= 0f and <= 1f, y: >= 0f and <= 1f })
            return F($"{Scanner.Offset(from, tile)} from you.");
        // The screen is 20 tiles wide and 15 high.
        var p = Camera.main.WorldToViewportPoint(Figure(ev)!.bounds.center);
        var off = new Vector2Int(Mathf.RoundToInt((p.x - 0.5f) * 20f), Mathf.RoundToInt((0.5f - p.y) * 15f));
        return off == Vector2Int.zero ? T("In the middle of the screen.") : F($"{Scanner.Offset(Vector2Int.zero, off)} from the middle of the screen.");
    }
}
