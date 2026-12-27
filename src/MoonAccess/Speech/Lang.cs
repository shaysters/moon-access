global using static MoonAccess.Speech.Lang;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using ScenarioForge;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MoonAccess.Speech;

/// <summary>
/// What the mod itself says, in the player's language. The English sentence in the code is the key; Lang/*.txt hold the
/// translations ("English = other language", {0} where a name or number goes). A line that is missing is said in English.
/// Text of the game itself never comes through here: it is already in the game's language.
/// Words after "|" in a key tell two meanings of the same English word apart, and are never said.
/// </summary>
internal static class Lang
{
    internal static readonly (string code, ExtendedSystemLanguage id, string own)[] All =
    {
        ("en", ExtendedSystemLanguage.English, "English"), ("de", ExtendedSystemLanguage.German, "Deutsch, German"),
        ("es", ExtendedSystemLanguage.Spanish, "Español, Spanish"), ("fr", ExtendedSystemLanguage.French, "Français, French"),
        ("it", ExtendedSystemLanguage.Italian, "Italiano, Italian"), ("ko", ExtendedSystemLanguage.Korean, "한국어, Korean"),
        ("pl", ExtendedSystemLanguage.Polish, "Polski, Polish"), ("pt", ExtendedSystemLanguage.Portuguese, "Português do Brasil, Brazilian Portuguese"),
        ("ru", ExtendedSystemLanguage.Russian, "Русский, Russian"), ("sk", ExtendedSystemLanguage.Slovak, "Slovenčina, Slovak"),
        ("tr", ExtendedSystemLanguage.Turkish, "Türkçe, Turkish"), ("zh", ExtendedSystemLanguage.ChineseSimplified, "简体中文, Chinese"),
        ("uk", ExtendedSystemLanguage.Ukrainian, "Українська, Ukrainian"), ("ja", ExtendedSystemLanguage.Japanese, "日本語, Japanese"),
    };

    private static string _code = "en";
    private static Dictionary<string, string> _lines = new();
    private static readonly HashSet<string> _missing = new();
    private static CultureInfo _culture = CultureInfo.InvariantCulture;

    /// <summary>The language of the game when it was last played: the game only loads its own setting after its logos.</summary>
    internal static string LastOfGame = "en";

    internal static string Code { get { Follow(); return _code; } }

    /// <summary>The mod's own choice, or the game's language (the options menu sets LocalizationManager.curLanguage).</summary>
    private static void Follow()
    {
        string want = Wanted();
        if (want == _code) return;
        _code = want;
        _lines = Load(want);
        _missing.Clear();
        try { _culture = want == "tr" ? new CultureInfo("tr-TR") : CultureInfo.InvariantCulture; } catch { _culture = CultureInfo.InvariantCulture; }
        Plugin.Log.LogInfo($"[Lang] {want}, {_lines.Count} lines.");
    }

    /// <summary>For BugTest: this language, whatever the game and the settings say.</summary>
    internal static string? Tried;

    private static string Wanted()
    {
        if (Tried != null) return Tried;
        int own = ModSettings.Language;
        if (own > 0 && own <= All.Length) return All[own - 1].code;
        if (!GameManagementBehaviour<LocalizationManager>.HasInstance()) return LastOfGame;
        string scene = SceneManager.GetActiveScene().name;
        if (scene is "SFStartupLoad" or "SFLogo") return LastOfGame;
        var now = GameManagementBehaviour<LocalizationManager>.Instance.curLanguage;
        foreach (var l in All)
            if (l.id == now)
            {
                if (l.code != LastOfGame) { LastOfGame = l.code; ModSettings.SaveLanguage(); }
                return l.code;
            }
        return "en";
    }

    private static Dictionary<string, string> Load(string code)
    {
        var lines = new Dictionary<string, string>();
        if (code == "en") return lines;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"MoonAccess.Lang.{code}.txt");
        if (stream == null) { Plugin.Log.LogError($"[Lang] no file for {code}."); return lines; }
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int at = line.IndexOf(" = ", StringComparison.Ordinal);
            if (at > 0) lines[line.Substring(0, at)] = line.Substring(at + 3).Trim();
        }
        return lines;
    }

    private static string? Line(string key)
    {
        Follow();
        if (_code == "en") return null;
        // Spaces at either end join two sentences: they are not in the file, and stay.
        string bare = key.Trim();
        if (_lines.TryGetValue(bare, out var text) && text.Length > 0)
            return bare.Length == key.Length ? text : key.Substring(0, key.IndexOf(bare[0])) + text + key.Substring(key.LastIndexOf(bare[bare.Length - 1]) + 1);
        key = bare;
        if (_missing.Add(key)) Plugin.Log.LogWarning($"[Lang] {_code} has no line for '{key}'.");
        return null;
    }

    private static string English(string key)
    {
        int at = key.IndexOf('|');
        return at < 0 ? key : key.Substring(0, at);
    }

    /// <summary>A whole text, or a name.</summary>
    internal static string T(string english) => english.Length == 0 ? "" : Line(english) ?? English(english);

    /// <summary>A name the code compares or keeps: it stays English here, and T translates it when it is said.</summary>
    internal static string K(string english) => english;

    /// <summary>A sentence with names or numbers in it.</summary>
    internal static string F(FormattableString s) =>
        string.Format(CultureInfo.InvariantCulture, Line(s.Format) ?? English(s.Format), s.GetArguments());

    /// <summary>
    /// A sentence about a number of things. The key is the sentence for many, and a language with more forms than two
    /// (Russian, Polish, Slovak, Ukrainian) has them all in its line, with ¦ between them.
    /// </summary>
    internal static string N(int n, FormattableString one, FormattableString many)
    {
        if (Line(many.Format) is not { } line)
            return string.Format(CultureInfo.InvariantCulture, English(n == 1 ? one.Format : many.Format), (n == 1 ? one : many).GetArguments());
        var forms = line.Split('¦');
        // Line has put the spaces at both ends of the key around the whole line, not around each form.
        string key = many.Format, form = forms[Mathf.Min(Form(n), forms.Length - 1)].Trim();
        form = key.Substring(0, key.Length - key.TrimStart().Length) + form + key.Substring(key.TrimEnd().Length);
        return string.Format(CultureInfo.InvariantCulture, form, many.GetArguments());
    }

    /// <summary>"3 of 12.", after an item of a list.</summary>
    internal static string Of(int at, int count) => F($"{at} of {count}.");

    /// <summary>The game's own text in English, whatever language it is played in: for telling its texts apart.</summary>
    /// <param name="shown">The text as it stands on the screen, which is what counts while the game is in English.</param>
    internal static string InEnglish(LocalizedString text, string shown)
    {
        try
        {
            if (GameManagementBehaviour<LocalizationManager>.Instance.curLanguage == ExtendedSystemLanguage.English || string.IsNullOrEmpty(text.p_stringID)) return shown;
            // The table holds the text with its codes ("\\oi[42]", "\\."), which the game takes out before it shows it.
            return Codes.Replace(LocalizationManager.GetStringByLanguage(text.p_stringID, ExtendedSystemLanguage.English) ?? shown, "").Trim();
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Lang] {ex.Message}"); return shown; }
    }

    private static readonly System.Text.RegularExpressions.Regex Codes = new(@"\\[A-Za-z]+\[[^\]]*\]|\\[^A-Za-z0-9\s]");

    private static int Form(int n)
    {
        int ten = n % 10, hundred = n % 100;
        bool few = ten is >= 2 and <= 4 && hundred is not (>= 12 and <= 14);
        return _code switch
        {
            "ru" or "uk" => ten == 1 && hundred != 11 ? 0 : few ? 1 : 2,
            "pl" => n == 1 ? 0 : few ? 1 : 2,
            "sk" => n == 1 ? 0 : n is >= 2 and <= 4 ? 1 : 2,
            "fr" or "pt" => n <= 1 ? 0 : 1,
            "ko" or "ja" or "zh" => 0,
            _ => n == 1 ? 0 : 1,
        };
    }

    /// <summary>The first letter as a capital (Turkish has an i of its own).</summary>
    internal static string Capital(string s) => s.Length == 0 ? s : s.Substring(0, 1).ToUpper(_culture) + s.Substring(1);

    /// <summary>True when a text already ends its sentence.</summary>
    internal static bool Ends(string s) => s.Length > 0 && ".!?…。！？".IndexOf(s[s.Length - 1]) >= 0;

    /// <summary>About how long a text takes to say. A Chinese, Japanese or Korean character is a whole syllable or more.</summary>
    internal static float Seconds(string text)
    {
        float letters = 0f;
        foreach (char c in text) letters += c is >= '\u3040' and <= '\u30ff' ? 2f : c is >= '\u3400' and <= '\u9fff' ? 3f : c is >= '\uac00' and <= '\ud7a3' ? 2.5f : 1f;
        return letters / 15f;
    }
}
