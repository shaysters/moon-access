using System;
using System.Collections.Generic;
using System.Linq;
using MoonAccess.World;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// The whac-a-mole machine (main game, map 82, keyboard version) by ear.
/// Nine holes, three rows of three. A mole stays up 1.5 seconds; the arrow
/// keys move the mallet one hole each 0.15 seconds, and Enter hits.
///
/// Read from the map's own events: events 9, 10 and 12 set the variables
/// "1" to "9" while a mole is up (left to right, top row first; event 30
/// compares them with "mallet pos x" and "mallet pos y", both 1 to 3), and
/// "HammerTime BEGINS" is on while the game runs.
///
/// Sounds: a tone for every mole, in the left ear, the middle or the right
/// ear for its column, high, medium or low for its row. A soft click of the
/// same place for each move of the mallet. Two quick high clicks when the
/// mallet is over a mole: hit now.
/// </summary>
internal static class MoleNarrator
{
    private const int Rate = 44100, MapId = 82;
    private static readonly GameVar Running = new("HammerTime BEGINS"), X = new("mallet pos x"), Y = new("mallet pos y");
    private static readonly float[] RowPitch = { 1047f, 659f, 392f };

    private static GameVariableReference?[]? _moles;
    private static readonly bool[] _up = new bool[9];
    private static int _mallet = -1;
    private static bool _ready;
    private static AudioSource[]? _columns;
    private static AudioClip[]? _tones, _clicks;
    private static AudioClip? _readyClip;

    /// <summary>The hole of the last mole heard, and whether the hit-now click sounded (for the test player).</summary>
    internal static int LastHeard { get; private set; } = -1;
    internal static bool Ready => _ready;
    internal static int Mallet => _mallet;

    internal static bool Playing => MapModel.Map is { } m && m.mapId == MapId && Running.Get() is { boolValue: true } && !DialogueNarrator.Showing; // the switch stays on through "Time's up"

    /// <summary>Extra words for the choice between the two versions of the game.</summary>
    internal static string? Hint(string choice)
    {
        if (MapModel.Map is not { } m || m.mapId != 71) return null;
        if (choice.StartsWith("Use mouse")) return T("This one needs sight.");
        if (choice.StartsWith("Use keyboard"))
            return T("This one can be played by ear. There are nine holes, three rows of three, and the mallet starts at the top left. A tone tells you where a mole comes up: left ear, middle or right ear for the column, high, medium or low for the row. Move the mallet with <arrows>. Two quick clicks mean you are over a mole: press <Enter> to hit it.");
        return null;
    }

    internal static void Tick()
    {
        try
        {
            if (!Playing) { _moles = null; _mallet = -1; _ready = false; LastHeard = -1; return; }
            if (_moles == null) { _moles = FindMoles(); Array.Clear(_up, 0, 9); }
            if (_columns == null) MakeSounds();
            int x = Num(X) - 1, y = Num(Y) - 1, at = y * 3 + x;
            if (at != _mallet && x is >= 0 and < 3 && y is >= 0 and < 3)
            {
                if (_mallet >= 0) _columns![x].PlayOneShot(_clicks![y], 0.25f * ModSettings.Volume);
                _mallet = at; _ready = false;
            }
            for (int i = 0; i < 9; i++)
            {
                bool up = _moles[i]?.gameVariable is { boolValue: true };
                if (up && !_up[i]) { _columns![i % 3].PlayOneShot(_tones![i / 3], 0.5f * ModSettings.Volume); LastHeard = i; Plugin.Log.LogInfo($"[Mole] up in hole {i + 1}."); }
                _up[i] = up;
            }
            bool ready = _mallet >= 0 && _up[_mallet];
            if (ready && !_ready) _columns![1].PlayOneShot(_readyClip!, 0.35f * ModSettings.Volume);
            _ready = ready;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Mole] {ex}"); }
    }

    /// <summary>For the sound glossary: 0 a mole in hole i, 1 the mallet click at hole i, 2 "hit now".</summary>
    internal static void Sample(int kind, int i)
    {
        if (_columns == null) MakeSounds();
        if (kind == 0) _columns![i % 3].PlayOneShot(_tones![i / 3], 0.5f * ModSettings.Volume);
        else if (kind == 1) _columns![i % 3].PlayOneShot(_clicks![i / 3], 0.25f * ModSettings.Volume);
        else _columns![1].PlayOneShot(_readyClip!, 0.35f * ModSettings.Volume);
    }

    private static int Num(GameVar v) => v.Get() is { } x ? Mathf.RoundToInt(x.numValue) : 0;

    /// <summary>The variables the events themselves set: plain digits are too common to look up by name.</summary>
    private static GameVariableReference?[] FindMoles()
    {
        var found = new GameVariableReference?[9];
        foreach (var ev in MapModel.Map!.tileEvents)
        {
            var scheme = ev == null ? null : EventInfo.Trigger(ev)?.cutsceneParams.cutsceneGraph?.cutsceneScheme;
            if (scheme == null) continue;
            foreach (var set in scheme.Commands.OfType<SetGameVariableCommand>())
                if (set.targetGameVariableRef.gameVariable is { } v && v.name.Length == 1 && v.name[0] is >= '1' and <= '9') found[v.name[0] - '1'] = set.targetGameVariableRef;
        }
        int n = found.Count(f => f != null);
        if (n == 9) Plugin.Log.LogInfo("[Mole] all nine holes found."); else Plugin.Log.LogError($"[Mole] only {n} of 9 holes found.");
        return found;
    }

    private static void MakeSounds()
    {
        var go = new GameObject("MoonAccess Whac-a-mole") { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(go);
        _columns = new[] { -1f, 0f, 1f }.Select(pan =>
        {
            var s = go.AddComponent<AudioSource>();
            s.spatialBlend = 0f; s.playOnAwake = false; s.panStereo = pan;
            return s;
        }).ToArray();
        _tones = RowPitch.Select(p => Clip(0.22f, t => Mathf.Sin(2f * Mathf.PI * p * t) * Mathf.Min(1f, t / 0.005f) * Mathf.Exp(-t * 9f))).ToArray();
        _clicks = RowPitch.Select(p => Clip(0.04f, t => Mathf.Sin(2f * Mathf.PI * p * t) * Mathf.Min(1f, t / 0.002f) * Mathf.Exp(-t * 110f))).ToArray();
        _readyClip = Clip(0.09f, t => { float u = t % 0.045f; return Mathf.Sin(2f * Mathf.PI * 2200f * u) * Mathf.Min(1f, u / 0.001f) * Mathf.Exp(-u * 130f); });
    }

    private static AudioClip Clip(float seconds, Func<float, float> wave)
    {
        int n = (int)(Rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++) data[i] = wave(i / (float)Rate) * 0.8f;
        var clip = AudioClip.Create("mole", n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
