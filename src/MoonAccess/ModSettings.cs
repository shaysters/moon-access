using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MoonAccess;

/// <summary>
/// The mod's own settings, opened with M while the player can walk or plays a
/// puzzle or whac-a-mole. What makes the game easier is off until switched on. Up and
/// Down move, Left, Right or Enter change, M or Escape close. The game is
/// paused and gets no keys meanwhile: InputWrapper answers "nothing pressed"
/// (InputWrapper.cs: IsActionPressed 123, AnyActionPressed 111,
/// GetMovementVector 202, GetMovementVectorInt 211), which is where every
/// menu, event and the player's walking read their keys. Choices are kept in
/// a small file next to BepInEx's own; nobody needs to open it.
/// </summary>
internal static class ModSettings
{
    private sealed class Item
    {
        internal string Key = "", Name = "", Help = "";
        internal bool IsVolume, IsList, IsGlossary;
        internal string[]? Choices;      // a choice of several: Value is the one chosen
        internal int Value = 1, Min;
        internal Func<bool>? Shown;      // null: always
        internal string Say => IsGlossary ? N(Describe.SoundGlossary.Count, $"{Describe.SoundGlossary.Count} sound", $"{Describe.SoundGlossary.Count} sounds") : Key == "language" && Value > 0 ? Choices![Mathf.Min(Value, Choices.Length - 1)] : Choices != null ? T(Choices[Mathf.Clamp(Value, 0, Choices.Length - 1)]) : IsList ? Describe.Achievements.List(out int n) is { Count: > 0 } all ? F($"{n} of {all.Count} unlocked") : (Describe.Achievements.OnSteam ? T("Steam has none for this game") : T("not available without Steam")) : IsVolume ? F($"{Value} percent") : Value != 0 ? T("on") : T("off");
    }

    private static readonly Item[] Items = new Item[]
    {
        new() { Key = "footsteps", Name = K("Footsteps"), Help = K("A soft step for every tile you walk.") },
        new() { Key = "walltones", Name = K("Wall tones"), Value = 0, Help = K("Quiet tones for walls near you.") },
        new() { Key = "directions", Name = K("Directions"), Value = 0, Choices = new[] { K("up, down, left and right"), K("north, south, east and west"), K("clock face") },
            Help = K("How directions are said. Up on the screen is north, and 12 o'clock. Keys keep their own names.") },
        new() { Key = "dangers", Name = K("Danger sounds"), Help = K("A buzzing sound for each enemy or trap near you.") },
        new() { Key = "places", Name = K("Say place names"), Help = K("The name of a place when you arrive.") },
        new() { Key = "pictures", Name = K("Describe pictures"), Help = K("Drawings and pictures shown on the screen.") },
        new() { Key = "scenes", Name = K("Describe scenes"), Help = K("What happens in the story: who comes, goes or turns away.") },
        new() { Key = "emotes", Name = K("Say what appears over heads"), Help = K("Exclamation marks, question marks and other small pictures over people.") },
        new() { Key = "puzzlehints", Name = K("Puzzle hints"), Value = 0, Shown = () => MainGame, Help = K("In a memento puzzle, <N> tells you a line to turn over.") },
        new() { Key = "puzzleskip", Name = K("Skipping puzzles"), Value = 0, Shown = () => MainGame, Help = K("In a memento puzzle, <End>, twice, skips it.") },
        new() { Key = "speed", Name = K("Speed of action parts"), IsVolume = true, Value = 100, Min = 30, Shown = () => !Minisode2,
            Help = Minisode1 ? K("Lower gives you more time: Neil's game runs slower, enemies and you alike.") : K("Lower gives you more time: whac-a-mole and the places with enemies run slower.") },
        new() { Key = "hearts", Name = K("Lose hearts in Neil's game"), Shown = () => Minisode1, Help = K("Off means an enemy that hits you takes no heart, so you never start a level over.") },
        new() { Key = "holdshots", Name = K("Hold back shots where there is no gap"), Shown = () => Minisode1, Help = K("In Neil's game, some shots come too close together for anyone to get by. The mod then keeps the next one away for you. When there is no way out among the enemies, none of them can hurt you until the next safe square.") },
        new() { Key = "holdshots", Name = K("Keep shot zombies down when there are too many"), Shown = () => MainGame, Help = K("In the school hallway, zombies you shot get up again after 4 seconds, sometimes faster than anyone can shoot. The mod then keeps them down until you are past. When something thrown at you leaves no way to dodge, the mod makes it miss you.") },
        new() { Key = "peoplewait", Name = K("People wait when you are guided to them"), Help = K("Someone who walks about stands still once the guide has brought you to them, until you walk on.") },
        new() { Key = "volume", Name = K("Volume of the mod's sounds"), IsVolume = true, Value = 100, Help = "" },
        new() { Key = "language", Name = K("Language of the mod"), Value = 0, Choices = new[] { K("the same as the game") }.Concat(All.Select(l => l.own)).ToArray(),
                Help = K("The language of everything the mod itself says. The game's own texts stay in the language of the game.") },
        new() { Key = "keys", Name = K("Keyboard layout"), Value = 0, Choices = new[] { K("full"), K("compact") },
            Help = K("Compact is for keyboards without Page Up, Page Down, Home and End: <previous> and <next> choose the previous and next item, <first> and <last> the previous and next group. The full keys keep working.") },
        new() { Key = "updates", Name = K("Announce updates"), Help = K("When a newer version of the mod is out, you hear it on the main menu or once you can walk. The mod asks GitHub once at every start and sends nothing else.") },
        new() { Key = "glossary", Name = K("Sound glossary"), IsGlossary = true, Help = K("Every sound of the mod and what it means. <Enter> opens it.") },
        new() { Key = "achievements", Name = K("Achievements"), IsList = true, Help = K("<Enter> opens the list.") },
    }.Where(i => i.Shown == null || i.Shown()).ToArray();

    internal static bool MainGame => !Minisode1 && !Minisode2;
    private static bool Minisode1 => Application.productName.EndsWith("Minisode 1");
    private static bool Minisode2 => Application.productName.EndsWith("Minisode 2");

    internal static bool Footsteps => On("footsteps");
    internal static bool WallTones { get => On("walltones"); set { Get("walltones").Value = value ? 1 : 0; Save(); } }
    internal static bool Dangers => On("dangers");
    internal static bool Places => On("places");
    internal static bool Pictures => On("pictures");
    internal static bool Scenes => On("scenes");
    internal static bool Emotes => On("emotes");
    internal static bool PuzzleHints => MainGame && On("puzzlehints");
    internal static bool PuzzleSkip => MainGame && On("puzzleskip");
    internal static bool KeepHearts => Minisode1 && !On("hearts");
    internal static bool HoldShots => !Minisode2 && On("holdshots");
    internal static bool PeopleWait => On("peoplewait");
    internal static bool Updates => On("updates");
    internal static float Volume => Get("volume").Value / 100f;
    /// <summary>Comma, period and the square brackets stand in for Page Up, Page Down, Home and End (KeyLayout).</summary>
    /// <summary>0 the same as the game, else one more than the place in Lang.All.</summary>
    internal static int Language => Get("language").Value;
    internal static void SaveLanguage() => Save();
    internal static bool CompactKeys => On("keys");
    /// <summary>0 up, down, left, right; 1 north, south, east, west; 2 clock face (MapModel.DirWord).</summary>
    internal static int Directions => Get("directions").Value;

    internal static bool Open { get; private set; }
    private static bool _letGo;      // closed, but the key that closed it is still down
    private static float _closedAt;
    private static int _at;
    private static float _timeScale = 1f;

    /// <summary>Open, or closed just now with the key that did it still down.</summary>
    internal static bool Busy => Blocking;
    private static bool Blocking => Open || _letGo;
    private static Item Get(string key) => Items.First(i => i.Key == key);
    private static bool On(string key) => Get(key).Value != 0;
    private static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "MoonAccess.settings.txt");

    internal static void Attach(Harmony harmony)
    {
        Load();
        foreach (var name in new[] { "IsActionPressed", "AnyActionPressed", "GetMovementVector", "GetMovementVectorInt" })
        {
            var found = AccessTools.GetDeclaredMethods(typeof(InputWrapper)).Where(m => m.Name == name).ToList();
            if (found.Count == 0) Plugin.Log.LogError($"[Settings] InputWrapper.{name} not found; the game hears keys while the settings are open.");
            foreach (var m in found) harmony.Patch(m, prefix: new HarmonyMethod(typeof(ModSettings), nameof(NoKeys)) { priority = Priority.First });
        }
    }

    // ---- Slower action ----

    // GameManager.timeScaleMultiplier (GameManager.cs:75) is the game's own
    // speed: enemies, walking, waits and the countdown (ControlTimerManager.cs:30)
    // all run on it; sound, speech and the lock on held keys do not.
    private static bool _slowed;

    /// <summary>The speed the action parts run at now, 1 for the game's own.</summary>
    internal static float ActionSpeed => _slowed ? Mathf.Clamp(Get("speed").Value / 100f, 0.1f, 1f) : 1f;
    /// <summary>It cannot be set any slower.</summary>
    internal static bool ActionSlowest => Minisode2 || Get("speed").Value <= Get("speed").Min;

    private static void Pace()
    {
        if (Open) return; // the pause of the open settings must stay
        float speed = Minisode2 ? 1f : Get("speed").Value / 100f;
        bool slow = speed < 1f && (World.Dangers.Action || Describe.MoleNarrator.Playing);
        if (!slow && !_slowed) return;
        var game = ScenarioForge.GameManagementBehaviour<ScenarioForge.GameManager>.Instance;
        float want = slow ? speed : 1f;
        if (Mathf.Abs(game.timeScaleMultiplier - want) > 0.001f) { game.timeScaleMultiplier = want; Plugin.Log.LogInfo($"[Settings] the game runs at {want:P0}."); }
        _slowed = slow;
    }

    /// <summary>For the test player, which has no settings of its own.</summary>
    internal static void Try(string key, int value) { if (TestMode.On && Items.FirstOrDefault(i => i.Key == key) is { } i) i.Value = value; }

    // ---- The list of achievements ----

    private static List<string>? _list;
    private static int _listAt;
    internal static bool ListOpen => _list != null || _glossary;
    private static bool _glossary;

    private static void OnGlossaryKey(Key key)
    {
        switch (key)
        {
            case Key.M: case Key.Escape: case Key.LeftArrow:
                _glossary = false; Describe.SoundGlossary.Stop(); SpeechRouter.Speak(Line()); return;
            case Key.DownArrow: SpeechRouter.Speak(Describe.SoundGlossary.Move(1)); return;
            case Key.UpArrow: SpeechRouter.Speak(Describe.SoundGlossary.Move(-1)); return;
            case Key.Home: SpeechRouter.Speak(Describe.SoundGlossary.To(0)); return;
            case Key.End: SpeechRouter.Speak(Describe.SoundGlossary.To(int.MaxValue)); return;
            case Key.K: SpeechRouter.Speak(Describe.SoundGlossary.Move(0)); return; // repeat, as everywhere else
            case Key.Enter: case Key.NumpadEnter: case Key.Space: case Key.RightArrow:
                Describe.SoundGlossary.Play(); return;
        }
    }

    private static void OnListKey(Key key)
    {
        switch (key)
        {
            case Key.M: case Key.Escape: case Key.LeftArrow:
                _list = null; SpeechRouter.Speak(Line()); return;
            case Key.DownArrow: _listAt = (_listAt + 1) % _list!.Count; break;
            case Key.UpArrow: _listAt = (_listAt + _list!.Count - 1) % _list.Count; break;
            case Key.Home: _listAt = 0; break;
            case Key.End: _listAt = _list!.Count - 1; break;
        }
        SpeechRouter.Speak($"{_list![_listAt]} {Of(_listAt + 1, _list.Count)}");
    }

    // The return values become false or a zero vector.
    public static bool NoKeys() => !Blocking;

    internal static void Tick()
    {
        Pace();
        Describe.SoundGlossary.Tick();
        var kb = Keyboard.current;
        // Only the keys that close the settings are waited for: the game must not take Escape as its own. Any other
        // key, or a controller stick at rest a little to one side, once kept every key of the game and the mod dead.
        if (_letGo && (Time.realtimeSinceStartup - _closedAt > 2f || !(kb != null && (kb[Key.Escape].isPressed || kb[KeyLayout.Of(kb, Key.M)].isPressed)) && !Pad.ClosingHeld)) _letGo = false;
        if (Pad.Pressed() is { } button && (Open || button == Key.M)) { OnKey(button); return; }
        if (kb == null) return;
        if (!Open)
        {
            if (KeyLayout.Pressed(kb, Key.M)) OnKey(Key.M);
            return;
        }
        foreach (var key in new[] { Key.M, Key.Escape, Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow, Key.Enter, Key.NumpadEnter, Key.Space, Key.Home, Key.End, Key.K })
            if (KeyLayout.Pressed(kb, key)) { OnKey(key); break; }
    }

    internal static void OnKey(Key key)
    {
        CutCheck.Key();
        if (!Open)
        {
            if (key != Key.M || Describe.MenuNarrator.Typing || Describe.DialogueNarrator.Showing || Describe.MenuNarrator.Showing
                || World.MapModel.Map == null
                || !(World.MapWatcher.PlayerHasControl() || Describe.PuzzleNarrator.Playing || Describe.MoleNarrator.Playing)) return;
            Open = true; _at = 0;
            _timeScale = Time.timeScale; Time.timeScale = 0f;
            SpeechRouter.Speak($"{T("Mod settings.")} {Line()} {T("Up and down to move, left and right to change, <M> to close.")}");
            return;
        }
        if (_list != null) { OnListKey(key); return; }
        if (_glossary) { OnGlossaryKey(key); return; }
        var item = Items[_at];
        switch (key)
        {
            case Key.M: case Key.Escape:
                Open = false; _letGo = true; _closedAt = Time.realtimeSinceStartup; _glossary = false; Describe.SoundGlossary.Stop();
                Time.timeScale = _timeScale;
                SpeechRouter.Speak(T("Closed."));
                return;
            case Key.DownArrow: _at = (_at + 1) % Items.Length; break;
            case Key.UpArrow: _at = (_at + Items.Length - 1) % Items.Length; break;
            case Key.Home: _at = 0; break;
            case Key.End: _at = Items.Length - 1; break;
            case Key.K: break;
            default:
                if (item.IsList)
                {
                    if (key == Key.LeftArrow) break;
                    var all = Describe.Achievements.List(out _);
                    if (all.Count == 0) break;
                    _list = all; _listAt = 0;
                    SpeechRouter.Speak($"{_list[0]} {Of(1, _list.Count)} {T("Up and down to move, <M> to go back.")}");
                    return;
                }
                if (item.IsGlossary)
                {
                    if (key == Key.LeftArrow) break;
                    _glossary = true;
                    SpeechRouter.Speak(Describe.SoundGlossary.Open());
                    return;
                }
                if (item.Choices != null) item.Value = (item.Value + (key == Key.LeftArrow ? item.Choices.Length - 1 : 1)) % item.Choices.Length;
                else if (item.IsVolume) item.Value = Mathf.Clamp(item.Value + (key == Key.LeftArrow ? -10 : 10), item.Min, 100);
                else item.Value = 1 - item.Value;
                Save();
                SpeechRouter.Speak(Capital(item.Say) + ".");
                return;
        }
        SpeechRouter.Speak(Line());
    }

    private static string Line() => $"{T(Items[_at].Name)}, {Items[_at].Say}. {Of(_at + 1, Items.Length)} {T(Items[_at].Help)}".TrimEnd();

    // The installer asks for the keyboard and leaves the answer beside the mod. It counts once, so whoever chose last, in the
    // installer or here, has their way.
    private static string _asked = "";

    private static void Load()
    {
        // Test runs neither read nor change what the player chose.
        if (TestMode.On) return;
        Read(FilePath);
        if (Installer(Path.Combine(Path.GetDirectoryName(typeof(ModSettings).Assembly.Location)!, "MoonAccess.installer.txt"))) Save();
    }

    /// <summary>Takes over a new answer given to the installer.</summary>
    internal static bool Installer(string file)
    {
        try
        {
            string answer = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            if (answer.Length == 0 || answer == _asked) return false;
            _asked = answer;
            Get("keys").Value = answer == "compact" ? 1 : 0;
            return true;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Settings] the installer's answer was not read: {ex.Message}"); return false; }
    }

    internal static void Read(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var lines = new Dictionary<string, string>();
            foreach (var l in File.ReadAllLines(path)) if (l.Split('=') is { Length: 2 } kv) lines[kv[0].Trim()] = kv[1].Trim();
            if (lines.TryGetValue("game", out var last)) LastOfGame = last;
            if (lines.TryGetValue("installer", out var asked)) _asked = asked;
            foreach (var i in Items) if (lines.TryGetValue(i.Key, out var v) && int.TryParse(v, out int n)) i.Value = i.IsVolume ? Mathf.Clamp(n, i.Min, 100) : i.Choices != null ? Mathf.Clamp(n, 0, i.Choices.Length - 1) : n == 0 ? 0 : 1;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Settings] not read: {ex.Message}"); }
    }

    private static void Save()
    {
        if (!TestMode.On) Write(FilePath);
    }

    internal static void Write(string path)
    {
        try { File.WriteAllLines(path, Items.Where(i => !i.IsList && !i.IsGlossary).Select(i => $"{i.Key}={i.Value}").Append($"game={LastOfGame}").Append($"installer={_asked}")); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Settings] not saved: {ex.Message}"); }
    }
}
