using System;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.Sound;

/// <summary>
/// A soft footstep each time a key press moves the player one tile, so a
/// blind player can count steps.
///
/// The game has its own footsteps, but only on tiles whose region has a
/// sound set (PlayerController.AtEndPosition → RPGEffectsManager
/// .PlayFootstepEffect, looked up in SystemDatabase.regionFootstepsData by
/// MapHandler.GetRegionInfo). Where the game will play one for the tile
/// being stepped onto, ours stays silent: one step, one sound.
///
/// The two sounds are made in code: short noise bursts, low-passed and
/// faded, alternating slightly in pitch like left and right feet. The
/// AudioSource lives on our own hidden object, made again if the game
/// destroys it (the plugin's own object dies right after Awake).
/// </summary>
internal static class StepSound
{
    private const int Rate = 44100;
    private const float Volume = 0.35f;

    private static AudioSource? _source;
    private static AudioClip? _left, _right;
    private static bool _useRight;

    /// <summary>How many step sounds were played (read by the walk test).</summary>
    internal static int Played { get; private set; }

    /// <summary>How many steps were left to the game's own footstep.</summary>
    internal static int LeftToGame { get; private set; }

    /// <summary>Will the game itself play a footstep on this tile?</summary>
    private static bool GameHasStepSound(Vector2Int tile)
    {
        var map = MapHandler.Instance;
        if (map == null || map.regionInfo == null) return false;
        var effects = GameManagementBehaviour<RPGEffectsManager>.Instance;
        if (effects == null || !effects.regionEffectsEnabled) return false;
        return GameManagementBehaviour<SystemDatabase>.Instance.regionFootstepsData
                   .TryGetValue(map.GetRegionInfo(tile), out var data) && HasClip(data);
    }

    private static bool HasClip(RegionFootstepData? data)
    {
        var subs = data?.footstepAudio?.subclips;
        if (subs == null) return false;
        foreach (var c in subs) if (c != null && c.audioClip != null) return true;
        return false;
    }

    /// <summary>Test mode: list every region footstep the game defines.</summary>
    internal static void LogGameSteps()
    {
        var table = GameManagementBehaviour<SystemDatabase>.Instance.regionFootstepsData;
        Plugin.Log.LogInfo($"[StepSound] game defines {table.Count} region footsteps.");
        foreach (var kv in table)
            Plugin.Log.LogInfo($"[StepSound]   region {kv.Key}: audible={HasClip(kv.Value)}");
    }

    /// <summary>For the sound glossary: one step, left foot or right, as heard when walking.</summary>
    internal static void Sample(bool right)
    {
        Ready();
        _source!.PlayOneShot(right ? _right : _left, Volume * ModSettings.Volume);
    }

    private static void Ready()
    {
        if (_source == null)
        {
            var go = new GameObject("MoonAccess Sounds") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _source = go.AddComponent<AudioSource>();
            _source.spatialBlend = 0f;
            _source.playOnAwake = false;
        }
        if (_left == null) _left = Make("step left", 0.16f, 1);
        if (_right == null) _right = Make("step right", 0.21f, 2);
    }

    /// <param name="target">The tile being stepped onto.</param>
    internal static void Play(Vector2Int target)
    {
        try
        {
            if (!ModSettings.Footsteps) return;
            if (GameHasStepSound(target)) { LeftToGame++; return; }
            Ready();
            _source!.PlayOneShot(_useRight ? _right : _left, Volume * ModSettings.Volume);
            _useRight = !_useRight;
            Played++;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[StepSound] {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <param name="smoothing">Low-pass amount per sample; higher sounds brighter.</param>
    private static AudioClip Make(string name, float smoothing, int seed)
    {
        int n = (int)(Rate * 0.07f);
        var data = new float[n];
        var rnd = new System.Random(seed);
        float a = 0f, b = 0f, peak = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float noise = (float)(rnd.NextDouble() * 2.0 - 1.0);
            a += (noise - a) * smoothing;
            b += (a - b) * smoothing;
            float env = Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * 55f);
            data[i] = b * env;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        for (int i = 0; i < n; i++) data[i] *= 0.8f / peak;
        var clip = AudioClip.Create(name, n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
