using System;
using System.Collections.Generic;
using HarmonyLib;
using MoonAccess.Patches;
using UnityEngine;

namespace MoonAccess.Probes;

/// <summary>
/// The mod's per-frame tick, driven by Harmony postfixes on game
/// Update methods (the plugin's own component dies right after Awake).
///
/// v0.20.0: store-independent. Primary source is
/// ScenarioForge.GameManager.Update (decompiled GameManager.cs:117,
/// "protected virtual void Update() { UpdateGameTimer(); }"). GameManager
/// is a GameManagementBehaviour singleton kept with DontDestroyOnLoad,
/// and RPGGameManager (the concrete class in all three SerenityForge
/// games) does not override Update, so the base method runs every frame
/// on any store's build. SteamManager.Update is patched too as a backup;
/// a frame counter makes the tick body run once per frame whichever
/// fires first.
/// </summary>
internal static class TickProbe
{
    private static readonly (string type, string method)[] Sources =
    {
        ("ScenarioForge.GameManager", "Update"),
        ("SteamManager",              "Update"),
    };

    private static int    _tickCount;
    private static int    _lastFrame = -1;
    private static float  _lastLog;
    private static bool   _firstTickLogged;
    private static bool   _sourcesLogged;
    private static string _lastScene = "<none>";
    private static readonly Dictionary<string, int> _sourceHits = new();

    /// <summary>Test mode (BugTest): one part fails on every frame.</summary>
    internal static bool Break;

    private static readonly (string name, Action run)[] Parts =
    {
        ("TestMode", TestMode.Apply), ("Failing", () => { if (Break) throw new InvalidOperationException("made to fail by BugTest"); }), ("VisualProbe", VisualProbe.Tick),
        ("Pictures", Describe.PictureDescriber.Tick), ("TimeLine", Describe.TimeLine.Tick), ("Dialogue", Describe.DialogueNarrator.Tick),
        ("TitleTap", TitleTap.Tick), ("Menus", Describe.MenuNarrator.Tick), ("Links", Describe.MemoryLinks.Tick),
        ("Puzzle", Describe.PuzzleNarrator.Tick), ("Moles", Describe.MoleNarrator.Tick), ("Credits", Describe.CreditsReader.Tick),
        ("MapWatcher", World.MapWatcher.Tick), ("Settings", ModSettings.Tick),
        ("Scanner", () => { if (!ModSettings.Busy) World.Scanner.Tick(); }), ("Pushes", World.Pushes.Tick), ("Riders", World.Riders.Tick),
        ("Guide", World.Guide.Tick), ("AutoWalk", World.AutoWalk.Tick), ("WallTones", World.WallTones.Tick), ("Dangers", World.Dangers.Tick),
        ("Mementos", World.MementoNews.Tick), ("SceneLog", World.SceneLog.Tick), ("EdgeTest", World.EdgeTest.Tick), ("TestDriver", TestDriver.Tick),
        ("MainMenu", MainMenuReadyPatch.Tick), ("Updates", Updates.Tick),
    };
    private static readonly long[] _spent = new long[Parts.Length];
    private static readonly int[] _failed = new int[Parts.Length];
    private static int _ticksAtLog;

    internal static void Attach(Harmony harmony)
    {
        int patched = 0;
        foreach (var (typeName, methodName) in Sources)
        {
            var t = AccessTools.TypeByName(typeName);
            var m = t == null ? null : AccessTools.DeclaredMethod(t, methodName);
            if (m == null)
            {
                Plugin.Log.LogInfo($"[TickProbe] tick source {typeName}.{methodName} not present in this build.");
                continue;
            }
            try
            {
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(TickProbe), nameof(OnSourceUpdate)));
                patched++;
                Plugin.Log.LogInfo($"[TickProbe] patched tick source {typeName}.{methodName}.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[TickProbe] patching {typeName}.{methodName} failed: {ex.Message}");
            }
        }
        if (patched == 0)
            Plugin.Log.LogError("[TickProbe] no tick source could be patched; the mod will not run per frame.");
    }

    /// <summary>Postfix shared by every tick source.</summary>
    public static void OnSourceUpdate(object __instance)
    {
        string name = __instance?.GetType().Name ?? "?";
        if (_sourceHits.TryGetValue(name, out var n))
            _sourceHits[name] = n + 1;
        else
        {
            _sourceHits[name] = 1;
            Plugin.Log.LogInfo($"[TickProbe] tick source '{name}' first fired at t={Time.realtimeSinceStartup:F2}s (frame {Time.frameCount}).");
        }

        int frame = Time.frameCount;
        if (frame == _lastFrame) return;
        _lastFrame = frame;
        OnTick();
    }

    private static void OnTick()
    {
        _tickCount++;
        var now = Time.realtimeSinceStartup;

        long at = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < Parts.Length; i++)
        {
            // One part that fails must not silence the others: a blind player would be left with nothing.
            try { Parts[i].run(); }
            catch (Exception ex) { if (_failed[i]++ is < 3 or 600 or 6000) Plugin.Log.LogError($"[TickProbe] {Parts[i].name} failed ({_failed[i]} times): {ex}"); }
            long then = System.Diagnostics.Stopwatch.GetTimestamp();
            _spent[i] += then - at;
            at = then;
        }

        if (!_firstTickLogged)
        {
            _firstTickLogged = true;
            Plugin.Log.LogInfo($"[TickProbe] FIRST tick! t={now:F3}s");
            _lastLog = now;
            return;
        }

        try
        {
            var s = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            if (s.isLoaded && !string.IsNullOrEmpty(s.name) && s.name != _lastScene)
            {
                Plugin.Log.LogInfo(
                    $"[TickProbe] scene changed: '{_lastScene}' → '{s.name}' (idx={s.buildIndex}) at t={now:F2}s");
                _lastScene = s.name;
                SceneLoadProbe.OnTickReportActiveScene(s);
                Describe.PictureDescriber.OnSceneChanged();
                Describe.StartupAnnouncer.OnSceneEntered(s.name);
            }

            // Low-rate status log: every second for the first minute,
            // then every 30 seconds.
            float interval = now < 60f ? 1f : 30f;
            if (now - _lastLog >= interval)
            {
                _lastLog = now;
                if (!_sourcesLogged && _tickCount > 60)
                {
                    _sourcesLogged = true;
                    foreach (var kv in _sourceHits)
                        Plugin.Log.LogInfo($"[TickProbe] tick source '{kv.Key}' fired {kv.Value} times so far.");
                }
                // How much of each frame the mod takes, in milliseconds.
                int frames = Math.Max(1, _tickCount - _ticksAtLog);
                double unit = 1000.0 / System.Diagnostics.Stopwatch.Frequency / frames;
                double total = 0;
                var slow = new List<string>();
                for (int i = 0; i < Parts.Length; i++)
                {
                    double ms = _spent[i] * unit;
                    total += ms;
                    if (ms >= 0.2) slow.Add($"{Parts[i].name} {ms:F1}");
                    _spent[i] = 0;
                }
                _ticksAtLog = _tickCount;
                Plugin.Log.LogInfo(
                    $"[TickProbe] tick={_tickCount}, t={now:F2}s, scene='{s.name}' (idx={s.buildIndex}), {frames / interval:F0} frames a second, mod {total:F1} ms each{(slow.Count > 0 ? ": " + string.Join(", ", slow) : "")}, memory {GC.GetTotalMemory(false) >> 20} MB");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[TickProbe] tick handler threw: {ex.Message}");
        }
    }
}
