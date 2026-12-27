using System;
using System.Collections.Generic;
using HarmonyLib;
using MoonAccess.Speech;
using TMPro;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// Reads the credits that scroll at the very end of the game. They are no pictures and no dialogue but
/// text on their own panel: FinalCreditsController.StartFinalCredits (decompiled FinalCreditsController.cs)
/// moves scrollingCreditsRectTransform up over creditsScrollDuration seconds.
/// </summary>
internal static class CreditsReader
{
    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(FinalCreditsController), "StartFinalCredits");
        if (m == null) { Plugin.Log.LogError("[Credits] FinalCreditsController.StartFinalCredits not found; the last credits are not read."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(CreditsReader), nameof(Started)));
        Plugin.Log.LogInfo("[Credits] patched FinalCreditsController.StartFinalCredits.");
    }

    // Each job with the names under it, and the row that has to be on screen before it is read.
    private static readonly Queue<(RectTransform row, string text)> _todo = new();
    private static FinalCreditsController? _credits;

    public static void Started(FinalCreditsController __instance)
    {
        try
        {
            _todo.Clear();
            _credits = __instance;
            RectTransform? head = null;
            string job = "";
            var names = new List<string>();
            void Flush() { if (head != null) _todo.Enqueue((head, job + (names.Count > 0 ? ": " + string.Join(", ", names) : "") + ".")); head = null; names.Clear(); }
            foreach (RectTransform row in __instance.scrollingCreditsRectTransform)
            {
                if (!row.gameObject.activeSelf) continue;
                if (row.GetComponent<TMP_Text>() is not { } t)
                {
                    if (row.name == "SFLogo") { Flush(); _todo.Enqueue((row, "Serenity Forge.")); }
                    continue; // spacers
                }
                string text = DialogueNarrator.Clean(t.text);
                if (text.Length == 0) continue;
                // Jobs are the rows made from the header prefab, named "~Job~" (NewFinalCreditsInjector).
                if (row.name.StartsWith("~")) { Flush(); head = row; job = text; }
                else if (head == null) _todo.Enqueue((row, text + "."));
                else names.Add(text);
            }
            Flush();
            Plugin.Log.LogInfo($"[Credits] {_todo.Count} parts to read in {__instance.creditsScrollDuration:0} s.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Credits] {ex.Message}"); }
    }

    /// <summary>Reads each job once its row has scrolled in from below. What is left when the credits end is read then.</summary>
    internal static void Tick()
    {
        if (_todo.Count == 0) return;
        if (_credits == null) { _todo.Clear(); return; }
        var canvas = _credits.scrollingCreditsRectTransform.GetComponentInParent<Canvas>();
        var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        while (_todo.Count > 0 && (_credits.creditsFinished || RectTransformUtility.WorldToScreenPoint(cam, _todo.Peek().row.position).y > 0f))
            SpeechRouter.Speak(_todo.Dequeue().text, interrupt: false);
    }
}
