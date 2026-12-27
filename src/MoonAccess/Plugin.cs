using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using MoonAccess.Patches;
using MoonAccess.Probes;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid    = "shaysters.moonaccess";
    public const string PluginName    = "MoonAccess";
    public const string PluginVersion = "0.9.0";

    internal static ManualLogSource Log = null!;

    private float _awakeTime;
    private bool  _applicationQuittingFired;

    private static Harmony? _harmony;


    private void Awake()
    {
        Log = Logger;
        _awakeTime = Time.realtimeSinceStartup;
        Log.LogInfo($"{PluginName} v{PluginVersion} loaded at t={_awakeTime:F3}s.");
        if (TestMode.On)
            Log.LogInfo("[Plugin] TEST MODE: game muted, speech logged instead of spoken.");

        Application.logMessageReceived += OnUnityLog;
        Application.quitting           += OnApplicationQuitting;

        SpeechRouter.Init();

        if (_harmony == null)
        {
            _harmony = new Harmony(PluginGuid);
            TestMode.KeepOffSaves(_harmony);
            TestMode.KeepOffDevices();
            PlayerLoopProbe.Attach(_harmony);
            TickProbe.Attach(_harmony);
            MainMenuReadyPatch.Attach(_harmony);
            MainMenuCursorPatch.Attach(_harmony);
            TitleTap.Attach(_harmony);
            OptionsMenuPatch.Attach(_harmony);
            Describe.PictureDescriber.Attach(_harmony);
            Describe.DialogueNarrator.Attach(_harmony);
            Describe.SceneNarrator.Attach(_harmony);
            Describe.CreditsReader.Attach(_harmony);
            Describe.MenuNarrator.Attach(_harmony);
            World.StepFeedback.Attach(_harmony);
            World.Guide.Attach(_harmony);
            World.AutoWalk.Attach(_harmony);
            World.Company.Attach(_harmony);
            World.Dangers.Attach(_harmony); World.Throwers.Attach(_harmony);
            World.Pushes.Attach(_harmony);
            Describe.PuzzleNarrator.Attach(_harmony);
            Describe.Emotes.Attach(_harmony);
            Describe.Achievements.Attach(_harmony);
            ModSettings.Attach(_harmony);
            Updates.Start();
            if (TestMode.On) { World.EdgeTest.Attach(_harmony); World.MapSweep.Attach(_harmony); World.RouteTest.Attach(_harmony); World.PuzzleTest.Attach(_harmony); VirtualInput.Attach(_harmony); }
        }
        else
        {
            Log.LogInfo("[Plugin] Harmony instance already exists — patches retained.");
        }

        SceneLoadProbe.Attach();

        // (Removed "MoonAccess loaded" smoke test in v0.13.0 — NVDA
        // path was confirmed working in v0.11.0, no longer need an
        // audible startup announcement that clutters launch.)

        Log.LogInfo("Probes attached.");
    }

    private void OnDestroy()
    {
        var now = Time.realtimeSinceStartup;
        var elapsed = now - _awakeTime;
        Log.LogInfo(
            $"{PluginName} OnDestroy fired at t={now:F3}s " +
            $"(elapsed since Awake: {elapsed:F3}s). " +
            $"Application.quitting fired first? {_applicationQuittingFired}");

        Application.logMessageReceived -= OnUnityLog;
        Application.quitting           -= OnApplicationQuitting;
        SceneLoadProbe.Detach();
        // NOTE: deliberately NOT calling _harmony?.UnpatchSelf().
        // NOTE: deliberately NOT calling SpeechRouter.Shutdown() —
        //   Prism must stay loaded for the rest of the session.
    }

    private void OnApplicationQuitting()
    {
        _applicationQuittingFired = true;
        Log.LogInfo($"[Plugin] Application.quitting fired at t={Time.realtimeSinceStartup:F3}s.");
        SpeechRouter.Shutdown();
    }

    private static void OnUnityLog(string condition, string stackTrace, LogType type)
    {
        string st = stackTrace.Length > 240 ? stackTrace.Substring(0, 240) + "…" : stackTrace;
        Log.LogInfo($"[Unity.{type}] {condition}{(string.IsNullOrEmpty(st) ? "" : $" | st={st}")}");
    }
}
