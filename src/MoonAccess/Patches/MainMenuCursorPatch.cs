using System;
using System.Reflection;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.Patches;

/// <summary>
/// Phase 2 menu-focus announcement, evidence-based.
///
/// From the decompiled MainMenuFaker.cs:
///   private void OnCursorPositionChanged(GameVariable gameVariable) {
///     ...
///     int idx = (int)sceneCursorPosition.gameVariable.numValue;
///     for (int i = 0; i < menuOptions.Length; i++) { ... }
///   }
///
/// And in setOptionsVisible(true) the game registers this method as a
/// ValueUpdated callback on sceneCursorPosition.gameVariable. So
/// OnCursorPositionChanged fires for both keyboard/controller
/// navigation AND mouse hover (because
/// MainMenuTextMouseInteractivity.OnPointerEnter calls SetNumValue on
/// the same GameVariable, which triggers ValueUpdated).
///
/// One Harmony postfix on OnCursorPositionChanged catches every menu
/// focus change in the main menu.
///
/// Text source: menuOptions[i] is a ScenarioForge.CanvasGroupFader
/// (just a fade controller). The actual visible text lives on one of
/// its children as a TMP_Text (from a TextTermSetter component which
/// resolves a localized term). We GetComponentInChildren&lt;TMP_Text&gt;
/// via reflection (don't take a hard reference on TMPro to avoid
/// version-skew risk) and read .text.
/// </summary>
internal static class MainMenuCursorPatch
{
    private static int _lastIndex = -1;

    internal static void Attach(Harmony harmony)
    {
        try
        {
            var t = ResolveType("MainMenuFaker");
            if (t == null) { Plugin.Log.LogWarning("[MainMenuCursorPatch] MainMenuFaker not found."); return; }
            var m = AccessTools.Method(t, "OnCursorPositionChanged");
            if (m == null) { Plugin.Log.LogWarning("[MainMenuCursorPatch] OnCursorPositionChanged not found."); return; }
            harmony.Patch(m,
                postfix: new HarmonyMethod(typeof(MainMenuCursorPatch), nameof(OnCursorPositionChangedPostfix)));
            Plugin.Log.LogInfo("[MainMenuCursorPatch] patched MainMenuFaker.OnCursorPositionChanged.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[MainMenuCursorPatch] attach failed: {ex.Message}");
        }
    }

    public static void OnCursorPositionChangedPostfix(object __instance)
    {
        try
        {
            _latestInstance = __instance;
            int idx = ReadCursorIndex(__instance);
            if (idx < 0) { Plugin.Log.LogWarning("[MainMenuCursorPatch] cursor index unreadable."); return; }
            if (idx == _lastIndex) return;
            _lastIndex = idx;

            string? text = ReadMenuOptionText(__instance, idx);
            if (string.IsNullOrWhiteSpace(text))
            {
                Plugin.Log.LogInfo($"[MainMenuCursorPatch] cursor → {idx}: <no text — silent>");
                return;
            }
            // Append the "button" role (standard screen-reader
            // convention; matches the OptionsMenu role labels).
            string spoken = F($"{text!.Trim()}, button");
            Plugin.Log.LogInfo($"[MainMenuCursorPatch] cursor → {idx}: \"{spoken}\"");
            SpeechRouter.Speak(spoken);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MainMenuCursorPatch] postfix threw: {ex.Message}");
        }
    }

    internal static void Reset() { _lastIndex = -1; }

    /// <summary>
    /// Most recently observed MainMenuFaker instance — populated each
    /// time OnCursorPositionChanged fires. MainMenuReadyPatch uses
    /// this to announce the current focus once the menu animation
    /// finishes. Kept as object to avoid binding to MainMenuFaker at
    /// compile time.
    /// </summary>
    internal static object? _latestInstance;

    /// <summary>
    /// Announces the currently focused option (used by the
    /// "loading complete" timer in MainMenuReadyPatch). Bypasses the
    /// _lastIndex dedupe so the user always hears the initial focus
    /// once the menu becomes interactive.
    /// </summary>
    internal static void AnnounceCurrentFocus(object instance)
    {
        try
        {
            int idx = ReadCursorIndex(instance);
            if (idx < 0)
            {
                Plugin.Log.LogWarning("[MainMenuCursorPatch] announce-current: index unreadable.");
                return;
            }
            string? text = ReadMenuOptionText(instance, idx);
            if (string.IsNullOrWhiteSpace(text))
            {
                Plugin.Log.LogInfo($"[MainMenuCursorPatch] announce-current → {idx}: <no text>");
                return;
            }
            if (idx == _lastIndex) return; // the player moved already and heard it
            _lastIndex = idx; // sync dedupe so a manual move to same idx doesn't re-speak
            string spoken = F($"{text!.Trim()}, button");
            Plugin.Log.LogInfo($"[MainMenuCursorPatch] announce-current → {idx}: \"{spoken}\"");
            SpeechRouter.Speak(spoken, interrupt: false);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MainMenuCursorPatch] AnnounceCurrentFocus threw: {ex.Message}");
        }
    }

    /// <summary>
    /// Walks __instance.sceneCursorPosition.gameVariable.numValue
    /// using reflection so we don't bind to ScenarioForge types at
    /// compile time.
    ///
    /// Decompile evidence (v0.11.0 produced "cursor index unreadable"
    /// warnings every keypress):
    /// - MainMenuFaker.sceneCursorPosition is a FIELD of struct type
    ///   ScenarioForge.GameVariableReference.
    /// - GameVariableReference.gameVariable is a PROPERTY (computed
    ///   from cached lookup), not a field.
    /// - GameVariable.numValue is a PROPERTY (backing field
    ///   m_numValue), not a field.
    /// So we have to use GetField for the first step and GetProperty
    /// for the next two. GetMember handles both transparently.
    /// </summary>
    private static int ReadCursorIndex(object instance)
    {
        var sceneCursorRef = GetMember(instance, "sceneCursorPosition");
        if (sceneCursorRef == null) return -1;
        var gameVariable = GetMember(sceneCursorRef, "gameVariable");
        if (gameVariable == null) return -1;
        var numValue = GetMember(gameVariable, "numValue");
        if (numValue is float f) return (int)f;
        if (numValue is int i) return i;
        if (numValue is double d) return (int)d;
        return -1;
    }

    /// <summary>
    /// Reads the visible text for the option at <paramref name="idx"/>.
    ///
    /// Resolution order:
    ///   1. menuOptions[idx] for idx in [0, menuOptions.Length) —
    ///      these are text buttons; their child TMP has the visible label.
    ///   2. For idx == menuOptions.Length (the slot past the array):
    ///      this is the Options button, which the decompile shows lives
    ///      on a SEPARATE optionsTermSetter field. Per v0.16.0 evidence
    ///      it's actually an ICON button — its only TMP carries an
    ///      inspector-placeholder "Exit" and the child has just an
    ///      Image+Button (no text). So we don't try to read TMP for
    ///      this slot — we use a fixed label since the decompiled code
    ///      ([Header("Options Button")], optionsTermSetter,
    ///      OpenOptionsMenu()) is unambiguous about what this slot is.
    /// </summary>
    private static string? ReadMenuOptionText(object instance, int idx)
    {
        if (GetMember(instance, "menuOptions") is Array menuOptions
            && idx >= 0 && idx < menuOptions.Length
            && menuOptions.GetValue(idx) is Component menuComp)
        {
            string? t = FindTmpText(menuComp.gameObject);
            if (!string.IsNullOrWhiteSpace(t)) return t;
        }

        // optionsTermSetter slot. Decompiled MainMenuFaker:
        //   [Header("Options Button")]
        //   private TextTermSetter optionsTermSetter;
        // The TMP it manages is unreliable (icon button + placeholder
        // "Exit" text), so use a fixed accessible label.
        if (GetMember(instance, "optionsTermSetter") != null && idx > 0)
            return T("Options");

        return null;
    }

    /// <summary>Read .text from any TMP_Text variant on this GameObject only (no children).</summary>
    private static string? ReadTmpTextOnSameGameObject(GameObject go)
    {
        foreach (var c in go.GetComponents<Component>())
        {
            if (c == null) continue;
            string typeName = c.GetType().FullName ?? "";
            if (typeName == "TMPro.TextMeshProUGUI" ||
                typeName == "TMPro.TextMeshPro"     ||
                typeName == "TMPro.TMP_Text"        ||
                typeName == "UnityEngine.UI.Text")
            {
                var p = c.GetType().GetProperty("text");
                if (p?.GetValue(c) is string s && !string.IsNullOrWhiteSpace(s))
                    return s.Trim();
            }
        }
        return null;
    }

    /// <summary>
    /// Walks the GameObject + descendants for any TMP_Text variant or
    /// legacy UI.Text component and returns its .text via reflection.
    /// Reflection (instead of a direct reference) avoids binding to
    /// Unity.TextMeshPro.dll's version.
    /// </summary>
    private static string? FindTmpText(GameObject go)
    {
        foreach (var c in go.GetComponentsInChildren<Component>(includeInactive: true))
        {
            if (c == null) continue;
            string typeName = c.GetType().FullName ?? "";
            if (typeName == "TMPro.TextMeshProUGUI" ||
                typeName == "TMPro.TextMeshPro"     ||
                typeName == "TMPro.TMP_Text"        ||
                typeName == "UnityEngine.UI.Text")
            {
                var p = c.GetType().GetProperty("text");
                if (p?.GetValue(c) is string s && !string.IsNullOrWhiteSpace(s))
                    return s.Trim();
            }
        }
        return null;
    }

    /// <summary>
    /// Field OR property accessor. ScenarioForge mixes both freely —
    /// GameVariableReference.gameVariable and GameVariable.numValue
    /// are properties, while MainMenuFaker.sceneCursorPosition and
    /// MainMenuFaker.menuOptions are public fields.
    /// </summary>
    private static object? GetMember(object owner, string name)
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var t = owner.GetType();
        var fi = t.GetField(name, F);
        if (fi != null) return fi.GetValue(owner);
        var pi = t.GetProperty(name, F);
        if (pi != null) return pi.GetValue(owner);
        return null;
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
