using HarmonyLib;
using UnityEngine;

namespace MoonAccess.Patches;

/// <summary>
/// The title's menu is a map event (main map 9): it looks whether Enter is down, waits 0.05 s and looks
/// again, 66 to 134 ms apart when measured (VirtualInput.Gap). A tap that falls between two looks does
/// nothing, and nothing tells a blind player so. A tap is therefore kept until the event looks.
/// The event asks through InputWrapper.IsActionPressed(RPG_MAKER_C, pressedThisFrame: false)
/// (RPGBoolSubdomain, ButtonBeingPressed). Only on the title, with no screen open over it.
/// </summary>
internal static class TitleTap
{
    /// <summary>Test mode (BugTest): as the game is without this.</summary>
    internal static bool Off;

    private const float Keep = 0.3f;
    private static float _tapped = -1f;
    private static bool _asking;

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(InputWrapper), "IsActionPressed", new[] { typeof(InputWrapperAction), typeof(bool) });
        if (m == null) { Plugin.Log.LogError("[TitleTap] InputWrapper.IsActionPressed not found."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(TitleTap), nameof(Postfix)));
    }

    internal static void Tick()
    {
        if (Off || !MainMenuReadyPatch.OnTitle || Describe.MenuNarrator.Showing || ModSettings.Busy) { _tapped = -1f; return; }
        // Through the game's own check, so that a locked or blocked key stays unheard.
        _asking = true;
        try { if (InputWrapper.IsActionPressed(InputWrapperAction.RPG_MAKER_C)) _tapped = Time.realtimeSinceStartup; }
        finally { _asking = false; }
    }

    public static void Postfix(InputWrapperAction action, bool pressedThisFrame, ref bool __result)
    {
        if (action != InputWrapperAction.RPG_MAKER_C || pressedThisFrame || _asking || _tapped < 0f) return;
        if (!__result && Time.realtimeSinceStartup - _tapped < Keep && !ModSettings.Busy && !Describe.MenuNarrator.Showing) __result = true;
        _tapped = -1f; // heard once
    }
}
