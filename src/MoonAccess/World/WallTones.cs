using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Four quiet tones for the nearest blocked step up, down, left and right
/// (walls, people and the map edge alike). Up is high, down is low, left
/// and right are in the matching ear. Loudest when the very next step is
/// blocked, fainter one and two tiles away, silent beyond that. Off until the
/// player turns them on. Silent whenever the player has no control.
/// </summary>
internal static class WallTones
{
    private const int Rate = 44100;
    private static readonly float[] VolumeAt = { 0.14f, 0.05f, 0.02f };
    // Same order as MapModel.Dirs: up, right, down, left.
    private static readonly float[] Pitches = { 660f, 440f, 220f, 440f };
    private static readonly float[] Pans = { 0f, 1f, 0f, -1f };

    private static readonly AudioSource?[] _sources = new AudioSource?[4];
    private static readonly float[] _target = new float[4];
    private static float _nextCheck;

    internal static bool On => ModSettings.WallTones;

    internal static void Toggle()
    {
        ModSettings.WallTones = !On;
        SpeechRouter.Speak(On ? T("Wall tones on.") : T("Wall tones off."));
    }

    internal static string Levels => string.Join(", ", _target);

    internal static void Tick()
    {
        if (!On && _sources[0] == null) return;
        float now = Time.realtimeSinceStartup;
        if (now >= _nextCheck)
        {
            _nextCheck = now + 0.05f;
            bool live = On && !ModSettings.ListOpen && MapModel.Map != null && MapWatcher.PlayerHasControl();
            for (int i = 0; i < 4; i++) _target[i] = live ? VolumeFor(MapModel.Dirs[i]) * ModSettings.Volume : 0f;
        }
        for (int i = 0; i < 4; i++)
        {
            var s = _sources[i];
            if (s == null)
            {
                if (_target[i] <= 0f) continue;
                s = _sources[i] = Make(i);
            }
            // Glide, so changes do not click.
            s.volume = Mathf.MoveTowards(s.volume, _target[i], Time.unscaledDeltaTime * 1.5f);
        }
    }

    private static float VolumeFor(RPGDir4 dir)
    {
        var tile = MapModel.PlayerTile!.Value;
        for (int n = 0; n < VolumeAt.Length; n++)
        {
            if (MapModel.CanStep(tile, dir) != StepResult.Open) return VolumeAt[n];
            tile = MapModel.Step(tile, dir);
        }
        return 0f;
    }

    private static AudioSource? _sample;
    private static AudioClip?[] _sampleClips = new AudioClip?[4];

    /// <summary>
    /// For the sound glossary: the tone for one side (MapModel.Dirs order: up, right, down, left),
    /// as loud as for a wall right next to you, then as for one two tiles away.
    /// </summary>
    internal static void Sample(int i)
    {
        if (_sample == null)
        {
            var go = new GameObject("MoonAccess Wall Tone sample") { hideFlags = HideFlags.HideAndDontSave };
            Object.DontDestroyOnLoad(go);
            _sample = go.AddComponent<AudioSource>();
            _sample.spatialBlend = 0f; _sample.playOnAwake = false;
        }
        if (_sampleClips[i] == null)
        {
            // The looping tone's own wave, 0.7 s near, a gap, 0.7 s faint, with soft edges.
            int part = (int)(Rate * 0.7f), gap = (int)(Rate * 0.25f);
            var data = new float[part * 2 + gap];
            for (int n = 0; n < data.Length; n++)
            {
                bool second = n >= part + gap;
                if (!second && n >= part) continue;
                int k = second ? n - part - gap : n;
                float edge = Mathf.Min(1f, Mathf.Min(k, part - k) / (Rate * 0.03f));
                data[n] = Mathf.Sin(2f * Mathf.PI * Pitches[i] * n / Rate) * 0.7f * edge * (second ? VolumeAt[2] : VolumeAt[0]);
            }
            var clip = AudioClip.Create("wall tone sample", data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            _sampleClips[i] = clip;
        }
        _sample.panStereo = Pans[i];
        _sample.PlayOneShot(_sampleClips[i]!, ModSettings.Volume);
    }

    private static AudioSource Make(int i)
    {
        var go = new GameObject("MoonAccess Wall Tone " + MapModel.DirWord(MapModel.Dirs[i])) { hideFlags = HideFlags.HideAndDontSave };
        Object.DontDestroyOnLoad(go);
        // One second holds a whole number of cycles, so the loop is seamless.
        var data = new float[Rate];
        for (int n = 0; n < Rate; n++) data[n] = Mathf.Sin(2f * Mathf.PI * Pitches[i] * n / Rate) * 0.7f;
        var clip = AudioClip.Create("wall tone", Rate, 1, Rate, false);
        clip.SetData(data, 0);
        var s = go.AddComponent<AudioSource>();
        s.clip = clip; s.loop = true; s.spatialBlend = 0f; s.panStereo = Pans[i]; s.volume = 0f;
        s.Play();
        return s;
    }
}
