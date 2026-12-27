using System;
using System.Reflection;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.Patches;

/// <summary>
/// Phase 2 "main menu ready" announcement.
///
/// v0.11.0 trimmed to ONLY setOptionsVisible(true) after evidence
/// confirmed it as the correct trigger.
///
/// v0.14.0 adds two-stage announcement requested by the user:
///   stage 1 (setOptionsVisible(true)): "Main menu. Loading."
///   stage 2 (after lerpDuration + buffer): announce the currently
///   focused menu option ("Begin" by default).
///
/// Why a timer instead of patching the coroutine completion:
/// TextAnimationRoutine is a Unity IEnumerator coroutine implemented
/// as a compiler-generated state machine. Hooking its completion via
/// Harmony is messy; a 2-second wall-clock timer driven from
/// TickProbe is simpler, matches the lerpDuration=1.75f observed in
/// the decompiled MainMenuFaker.cs, and gives us a small safety
/// buffer.
/// </summary>
internal static class MainMenuReadyPatch
{
    private static bool   _sayTitle;
    private static float  _announceFocusAt = -1f; // realtime; <0 means inactive
    private const  float  AnnounceFocusDelay = 2.0f; // lerpDuration 1.75 + 0.25 buffer

    internal static void Attach(Harmony harmony)
    {
        try
        {
            var t = ResolveType("MainMenuFaker");
            if (t == null) { Plugin.Log.LogWarning("[MainMenuReadyPatch] MainMenuFaker not found."); return; }
            var m = AccessTools.Method(t, "setOptionsVisible", new[] { typeof(bool) });
            if (m == null) { Plugin.Log.LogWarning("[MainMenuReadyPatch] setOptionsVisible(bool) not found."); return; }
            harmony.Patch(m,
                postfix: new HarmonyMethod(typeof(MainMenuReadyPatch), nameof(OnSetOptionsVisible)));
            Plugin.Log.LogInfo("[MainMenuReadyPatch] patched MainMenuFaker.setOptionsVisible(bool).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[MainMenuReadyPatch] attach failed: {ex.Message}");
        }
    }

    public static void OnSetOptionsVisible(bool __0, object __instance)
    {
        Plugin.Log.LogInfo($"[MainMenuReadyPatch] setOptionsVisible({__0}) fired.");
        if (__0) MoonAccess.World.BugTest.OnTitle();
        if (__0) MoonAccess.World.StoryTest.OnTitle(); // a story test that reached the end credits
        // Fires once for every time the menu comes up (MainMenuFaker.Update): at the start, after quitting
        // to the title and after the end credits. All of them are announced.
        if (!__0) return;
        _sayTitle = false;

        // Stash the MainMenuFaker instance so TickProbe's timed
        // announcement can resolve the current cursor option.
        MainMenuCursorPatch._latestInstance = __instance;

        // Waits for the descriptions of the logos and the title picture. An
        // arrow key cuts them off, so nobody has to sit through them.
        SpeechRouter.Speak(T("Main menu."), interrupt: false);
        TestDriver.OnMainMenuReady();
        MainMenuCursorPatch.Reset();
        _announceFocusAt = Time.realtimeSinceStartup + AnnounceFocusDelay;
    }

    /// <summary>The load screen or the options closed. On the title nothing else says where the player is then.</summary>
    internal static void ScreenClosed()
    {
        if (!OnTitle) return;
        MainMenuCursorPatch.Reset();
        _sayTitle = true;
        _announceFocusAt = Time.realtimeSinceStartup + 0.4f; // loading a game closes the screen, too
    }

    /// <summary>MainMenuFaker keeps mainMenuActive: on while its menu is up, off once a game is loaded (OnGameLoaded).</summary>
    internal static bool OnTitle => MainMenuCursorPatch._latestInstance != null
        && ScenarioForge.GameManagementBehaviour<PauseMenuUIState>.HasInstance() && ScenarioForge.GameManagementBehaviour<PauseMenuUIState>.Instance.mainMenuActive;

    /// <summary>
    /// Called from TickProbe.OnTick every frame. When the scheduled
    /// announcement time arrives, speaks the currently focused menu
    /// option once and clears the schedule.
    /// </summary>
    internal static void Tick()
    {
        if (_announceFocusAt < 0f) return;
        if (Time.realtimeSinceStartup < _announceFocusAt) return;

        _announceFocusAt = -1f;
        if (!OnTitle || Describe.MenuNarrator.Showing) return; // the player went on already
        if (_sayTitle) SpeechRouter.Speak(T("Main menu."));
        _sayTitle = false;
        var inst = MainMenuCursorPatch._latestInstance;
        if (inst == null)
        {
            Plugin.Log.LogWarning("[MainMenuReadyPatch] focus-announce skipped: no MainMenuFaker instance captured.");
            return;
        }
        MainMenuCursorPatch.AnnounceCurrentFocus(inst);
    }

    private static Type? ResolveType(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.GetName().Name != "Assembly-CSharp") continue;
            var t = asm.GetType(name);
            if (t != null) return t;
        }
        return null;
    }
}
