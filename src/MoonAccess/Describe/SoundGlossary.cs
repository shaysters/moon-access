using System;
using System.Collections.Generic;
using System.Linq;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// Every sound the mod makes, with what it means, in the mod settings ("Sound glossary").
/// Up and down move through them; Enter or right plays the one chosen. The sounds come from
/// the same code that plays them in the game (StepSound, WallTones, Dangers, MoleNarrator),
/// timed on the real clock because the game stands still while the settings are open.
/// </summary>
internal static class SoundGlossary
{
    private sealed class Entry
    {
        internal string Name = "", Means = "";
        internal Func<IEnumerable<(float wait, Action play)>> Sound = () => Enumerable.Empty<(float, Action)>();
    }

    private static bool Minisode1 => Application.productName.EndsWith("Minisode 1");
    private static bool Minisode2 => Application.productName.EndsWith("Minisode 2");
    private static bool MainGame => !Minisode1 && !Minisode2;

    private static List<Entry>? _entries;
    private static List<Entry> Entries => _entries ??= Build();

    private static List<Entry> Build()
    {
        var all = new List<Entry>
        {
            new() { Name = T("Footsteps"), Means = T("A soft step for every tile you walk, left and right foot in turn. Where the game has footsteps of its own, you hear those instead."),
                Sound = () => Enumerable.Range(0, 4).Select(i => (i == 0 ? 0f : 0.35f, (Action)(() => Sound.StepSound.Sample(i % 2 == 1)))) },
        };
        // In the direction words the player chose (Open builds the list anew).
        string[] side = World.MapModel.Dirs.Select(World.MapModel.SideWord).ToArray(), way = World.MapModel.Dirs.Select(World.MapModel.Toward).ToArray();
        string above = World.MapModel.Side(RPGDir4.Up), below = World.MapModel.Side(RPGDir4.Down);
        string[] how = { T("a high tone in both ears"), T("a middle tone in the right ear"), T("a low tone in both ears"), T("a middle tone in the left ear") };
        foreach (int i in new[] { 0, 2, 3, 1 })
            all.Add(new() { Name = F($"Wall tone, {side[i]}"), Means = F($"{Capital(how[i])}: something blocks your way {way[i]}. You hear it as for a wall right next to you, then as for one two tiles away. Wall tones are off until you switch them on."),
                Sound = () => new[] { (0f, (Action)(() => World.WallTones.Sample(i))) } });
        if (!Minisode2)
        {
            all.Add(new() { Name = T("Danger close by, on your left"), Means = T("A buzzing pulse in the left ear, fast and loud: an enemy or trap one or two steps away. The closer it is, the faster and louder."),
                Sound = () => Pulses(new Vector2Int(-2, 0), false, 1.6f) });
            all.Add(new() { Name = T("Danger far away, on your right"), Means = T("A slow, quiet buzz in the right ear: a danger several steps away."),
                Sound = () => Pulses(new Vector2Int(6, 0), false, 2.4f) });
            all.Add(new() { Name = F($"Danger {above}, then {below}"), Means = F($"A higher buzz means the danger is {above}; a lower one, {below}."),
                Sound = () => Pulses(new Vector2Int(0, -4), false, 1.2f).Concat(Pulses(new Vector2Int(0, 4), false, 1.2f, 0.4f)) });
            all.Add(new() { Name = T("A trap that stays put"), Means = T("A much higher buzz: something that does not walk around, such as spikes in the floor."),
                Sound = () => Pulses(new Vector2Int(0, -2), true, 1.4f) });
        }
        if (MainGame)
        {
            all.Add(new() { Name = T("Whac-a-mole: a mole comes up"), Means = T("A tone for each mole: left ear, middle or right ear for its column; high, medium or low for its row. You hear the top left hole, the middle one, then the bottom right."),
                Sound = () => new[] { 0, 4, 8 }.Select((h, k) => (k == 0 ? 0f : 0.6f, (Action)(() => MoleNarrator.Sample(0, h)))) });
            all.Add(new() { Name = T("Whac-a-mole: the mallet moves"), Means = T("A soft click from the hole the mallet is now over, in the same place as that hole's tone."),
                Sound = () => new[] { 0, 1, 2, 5, 8 }.Select((h, k) => (k == 0 ? 0f : 0.25f, (Action)(() => MoleNarrator.Sample(1, h)))) });
            all.Add(new() { Name = T("Whac-a-mole: hit now"), Means = T("Two quick high clicks: the mallet is over a mole. Press <Enter> to hit it."),
                Sound = () => new[] { (0f, (Action)(() => MoleNarrator.Sample(2, 4))) } });
        }
        return all;
    }

    private static IEnumerable<(float, Action)> Pulses(Vector2Int off, bool still, float seconds, float first = 0f)
    {
        float wait = first, spent = 0f;
        while (spent < seconds)
        {
            float next = 0f;
            yield return (wait, () => next = World.Dangers.Sample(off, still));
            wait = next; spent += next;
        }
    }


    // ---- The open list ----

    private static int _at;
    private static IEnumerator<(float wait, Action play)>? _playing;
    private static Action? _due;
    private static float _dueAt, _lastAt;

    internal static int Count => Entries.Count;

    internal static string Open()
    {
        _at = 0; _entries = null; Stop();
        return $"{Line()} {T("Up and down to move, <Enter> to hear it, <M> to go back.")}";
    }

    internal static string Move(int by)
    {
        _at = (_at + by + Entries.Count) % Entries.Count; Stop();
        return Line();
    }

    internal static string To(int at) { _at = Mathf.Clamp(at, 0, Entries.Count - 1); Stop(); return Line(); }

    private static string Line() => $"{Entries[_at].Name}. {Entries[_at].Means} {Of(_at + 1, Entries.Count)}";

    internal static void Play()
    {
        _playing = Entries[_at].Sound().GetEnumerator();
        _due = null; _lastAt = Time.realtimeSinceStartup;
        if (TestMode.On) Plugin.Log.LogInfo($"[SoundGlossary] playing '{Entries[_at].Name}'.");
    }

    internal static void Stop() { _playing = null; _due = null; }

    /// <summary>Plays what is due; the game's clock stands still while the settings are open.</summary>
    internal static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        while (_playing != null)
        {
            if (_due != null)
            {
                if (now < _dueAt) return;
                var play = _due; _due = null; Fire(play); _lastAt = now;
            }
            // Asked only now: a pulse's gap to the next depends on the pulse just played.
            if (!_playing.MoveNext()) { _playing = null; return; }
            _due = _playing.Current.play; _dueAt = _lastAt + _playing.Current.wait;
        }
    }

    private static void Fire(Action play)
    {
        try { play(); } catch (Exception ex) { Plugin.Log.LogWarning($"[SoundGlossary] {ex.GetType().Name}: {ex.Message}"); }
    }
}
