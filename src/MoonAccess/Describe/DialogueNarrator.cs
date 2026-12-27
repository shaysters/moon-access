using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using MoonAccess.Speech;
using MoonAccess.World;
using ScenarioForge;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MoonAccess.Describe;

/// <summary>
/// Speaks dialogue boxes and choices. K says the last line or choice again.
///
/// Text: postfix on RPGDialogueContainer.SetInitialContents, which
/// RPGDialogueBoxManager.TypeText calls once for each box, before the
/// letters start to appear (RPGDialogueBoxManager.cs, "textContainer
/// .SetInitialContents(finalTypeText)"). The manager's curDialogueData
/// then holds the finished text, the name box and how the box ends.
///
/// A line the player closed is cut off by the next one: the player chose to
/// go on. Nothing else is (see PlayerSkipped), so timed scenes and credits
/// lose no words.
///
/// Choices: RPGDialogueBoxManager.DisplayChoices selects a button in
/// Unity's EventSystem; each button carries a DialogueChoiceSubcontainer
/// with its index and text. The selection is read every tick.
/// </summary>
internal static class DialogueNarrator
{
    private static AccessTools.FieldRef<RPGDialogueBoxManager, RPGDialogueData>? _cur;
    private static string _last = "";
    /// <summary>The last line of talk or text, not a choice (read by the story test).</summary>
    internal static string LastLine { get; private set; } = "";
    private static bool _lastEndedByItself;
    private static GameObject? _selected;
    private static int _choiceCount;

    internal static void Attach(Harmony harmony)
    {
        var set = AccessTools.DeclaredMethod(typeof(RPGDialogueContainer), "SetInitialContents");
        var choices = AccessTools.Method(typeof(RPGDialogueBoxManager), "DisplayChoices");
        var field = AccessTools.Field(typeof(RPGDialogueBoxManager), "curDialogueData");
        if (set == null || choices == null || field == null)
        {
            Plugin.Log.LogError($"[Dialogue] hooks missing (set={set != null} choices={choices != null} data={field != null}); dialogue will not be spoken.");
            return;
        }
        _cur = AccessTools.FieldRefAccess<RPGDialogueBoxManager, RPGDialogueData>(field);
        harmony.Patch(set, postfix: new HarmonyMethod(typeof(DialogueNarrator), nameof(OnText)));
        harmony.Patch(choices, postfix: new HarmonyMethod(typeof(DialogueNarrator), nameof(OnChoices)));
        Plugin.Log.LogInfo("[Dialogue] patched RPGDialogueContainer.SetInitialContents and DisplayChoices.");
    }

    private static RPGDialogueBoxManager? Manager =>
        GameManagementBehaviour<RPGDialogueBoxManager>.HasInstance() ? GameManagementBehaviour<RPGDialogueBoxManager>.Instance : null;

    /// <summary>A dialogue box or a choice is open.</summary>
    internal static bool Showing => Manager is { } m && m.showingAnyUI;

    public static void OnText(RPGDialogueContainer __instance)
    {
        try
        {
            var m = Manager;
            if (m == null || m.textContainer != __instance) return;
            var data = _cur!(m);
            if (data == null) return;
            string raw = data.GetFinalDialogueString() ?? "";
            string text = Clean(raw);
            string who = Speaker(data, text);
            bool skipped = PlayerSkipped();
            _lastEndedByItself = !data.endWithPlayerInput || RPGUserSettingsDataManager.Instance.rpgUserSettingsData.autoplayText;
            Lines++;
            if (TestMode.On && _seen.Add(raw)) NewLines++;
            if (TestMode.On) { English = who + ": " + Clean(InEnglish(data.dialogueString, text)); if (English.Contains("Received")) Received++; }
            if (TestMode.On)
                Plugin.Log.LogInfo($"[Dialogue] name='{Clean(data.GetNameBox()?.stringParameter ?? "")}' target={data.TargetedEventId()} style='{Style()}' waitsForPlayer={data.endWithPlayerInput} raw='{raw.Replace("\n", "/")}'");
            if (text.Length == 0) return;
            _last = who.Length > 0 ? $"{who}: {text}" : text;
            LastLine = _last;
            SpeechRouter.Speak(_last, interrupt: skipped);
            if (_lastEndedByItself) SpeechRouter.TalkGoesOn(_last);
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Dialogue] {ex}"); }
    }

    private static readonly AccessTools.FieldRef<RPGDialogueBoxManager, string>? _style = AccessTools.FieldRefAccess<RPGDialogueBoxManager, string>("_curComicCalloutGraphicName");

    /// <summary>The picture that points from the text to who says it (RPGDialogueBoxManager.SetComicCalloutStyle).</summary>
    private static string Style() => Manager is { } m && _style != null ? _style(m) ?? "" : "";

    /// <summary>
    /// The name box (the game has it in its own language), or else the person the speech bubble points at. The game
    /// aims it at an event, or the player for event 0 (RPGDialogueContainer
    /// .SetContainerPosition).
    /// </summary>
    private static string Speaker(RPGDialogueData data, string text)
    {
        string name = Clean(data.GetNameBox()?.stringParameter ?? "");
        if (name.Length > 0) return name;
        // The game's own messages ("Activate memento?", "Not enough memory
        // links established.") get this style, and nobody says them. The
        // scenes on the cliff use it too, for talk, which is in quotes.
        // (Some translations leave the quotes out, so the English original decides.)
        text = Clean(InEnglish(data.dialogueString, text));
        if (Style() == "TALK2" && !text.StartsWith("\"") && !text.StartsWith("“")) return "";
        // "Received Candy Cane." is the game telling the player, not someone talking.
        if (text.StartsWith("Received ")) return "";
        int id = data.TargetedEventId();
        if (id < 0 || MapHandler.Instance == null) return "";
        if (id == 0) return PlayerEventBehaviour.Instance != null
            ? T(Catalogue.Person(PlayerEventBehaviour.Instance.eventStateData.spriteInfo.graphicIndexedStringKey.key ?? "") ?? "") : "";
        var ev = MapHandler.Instance.GetTileEventById(id);
        return ev != null && EventInfo.Classify(ev, out var kind, out var n) && kind == Kind.Person ? T(n) : "";
    }

    /// <summary>
    /// The last thing spoken is a line of talk that the player closed. Only
    /// that may be cut off. Credits, descriptions and lines that close by
    /// themselves are always heard to the end, and the next line waits.
    /// </summary>
    private static bool PlayerSkipped() => !_lastEndedByItself && _last.Length > 0 && SpeechRouter.Last.EndsWith(_last, StringComparison.Ordinal); // a first choice starts with "Choose:"

    /// <summary>Says something that happens between two lines of talk.</summary>
    internal static void Between(string text)
    {
        SpeechRouter.Aside(text, interrupt: !Showing && PlayerSkipped());
    }

    private static readonly List<string> _choices = new(); // the answers in English
    /// <summary>Test only: the last line and the answers in English, whatever the game's language.</summary>
    internal static string English = "";
    internal static IReadOnlyList<string> Answers => _choices;

    public static void OnChoices(RPGDialogueChoiceData choiceData)
    {
        _choiceCount = choiceData?.choices?.Count ?? 0;
        _choices.Clear();
        for (int i = 0; i < _choiceCount; i++) _choices.Add(Clean(InEnglish(choiceData!.choices[i].choiceString, choiceData.choices[i].choiceString)));
        _selected = null;
        if (TestMode.On && choiceData != null)
            for (int i = 0; i < _choiceCount; i++) Plugin.Log.LogInfo($"[Dialogue] choice {i + 1}: '{(string)choiceData.choices[i].choiceString}'");
    }

    internal static void Tick()
    {
        var m = Manager;
        if (m == null || !m.showingChoices) { _selected = null; return; }
        var es = EventSystem.current;
        var now = es != null ? es.currentSelectedGameObject : null;
        if (now == null || now == _selected) return;
        var choice = now.GetComponentInParent<DialogueChoiceSubcontainer>();
        if (choice == null) choice = now.GetComponentInChildren<DialogueChoiceSubcontainer>();
        if (choice == null) return;
        string text = Clean(choice.typer.targetText.text);
        if (text.Length == 0) return; // filled in a moment later
        bool first = _selected == null;
        _selected = now;
        string line = $"{text}{(Ends(text) ? "" : ".")} {Of(choice.choiceIndex + 1, _choiceCount)}";
        if (MoleNarrator.Hint(choice.choiceIndex < _choices.Count ? _choices[choice.choiceIndex] : text) is { } hint) line += " " + hint;
        // The question before it is still being spoken: do not cut it off.
        SpeechRouter.Speak(first ? F($"Choose: {line}") : line, interrupt: !first);
        _last = LastChoice = line;
    }

    /// <summary>The last answer spoken (read by ChoiceTest).</summary>
    internal static string LastChoice { get; private set; } = "";

    /// <summary>How many lines have been shown (the story test counts a talking scene as progress).</summary>
    internal static int Lines { get; private set; }
    /// <summary>Test mode: lines never shown before in this run (a story test going round in circles sees none).</summary>
    internal static int NewLines { get; private set; }
    /// <summary>Test mode: lines that hand the player an item.</summary>
    internal static int Received { get; private set; }
    private static readonly System.Collections.Generic.HashSet<string> _seen = new();

    internal static void Repeat()
    {
        if (_last.Length > 0) SpeechRouter.Speak(_last);
    }

    // Formatting codes of TextMeshPro and the game's text typer. Anything else
    // in angle brackets is shown on screen as it is (book titles, signs).
    private static readonly Regex Codes = new(
        @"</?(b|i|u|s|sub|sup|br|mark|color|alpha|size|font|align|voffset|space|indent|cspace|mspace|line-height|line-indent|margin|nobr|noparse|lowercase|uppercase|smallcaps|gradient|rotate|style|width|pos|link|delay|speed|inputWait|changeCallout|anim|pitch|sfx|playSound|#[0-9a-fA-F]{3,8})(\s*=[^>]*|\s[^>]*)?/?>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Icon = new("<sprite\\s*(?:name)?=\\s*\"?([^\">]+)\"?[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Dots = new(@"\.(\s?\.)+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    // Chinese has no spaces, and the game wraps its lines in the middle of words: a space there would split a word in two.
    // Japanese lines end with a phrase, sometimes with a whole statement, so theirs keep the space.
    private static readonly Regex Wrap = new(@"(?<=[\u3400-\u9fff])[ \t\u3000]*\r?\n\s*(?=[\u3400-\u9fff])", RegexOptions.Compiled);
    private static readonly HashSet<string> _iconsLogged = new();

    /// <summary>Text as a sighted player reads it: no codes, one line, ". . ." as "...".</summary>
    internal static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = Icon.Replace(s, match =>
        {
            string name = match.Groups[1].Value.Trim();
            if (TestMode.On && _iconsLogged.Add(name)) Plugin.Log.LogInfo($"[Dialogue] icon in text: '{name}'");
            return ControlIcons.Name(name) is { } key ? $" {key} " : " ";
        });
        s = Codes.Replace(s, "");
        s = s.Replace("<", "").Replace(">", "");
        s = Dots.Replace(s, "...");
        return Spaces.Replace(Wrap.Replace(s, ""), " ").Trim();
    }
}

/// <summary>
/// Words for the button pictures the game puts in its text
/// (GraphicsDatabase.controlIconData). Item pictures return null: the game
/// always writes the item's name right after them.
/// </summary>
internal static class ControlIcons
{
    internal static string? Name(string sprite)
    {
        if (!GameManagementBehaviour<GraphicsDatabase>.HasInstance()) return null;
        var table = GameManagementBehaviour<GraphicsDatabase>.Instance.controlIconData;
        for (int i = 0; i < table.Count; i++)
        {
            var key = table.GetKeyAtIndex(i);
            var d = table.GetValueAtIndex(i);
            foreach (var s in new[] { key, d.genericKeyboardIcon, d.xboxIcon, d.playStationIcon, d.playStationSwapXOIcon, d.switchIcon })
                if (s != null && s.name == sprite) return Words(sprite);
        }
        return null;
    }

    private static string Words(string sprite) => sprite.Replace('_', ' ').Replace('-', ' ');

    /// <summary>Test mode: every button picture the game can show, for writing their words.</summary>
    internal static void LogAll()
    {
        var g = GameManagementBehaviour<GraphicsDatabase>.Instance;
        Plugin.Log.LogInfo($"[Dialogue] {g.controlIconData.Count} button pictures, {g.stringTagsToControlIcons.Count} text codes.");
        for (int i = 0; i < g.controlIconData.Count; i++)
        {
            var d = g.controlIconData.GetValueAtIndex(i);
            Plugin.Log.LogInfo($"[Dialogue] button picture '{g.controlIconData.GetKeyAtIndex(i)?.name}': keyboard='{d.genericKeyboardIcon?.name}' xbox='{d.xboxIcon?.name}' ps='{d.playStationIcon?.name}' switch='{d.switchIcon?.name}'");
        }
        foreach (var kv in g.stringTagsToControlIcons) Plugin.Log.LogInfo($"[Dialogue] text code '{kv.Key}' shows '{kv.Value?.name}'");
    }
}
