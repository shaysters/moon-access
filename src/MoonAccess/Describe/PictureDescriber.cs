using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// Describes full-screen pictures (title screen art, logos, and later
/// cutscene art) when the game shows them.
///
/// Hook: PictureUI.ShowPicture(int pictureNumber, Sprite pictureGraphic,
/// PictureCommand.PictureDisplayData displayData, ...) — decompiled
/// PictureUI.cs:271. Every RPG Maker "Show Picture" event command
/// (ShowPictureCommand.OnCommandStart) and save-game restore goes
/// through it, in all three SerenityForge games.
///
/// Descriptions are keyed by the picture's sprite name and written from
/// the extracted image itself plus runtime evidence of how it moves
/// (Tracking/RuntimeEvidence.md V21). Pictures without a description are
/// logged in test mode so the catalogue can be completed.
/// </summary>
internal static class PictureDescriber
{
    private readonly struct Entry
    {
        public readonly string Text;
        public readonly float Delay; // seconds after the picture appears
        public readonly bool AtOnce; // "!" in pictures.txt: a quick flash, said as it is shown if it is visible then
        public Entry(string text, float delay = 0f, bool atOnce = false) { Text = text; Delay = delay; AtOnce = atOnce; }
    }

    // Names/pictures.txt, by sprite name. An empty text means "needs no words".
    private static readonly Dictionary<string, Entry> Descriptions = Load();

    private static Dictionary<string, Entry> Load()
    {
        var all = new Dictionary<string, Entry>(StringComparer.Ordinal)
        {
            // Title screen, Map009 (main game). The game shows the sky picture
            // just before the Freebird logo, but the logo fades in first (13.4 s)
            // and the sky starts panning at ~17 s (V21). A short delay queues the
            // sky after the logo. Both stay short so they finish before the main
            // menu is announced at ~26 s.
            ["Title Scroll - widescreenified"] = new(
                K("The view drifts down from a starry night sky to a full moon above a calm sea, with a lighthouse on the shore."),
                delay: 0.5f),
        };
        using var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("MoonAccess.Names.pictures.txt");
        if (stream == null) { Plugin.Log.LogError("[PictureDescriber] pictures.txt is missing from the DLL."); return all; }
        using var reader = new System.IO.StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            int eq = line.IndexOf('=');
            if (eq < 1 || line[0] == '#') continue;
            string name = line.Substring(0, eq).Trim();
            if (all.ContainsKey(name)) Plugin.Log.LogError($"[PictureDescriber] '{name}' is in pictures.txt twice.");
            else
            {
                string text = line.Substring(eq + 1).Trim();
                bool atOnce = text.StartsWith("!");
                all[name] = new(atOnce ? text.Substring(1).Trim() : text, atOnce: atOnce);
            }
        }
        return all;
    }

    /// <summary>What is said for a picture. A few show a line of the game's own talk, which is read from the game, in its language.</summary>
    internal static string Words(string text)
    {
        if (!text.StartsWith("<line ")) return T(text);
        var lines = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in Line.Matches(text))
        {
            int N(int i) => int.Parse(m.Groups[i].Value);
            string key = $"Map{N(1):000}_EV{N(2):000}_Page{N(3)}_{N(4)}_ShowText";
            string? line = ScenarioForge.LocalizationManager.GetStringByLanguage(key, ScenarioForge.GameManagementBehaviour<ScenarioForge.LocalizationManager>.Instance.curLanguage);
            if (string.IsNullOrEmpty(line)) Plugin.Log.LogWarning($"[PictureDescriber] the game has no line '{key}'.");
            else lines.Add(DialogueNarrator.Clean(Dots.Replace(Codes.Replace(line!, ""), "...")));
        }
        return string.Join(" ", lines);
    }

    // The game's own text still has its codes for pauses and colours in it ("\\.", "\\c[1]"), and the dots between them.
    private static readonly System.Text.RegularExpressions.Regex Codes = new(@"\\+(?:[A-Za-z]+\[[^\]]*\]|[^\sA-Za-z0-9]|[A-Za-z])"), Dots = new(@"\.(?:\s*\.)+");
    private static readonly System.Text.RegularExpressions.Regex Line = new(@"<line (\d+) (\d+) (\d+) (\d+)>");

    /// <summary>
    /// Test mode: every picture the game can show, with its size and whether
    /// it has words (CachedAssetDatabase, the table ShowPictureCommand reads).
    /// </summary>
    internal static void LogAll()
    {
        int with = 0, silent = 0, none = 0;
        foreach (var a in ScenarioForge.GameManagementBehaviour<CachedAssetDatabase>.Instance.globalCachedAssets.cachedAssets)
        {
            if (a.dataType != CachedAssetDatabase.DataType.PictureUISprite || a.language != ExtendedSystemLanguage.English) continue;
            var sprite = a.GetData() as Sprite;
            if (sprite == null) continue;
            string name = sprite.name.Trim();
            bool known = Descriptions.TryGetValue(name, out var e);
            string state = Silent.Contains(name) || known && e.Text.Length == 0 ? "silent" : known ? "described" : "NO WORDS";
            if (state == "described") with++; else if (state == "silent") silent++; else none++;
            Plugin.Log.LogInfo($"[PictureDescriber] picture '{a.baseKey}' = '{sprite.name}' {sprite.rect.width}x{sprite.rect.height}: {state}");
        }
        Plugin.Log.LogInfo($"[PictureDescriber] {with} described, {silent} need no words, {none} without words.");
    }

    // Pictures that need no words: menu glows, the language icon, and the
    // still background left when the title pan ends (all seen in V21).
    private static readonly HashSet<string> Silent = new(StringComparer.Ordinal)
    {
        "T Moonshadow - Begin", "T Moonshadow - Load", "T Moonshadow - Exit",
        "T Light - Begin", "T Light - Load", "T Light - Exit",
        "T F7", "T BG - Blue - widescreenified",
    };

    private static readonly List<(float at, string name, string text)> _pending = new();

    // Same picture shown again within this many seconds is not repeated.
    private const float RepeatGuardSeconds = 5f;
    private static readonly Dictionary<string, float> _lastSpoken = new();

    internal static void Attach(Harmony harmony)
    {
        var t = AccessTools.TypeByName("PictureUI");
        var m = t == null ? null : AccessTools.Method(t, "ShowPicture");
        if (m == null)
        {
            Plugin.Log.LogWarning("[PictureDescriber] PictureUI.ShowPicture not found; picture descriptions off.");
            return;
        }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(PictureDescriber), nameof(OnShowPicture)));
        // The command's own key: on map 129 the key 'MG PvZ Overlay Instr' (picture #41, the shooting
        // instruction) gives the sprite 'TransparentPixel', so the sprite name alone never finds its words.
        // ShowPictureCommand.OnCommandStart calls PictureUI.ShowPicture with the sprite looked up by
        // pictureGraphicCacheKey (decompiled ShowPictureCommand.cs; CachedAssetDatabase.GetData).
        var c = AccessTools.TypeByName("ShowPictureCommand");
        var start = c == null ? null : AccessTools.Method(c, "OnCommandStart");
        if (start != null)
            harmony.Patch(start, prefix: new HarmonyMethod(typeof(PictureDescriber), nameof(BeforeCommand)),
                postfix: new HarmonyMethod(typeof(PictureDescriber), nameof(AfterCommand)));
        Plugin.Log.LogInfo("[PictureDescriber] patched PictureUI.ShowPicture.");
    }

    private static string? _cmdKey;
    private static int _cmdNumber = -1;

    public static void BeforeCommand(object __instance)
    {
        try
        {
            var t = Traverse.Create(__instance);
            _cmdKey = t.Field("overridingPictureGraphic").GetValue<Sprite>() == null ? t.Field("pictureGraphicCacheKey").GetValue<string>()?.Trim() : null;
            _cmdNumber = t.Field("pictureNumber").GetValue<int>();
        }
        catch { _cmdKey = null; }
    }

    public static void AfterCommand() { _cmdKey = null; _cmdNumber = -1; }

    /// <summary>Called every tick: speaks delayed descriptions when due.</summary>
    // Every described picture waits here until it has stayed up a moment and is visible: the element,
    // its picture, the earliest time to say it, when to give up, and what to say.
    private static readonly List<(PictureUI.PictureElement el, Sprite? sprite, GameObject? child, string name, float from, float until, float delay, string text)> _hidden = new();
    private const float SettleSeconds = 0.2f;

    internal static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        for (int i = 0; i < _hidden.Count; i++)
        {
            var h = _hidden[i];
            var img = h.el.image;
            // A picture without an image of its own has its Image switched off, and shows only what it carries
            // (PictureUI.ShowPicture: image.enabled = false); HidePicture destroys that (PictureUI.cs:407).
            bool up = img != null && (h.sprite == null ? h.child != null && h.child.activeInHierarchy && h.el.spawnedChildPrefab == h.child : img.isActiveAndEnabled && img.sprite == h.sprite);
            bool gone = !up || now > h.until;
            if (!gone && (now < h.from || img!.color.a < 0.25f)) continue;
            _hidden.RemoveAt(i--);
            if (TestMode.On && (gone || now - h.from > 0.1f)) Plugin.Log.LogInfo($"[PictureDescriber] unseen '{h.name}': {(gone ? $"dropped (image {(img == null ? "null" : $"active {img.isActiveAndEnabled}, same {img.sprite == h.sprite}, alpha {img.color.a:F2}")}, late {now > h.until})" : "now visible")}.");
            if (gone) continue;
            string key = h.name;
            if (_lastSpoken.TryGetValue(key, out var said) && now - said < RepeatGuardSeconds) continue;
            _lastSpoken[key] = now;
            if (h.delay <= 0f) SpeechRouter.News(Words(h.text)); else _pending.Add((now + h.delay, h.name, h.text));
        }
        if (_pending.Count == 0) return;
        for (int i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].at > now) continue;
            SpeechRouter.News(Words(_pending[i].text));
            _pending.RemoveAt(i--);
        }
    }

    /// <summary>Drops delayed descriptions when the scene changes.</summary>
    internal static void OnSceneChanged() { _pending.Clear(); _hidden.Clear(); }

    // A picture can carry a prefab of its own (PictureUI.ShowPicture's spawnChildPrefab, decompiled
    // PictureUI.cs:271). Map 129's shooting instruction is a transparent pixel with such a prefab, whose
    // images are 'MG PvZ Overlay Instr - SF PC Edition' and '... - SF Consoles Edition' (names in
    // sharedassets130.assets). Their names, without the edition, are tried after the picture's own.
    private static IEnumerable<string> PrefabNames(GameObject? prefab)
    {
        if (prefab == null) yield break;
        yield return Plain(prefab.name);
        foreach (var img in prefab.GetComponentsInChildren<UnityEngine.UI.Image>(true))
            if (img.sprite != null) yield return Plain(img.sprite.name);
        foreach (var sr in prefab.GetComponentsInChildren<SpriteRenderer>(true))
            if (sr.sprite != null) yield return Plain(sr.sprite.name);
    }

    private static string Plain(string name)
    {
        name = name.Trim();
        int cut = name.IndexOf(" - SF ", StringComparison.Ordinal);
        return cut > 0 && name.EndsWith("Edition", StringComparison.Ordinal) ? name.Substring(0, cut).Trim() : name;
    }

    public static void OnShowPicture(PictureUI __instance, PictureUI.PictureElement __result, int pictureNumber, Sprite pictureGraphic, PictureCommand.PictureDisplayData displayData, GameObject spawnChildPrefab)
    {
        try
        {
            // Without an image of its own a picture can still carry one or a text: 'In Memory of Jordan Baer'
            // at the end of Minisode 2 (JordanInMemoriam, two TextMeshPro) and the broom hint are such.
            if (pictureGraphic == null && spawnChildPrefab == null) return;
            string name = pictureGraphic != null ? pictureGraphic.name.Trim() : Plain(spawnChildPrefab.name);
            if (name == "time zone pointer") { TimeLine.OnPointer(__instance); return; }
            if (Silent.Contains(name)) return;
            // Common event 36 (INITIATE MemCol) shows MemCol_COMPLETE every time link collecting starts,
            // then hides it, which said "All five memory links found" too soon. So a picture is said only
            // once it has stayed up SettleSeconds and is a quarter visible (Tick); one erased, replaced or
            // still transparent by then waits up to 30 s, and is never said if it is not seen.
            if (TestMode.On) Plugin.Log.LogInfo($"[PictureDescriber] shown #{pictureNumber} '{name}' alpha {displayData.alpha:F2}.");
            bool watch = __result != null && __result.image != null;
            // "name@slot" in pictures.txt words a picture for one slot only (the links fired at a barrier, #44).
            string? key = _cmdNumber == pictureNumber && _cmdKey != null && _cmdKey != name ? _cmdKey : null;
            if (!Descriptions.TryGetValue($"{name}@{pictureNumber}", out var entry) && !Descriptions.TryGetValue(name, out entry)
                && (key == null || !Descriptions.TryGetValue($"{key}@{pictureNumber}", out entry) && !Descriptions.TryGetValue(key, out entry))
                && !PrefabNames(spawnChildPrefab).Any(n => Descriptions.TryGetValue($"{n}@{pictureNumber}", out entry) || Descriptions.TryGetValue(n, out entry)))
            {
                if (TestMode.On && spawnChildPrefab != null)
                    Plugin.Log.LogInfo($"[PictureDescriber] picture #{pictureNumber} carries '{spawnChildPrefab.name}': {string.Join(", ", PrefabNames(spawnChildPrefab))}.");
                if (TestMode.On)
                    Plugin.Log.LogInfo($"[PictureDescriber] no description for picture #{pictureNumber} '{name}'.");
                return;
            }
            if (entry.Text.Length == 0 || !ModSettings.Pictures) return;
            float now = Time.realtimeSinceStartup;
            if (_lastSpoken.TryGetValue(name, out var last) && now - last < RepeatGuardSeconds) return;
            // The repeat guard starts when it is said (Tick), so one never seen does not block the next.
            // A quick flash (the links fired at a barrier last under SettleSeconds) is said at once when it is visible.
            if (watch && !(entry.AtOnce && displayData.alpha >= 0.25f))
            {
                _hidden.RemoveAll(h => h.name == name && h.el == __result);
                _hidden.Add((__result!, pictureGraphic, __result!.spawnedChildPrefab, name, now + SettleSeconds, now + 30f, entry.Delay, entry.Text));
                return;
            }
            _lastSpoken[name] = now;
            // No element to watch: said at once.
            if (entry.Delay <= 0f) SpeechRouter.News(Words(entry.Text));
            else _pending.Add((now + entry.Delay, name, entry.Text));
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[PictureDescriber] {ex.GetType().Name}: {ex.Message}");
        }
    }
}
