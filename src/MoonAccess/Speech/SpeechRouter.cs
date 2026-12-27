namespace MoonAccess.Speech;

/// <summary>
/// Static speech facade used by every patch. Since v0.20.0 all speech
/// goes through Prism (see PrismSpeech), which picks the running screen
/// reader (NVDA, JAWS, Narrator and others) and falls back to Windows
/// speech when none is running.
/// </summary>
internal static class SpeechRouter
{
    /// <summary>The last thing spoken (read by the tests).</summary>
    internal static string Last { get; private set; } = "";

    internal static void Forget() => Last = "";

    /// <summary>Until when what was said so far takes, about.</summary>
    internal static float BusyUntil { get; private set; }

    /// <summary>Test mode: everything spoken since the test last cleared it (BugTest).</summary>
    internal static readonly System.Collections.Generic.List<string> Record = new();

    internal static void Init() => PrismSpeech.Init();

    /// <summary>Speak text. interrupt=true cancels any pending speech first.</summary>
    internal static void Speak(string text, bool interrupt = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        text = Pad.Words(text);
        Plugin.Log.LogInfo($"[Speech] {(interrupt ? "say" : "queue")}: {text}");
        Last = text;
        var time = UnityEngine.Time.realtimeSinceStartup;
        BusyUntil = (interrupt ? time : UnityEngine.Mathf.Max(BusyUntil, time)) + Seconds(text);
        if (interrupt) _asideUntil = _talkUntil = 0f; // cut off by something else: a key, a line of talk, an enemy
        if (interrupt && UnityEngine.Time.realtimeSinceStartup < _explainUntil - 1f) { _explainUntil = 0f; _notHeard?.Invoke(); }
        MoonAccess.World.SceneLog.Said(text);
        if (TestMode.On) { if (Record.Count > 500) Record.Clear(); Record.Add(text); CutCheck.Spoken(text, interrupt); if (!TestMode.Speak) return; }
        PrismSpeech.Speak(text, interrupt);
    }

    /// <summary>
    /// News the player must not miss (an achievement, a memory link, a barrier breaking): queued after what
    /// is being said, and the guide's own step directions wait behind it instead of cutting it off. A key
    /// the player presses still speaks at once.
    /// </summary>
    internal static void News(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var now = UnityEngine.Time.realtimeSinceStartup;
        _news = now < _newsUntil ? $"{_news} {text}" : text;
        _newsUntil = UnityEngine.Mathf.Max(_newsUntil, now) + Seconds(text) + 0.3f;
        Speak(text, interrupt: false);
    }

    private static float _explainUntil;
    private static System.Action? _notHeard;

    /// <summary>
    /// What was just spoken explains something once. Cut off before its end, it was not heard, and the caller is told so,
    /// to explain it the next time ("Wait. An enemy crosses..." was cut off by "Go" with 6 seconds to go, 2026-12-25).
    /// </summary>
    internal static void Explains(string text, System.Action notHeard, float until = 0f)
    {
        _explainUntil = until > 0f ? until : UnityEngine.Time.realtimeSinceStartup + Seconds(text); // until: it was queued
        _notHeard = notHeard;
    }

    private static string _later = "";

    /// <summary>
    /// An enemy is near, or in the line of fire: heard at once. News it cuts off is kept until the enemies are gone (Quiet),
    /// and what the player still has to know follows it.
    /// </summary>
    internal static void Warn(string text, string again = "")
    {
        if (NewsSpeaking) { _later = _later.Length > 0 ? $"{_later} {_news}" : _news; _newsUntil = 0f; }
        Speak(text);
        if (again.Length > 0) Speak(again, interrupt: false);
    }

    internal static void Later(string text) => _later = _later.Length > 0 ? $"{_later} {text}" : text;

    /// <summary>No enemy is near: news that was put off is read now.</summary>
    internal static void Quiet()
    {
        if (_later.Length == 0) return;
        string text = _later; _later = "";
        News(text);
    }

    private static float _talkUntil;

    /// <summary>
    /// A line of talk that closes by itself was just queued: no key of the player's ends it, so the guide's
    /// directions wait for it too (map 118, "Hey, don't squeeze!", cut off by "New way" in a whole-game run).
    /// </summary>
    internal static void TalkGoesOn(string text)
    {
        var now = UnityEngine.Time.realtimeSinceStartup;
        _talkUntil = UnityEngine.Mathf.Max(_talkUntil, now) + Seconds(text);
    }

    // A description that may still be being read, and until when.
    private static string _aside = "";
    private static float _asideUntil;

    /// <summary>A description of a scene or picture. A direction of the guide goes first, but then it is said again (Direction).</summary>
    internal static void Aside(string text, bool interrupt)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var now = UnityEngine.Time.realtimeSinceStartup;
        float from = interrupt ? now : UnityEngine.Mathf.Max(_asideUntil, now);
        Speak(text, interrupt);
        _aside = text;
        _asideUntil = from + Seconds(text);
    }

    /// <summary>
    /// The guide's own directions, spoken as the player walks: news and talk that closes by itself are read to their end first (an achievement
    /// or a memory link mid-walk, heard in the whole-game run); a description they cut off follows them, once.
    /// An urgent one, between enemies, goes before news too, and the news follows it.
    /// </summary>
    internal static void Direction(string text, bool urgent)
    {
        bool cuts = urgent || !(NewsSpeaking || UnityEngine.Time.realtimeSinceStartup < _talkUntil);
        string again = cuts && !urgent && UnityEngine.Time.realtimeSinceStartup < _asideUntil - 0.5f ? _aside : "";
        Speak(text, cuts);
        if (again.Length > 0) Speak(again, interrupt: false);
        if (urgent && NewsSpeaking) { string news = _news; _newsUntil = 0f; News(news); }
    }

    private static string _news = "";
    private static float _newsUntil;

    /// <summary>True while news is still being read.</summary>
    internal static bool NewsSpeaking => UnityEngine.Time.realtimeSinceStartup < _newsUntil;

    /// <summary>Stop all speech immediately.</summary>
    internal static void Silence()
    {
        if (TestMode.On && !TestMode.Speak) return;
        PrismSpeech.Silence();
    }

    /// <summary>Called from Application.quitting.</summary>
    internal static void Shutdown() => PrismSpeech.Shutdown();
}
