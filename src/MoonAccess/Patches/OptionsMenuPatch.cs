using System;
using System.Reflection;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MoonAccess.Patches;

/// <summary>
/// Phase 2 — Options/Settings menu narration.
///
/// Architecture, per decompiled OptionsMenuUIState.cs:
///   - public TextMeshProUGUI descriptionText
///       Updated EVERY FRAME inside UpdateActiveState() by
///       descriptionText.text = GetCurDescriptionText();
///   - GetCurDescriptionText resolves the currently focused option's
///       OptionInfo.defaultDescription.line1/line2 TermReferences via
///       TermsDatabase. So descriptionText reflects the focused
///       option's description in localized form.
///   - Focus path: EventSystem.current.currentSelectedGameObject.
///       The Options menu uses Unity's EventSystem (NOT the
///       ScenarioForge GameVariable cursor that the main menu uses).
///   - Per-option value: UILeftRightSelector.displayText
///       (TextMeshProUGUI). Reading this gives the current value
///       string ("75", "Fullscreen", etc.).
///   - EnterState(MonoBehaviour) is called when the state machine
///       transitions in. Same for ExitState. SetOptionsMenuState
///       then calls navigationHelper.SetSelectedUIElementToFirst
///       (EndOfFrame), so the first focus arrives on the NEXT frame
///       — our UpdateActiveState postfix naturally catches it.
///
/// Strategy:
///   1. EnterState postfix: speak "Options menu", reset dedupe.
///   2. UpdateActiveState postfix: build the announcement string
///      from descriptionText.text + focused-selector value, dedupe,
///      speak on change.
///   3. ExitState postfix: reset dedupe (next state announces
///      itself).
/// </summary>
internal static class OptionsMenuPatch
{
    // Focus-vs-value tracking. v0.19.1 splits announcements so a
    // focus change speaks the full "Desc, Role, Value" but a left/
    // right adjustment on the same focused option speaks ONLY the
    // new value. Matches standard screen-reader UX (NVDA does the
    // same on form controls).
    private static int    _focusedId      = -1;     // EventSystem-focused GameObject.GetInstanceID()
    private static string _lastVal        = "";
    private static int    _lastSliderBucket = int.MinValue; // value / 10, rounded
    private static float  _lastChangeTime = 0f;
    private static bool   _settleAnnounced = true;  // false if we throttled and owe a settle

    private const float SettleSeconds = 0.5f;

    internal static void Attach(Harmony harmony)
    {
        var t = ResolveType("OptionsMenuUIState");
        if (t == null) { Plugin.Log.LogWarning("[OptionsMenuPatch] OptionsMenuUIState not found."); return; }
        TryPatch(harmony, t, "EnterState",         nameof(OnEnterState_Postfix),  new[] { typeof(MonoBehaviour) });
        TryPatch(harmony, t, "ExitState",          nameof(OnExitState_Postfix),   new[] { typeof(MonoBehaviour) });
        TryPatch(harmony, t, "UpdateActiveState",  nameof(OnUpdateActiveState_Postfix), Array.Empty<Type>());
    }

    private static void TryPatch(Harmony harmony, Type t, string method, string postfix, Type[] sig)
    {
        try
        {
            var m = sig.Length == 0
                ? AccessTools.Method(t, method)
                : AccessTools.Method(t, method, sig);
            if (m == null) { Plugin.Log.LogWarning($"[OptionsMenuPatch] {t.Name}.{method} not found."); return; }
            harmony.Patch(m, postfix: new HarmonyMethod(typeof(OptionsMenuPatch), postfix));
            Plugin.Log.LogInfo($"[OptionsMenuPatch] patched {t.Name}.{method}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[OptionsMenuPatch] patch failed for {t.Name}.{method}: {ex.Message}");
        }
    }

    public static void OnEnterState_Postfix()
    {
        ResetTracking();
        Plugin.Log.LogInfo("[OptionsMenuPatch] EnterState — speaking 'Options menu'.");
        SpeechRouter.Speak(T("Options menu"));
        _justOpened = true;
    }

    public static void OnExitState_Postfix()
    {
        ResetTracking();
        Plugin.Log.LogInfo("[OptionsMenuPatch] ExitState — dedupe reset.");
    }

    private static bool _justOpened;

    private static void ResetTracking()
    {
        _focusedId = -1;
        _lastVal = "";
        _lastSliderBucket = int.MinValue;
        _settleAnnounced = true;
    }

    public static void OnUpdateActiveState_Postfix(object __instance)
    {
        try
        {
            var es = EventSystem.current;
            int focusedId = es != null && es.currentSelectedGameObject != null
                ? es.currentSelectedGameObject.GetInstanceID()
                : -1;

            string desc = ReadComponentText(__instance, "descriptionText") ?? "";
            (string role, string val) = ReadFocusedSelectorRoleAndValue();

            // Case A: focus changed → speak the full announcement
            // and reset per-option tracking.
            if (focusedId != _focusedId)
            {
                _focusedId = focusedId;
                _lastVal = val;
                _lastSliderBucket = SliderBucket(val);
                _lastChangeTime = UnityEngine.Time.realtimeSinceStartup;
                _settleAnnounced = true;

                // A button the game gives no description: use the words on it.
                // The invisible placeholder (EmptyMenuSelectable) has neither
                // and stays silent instead of being a nameless "Button".
                if (role == "Button" && desc.Length == 0)
                {
                    foreach (var t in es!.currentSelectedGameObject.GetComponentsInChildren<Component>())
                        if (t != null && desc.Length == 0) desc = ReadAnyTextOn(t.gameObject)?.Trim() ?? "";
                    if (desc.Length == 0)
                    {
                        Plugin.Log.LogInfo($"[OptionsMenuPatch] nothing to read on '{es.currentSelectedGameObject.name}'.");
                        return;
                    }
                }
                string combined = BuildAnnouncement(desc, role, val);
                if (string.IsNullOrWhiteSpace(combined)) return;
                Plugin.Log.LogInfo($"[OptionsMenuPatch] focus → speak full: \"{combined}\"");
                SpeechRouter.Speak(combined, interrupt: !_justOpened); // the first one waits for "Options menu"
                _justOpened = false;
                return;
            }

            // Case B: same focus, value unchanged → maybe announce
            // the settle value for a slider whose scrub stopped.
            if (val == _lastVal)
            {
                if (role == "Slider" && !_settleAnnounced
                    && UnityEngine.Time.realtimeSinceStartup - _lastChangeTime >= SettleSeconds)
                {
                    _settleAnnounced = true;
                    Plugin.Log.LogInfo($"[OptionsMenuPatch] slider settle → speak value: \"{val}\"");
                    SpeechRouter.Speak(val);
                }
                return;
            }

            // Case C: same focus, value changed.
            _lastVal = val;
            _lastChangeTime = UnityEngine.Time.realtimeSinceStartup;

            if (role == "Slider")
            {
                int bucket = SliderBucket(val);
                if (bucket != _lastSliderBucket)
                {
                    _lastSliderBucket = bucket;
                    _settleAnnounced = true; // we just spoke; no settle owed
                    Plugin.Log.LogInfo($"[OptionsMenuPatch] slider bucket → speak value: \"{val}\"");
                    SpeechRouter.Speak(val);
                }
                else
                {
                    // Within the same 10-bucket; defer until settle.
                    _settleAnnounced = false;
                }
                return;
            }

            // Toggle / Selector / anything else with discrete values:
            // every value change is meaningful — speak the value only.
            Plugin.Log.LogInfo($"[OptionsMenuPatch] value change → speak: \"{val}\"");
            SpeechRouter.Speak(val);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OptionsMenuPatch] UpdateActiveState postfix threw: {ex.Message}");
        }
    }

    /// <summary>
    /// Returns the 10-step bucket the slider value falls in.
    /// e.g. "75%" → 8, "50%" → 5, "44%" → 4 (Math.Round mid-point
    /// nearest-even). Used to skip same-bucket repeats while
    /// scrubbing. int.MinValue means "no parseable number".
    /// </summary>
    private static int SliderBucket(string val)
    {
        if (string.IsNullOrWhiteSpace(val)) return int.MinValue;
        // Strip trailing %, then take the leading numeric prefix.
        var s = val.Trim().TrimEnd('%').Trim();
        int end = 0;
        while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.' || s[end] == '-')) end++;
        if (end == 0) return int.MinValue;
        if (!double.TryParse(s.Substring(0, end),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var n))
            return int.MinValue;
        return (int)Math.Round(n / 10.0);
    }

    /// <summary>
    /// Compose "DESC, ROLE, VALUE." style announcement (standard
    /// screen-reader convention). Order:
    ///   - description (the on-screen help text — gives context)
    ///   - role (button / toggle / slider / selector)
    ///   - value (current setting, omitted for plain buttons)
    /// Parts joined by ". " for clear TTS phrasing.
    /// </summary>
    private static string BuildAnnouncement(string desc, string role, string val)
    {
        var parts = new System.Collections.Generic.List<string>(3);
        if (!string.IsNullOrWhiteSpace(desc)) parts.Add(desc.Trim().TrimEnd('.'));
        if (!string.IsNullOrWhiteSpace(role)) parts.Add(role switch { "Button" => T("Button"), "Slider" => T("Slider"), "Toggle" => T("Toggle"), "Selector" => T("Selector"), _ => role.Trim() });
        if (!string.IsNullOrWhiteSpace(val))  parts.Add(val.Trim());
        return string.Join(". ", parts);
    }

    /// <summary>
    /// Reads a TMP/UI.Text component referenced by a field of
    /// <paramref name="instance"/>. Returns the .text value via
    /// reflection (avoids hard reference to TMPro).
    /// </summary>
    private static string? ReadComponentText(object instance, string fieldName)
    {
        var comp = GetMember(instance, fieldName) as Component;
        if (comp == null) return null;
        var p = comp.GetType().GetProperty("text");
        return p?.GetValue(comp) as string;
    }

    /// <summary>
    /// Returns (role, value) for the EventSystem-focused option.
    ///
    /// Role is derived from UILeftRightSelector.optionsMode:
    ///   - NumberRange     → "Slider"   (volume, dialogue delay)
    ///   - ToggleSelectables → "Toggle" (fullscreen, vsync, autoplay)
    ///   - StringOptions   → "Selector" (language, resolution, framerate)
    ///   - no selector     → "Button"   (Revert to defaults)
    ///
    /// Value depends on mode:
    ///   - Slider / Selector: displayText.text (set by
    ///     SetCurValueInRange / SetCurOption per decompile).
    ///   - Toggle: try the active toggleOptions[curToggleOption]'s
    ///     TMP label first (works for Fullscreen "Windowed/Fullscreen",
    ///     V-sync "On/Off"). If that yields garbage like the
    ///     GameObject name "Clickable" (Autoplay, Vibration —
    ///     single-button switches with no per-state label), fall
    ///     back to On/Off from curToggleOption (1=On, 0=Off — the
    ///     standard binary toggle convention).
    ///   - Button: no value.
    /// </summary>
    private static (string role, string val) ReadFocusedSelectorRoleAndValue()
    {
        var es = EventSystem.current;
        if (es == null) return ("", "");
        var go = es.currentSelectedGameObject;
        if (go == null) return ("", "");

        Component? selector = FindUILeftRightSelector(go);
        if (selector == null)
        {
            // No left/right selector → it's a plain action button.
            return ("Button", "");
        }

        // Determine role from optionsMode enum.
        string role = "Selector";
        string modeName = "";
        var mode = GetMember(selector, "optionsMode");
        if (mode != null)
        {
            modeName = mode.ToString() ?? "";
            role = modeName switch
            {
                "NumberRange"       => "Slider",
                "ToggleSelectables" => "Toggle",
                "StringOptions"     => "Selector",
                _                   => "Selector",
            };
        }

        // Value path 1: displayText (StringOptions / NumberRange).
        var displayText = GetMember(selector, "displayText") as Component;
        if (displayText != null)
        {
            var p = displayText.GetType().GetProperty("text");
            if (p?.GetValue(displayText) is string s && !string.IsNullOrWhiteSpace(s))
                return (role, s.Trim());
        }

        // Value path 2: ToggleSelectables → active toggle label.
        if (modeName == "ToggleSelectables")
        {
            var curIdx = GetMember(selector, "curToggleOption");
            var toggleArr = GetMember(selector, "toggleOptions") as Array;
            if (curIdx is int i && toggleArr != null
                && i >= 0 && i < toggleArr.Length
                && toggleArr.GetValue(i) is Component activeToggle)
            {
                string? label = ReadAnyTextOn(activeToggle.gameObject);
                if (LooksLikeRealLabel(label)) return (role, label!.Trim());

                for (int k = 0; k < activeToggle.transform.childCount; k++)
                {
                    label = ReadAnyTextOn(activeToggle.transform.GetChild(k).gameObject);
                    if (LooksLikeRealLabel(label)) return (role, label!.Trim());
                }

                // No labeled child → binary on/off toggle (Autoplay,
                // Vibration etc.). Use the index as the source of
                // truth: 1 = On, 0 = Off. Matches the standard
                // Unity-options convention; if reversed for any
                // specific toggle, swap here.
                if (toggleArr.Length <= 2)
                    return (role, i == 1 ? T("On") : T("Off"));

                // 3+ toggle options with no label → speak the index.
                return (role, F($"Option {i + 1}"));
            }
        }

        return (role, "");
    }

    /// <summary>
    /// Rejects strings that are clearly NOT a human-facing label —
    /// e.g. the GameObject name "Clickable" we saw in v0.18.1 logs
    /// for Autoplay / Vibration toggles whose Selectable wraps a
    /// plain button.
    /// </summary>
    private static bool LooksLikeRealLabel(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var t = s!.Trim();
        if (t.Equals("Clickable", StringComparison.OrdinalIgnoreCase)) return false;
        if (t.Equals("Button",    StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Read .text from any TMP/UI.Text component on this GameObject only.</summary>
    private static string? ReadAnyTextOn(GameObject go)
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

    private static Component? FindUILeftRightSelector(GameObject focused)
    {
        // Same GameObject first.
        foreach (var c in focused.GetComponents<Component>())
            if (c != null && c.GetType().FullName == "ScenarioForge.UILeftRightSelector")
                return c;

        // Parent chain — UILeftRightSelector's linkedSelectable points
        // at a Selectable that the user focuses; the selector itself
        // may live one level up.
        var p = focused.transform.parent;
        while (p != null)
        {
            foreach (var c in p.GetComponents<Component>())
                if (c != null && c.GetType().FullName == "ScenarioForge.UILeftRightSelector")
                    return c;
            p = p.parent;
        }

        // Last resort: child subtree.
        foreach (var c in focused.GetComponentsInChildren<Component>(includeInactive: true))
            if (c != null && c.GetType().FullName == "ScenarioForge.UILeftRightSelector")
                return c;

        return null;
    }

    private static object? GetMember(object owner, string name)
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var t = owner.GetType();
        var fi = t.GetField(name, F);
        if (fi != null) return fi.GetValue(owner);
        var pi = t.GetProperty(name, F);
        return pi?.GetValue(owner);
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
