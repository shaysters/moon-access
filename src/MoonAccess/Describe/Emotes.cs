using System;
using System.Collections.Generic;
using HarmonyLib;
using MoonAccess.World;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// Speaks the small pictures that pop up over a character's head in scenes:
/// an exclamation mark, a question mark, three dots and so on. Much of the
/// story's humour and feeling is in them, and they make no words.
///
/// Every one is played by EventBehaviour.ShowOverlayAnimationRoutine
/// (EventBehaviour.cs:162), called by the Show Animation command. The game has
/// 19 animations; the ones listed here are the ones that show such a
/// picture (checked against their sprites). The others are flashes of colour,
/// flipping tiles, or sound only.
/// </summary>
internal static class Emotes
{
    // The asset's name starts with its number in the original game.
    private static readonly Dictionary<string, string> Words = new()
    {
        ["1"] = K("exclamation mark"), ["2"] = K("question mark"), ["14"] = K("question mark in a speech bubble"),
        ["6"] = K("three dots"), ["3"] = K("excited"), ["8"] = K("excited"), ["15"] = K("excited"),
        ["4"] = K("sweating"), ["7"] = K("skull and crossbones, cursing"), ["89"] = K("asleep"), ["91"] = K("asleep"),
    };

    // When each was last shown, and how often in a row without a real pause.
    private static readonly Dictionary<string, (float at, int row)> _shown = new();
    private static int _map = -1;

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(EventBehaviour), "ShowOverlayAnimationRoutine");
        if (m == null) { Plugin.Log.LogError("[Emotes] EventBehaviour.ShowOverlayAnimationRoutine not found; pictures over heads stay silent."); return; }
        harmony.Patch(m, prefix: new HarmonyMethod(typeof(Emotes), nameof(Shown)));
    }

    public static void Shown(EventBehaviour __instance, AnimationData animation)
    {
        try
        {
            if (!ModSettings.Emotes || animation == null || !Words.TryGetValue(animation.name.Split('_')[0], out var word)) return;
            string who = Who(__instance);
            string text = who.Length > 0 ? $"{T(who)}: {T(word)}." : Capital(T(word)) + ".";
            // Some repeat for as long as the place is on screen: sleepers, and
            // the sellers in the amusement park (map 71), who jumped into
            // every conversation. Twice says it; then only after a pause.
            float now = Time.realtimeSinceStartup;
            if (MapModel.Map != null && MapModel.Map.mapId != _map) { _map = MapModel.Map.mapId; _shown.Clear(); }
            bool asleep = word == "asleep";
            bool before = _shown.TryGetValue(text, out var was) && now - was.at < (asleep ? 60f : 8f);
            if (before && now - was.at < 1.5f && !asleep) { _shown[text] = (now, was.row); return; }
            int row = before ? was.row + 1 : 1;
            _shown[text] = (now, row);
            if (row > (asleep ? 1 : 2)) return;
            DialogueNarrator.Between(text);
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Emotes] {ex.Message}"); }
    }

    private static string Who(EventBehaviour ev)
    {
        // A person drawn from a shared sheet of poses is named by the drawing (Sight.Person, people.txt "is Name").
        if (ev is TileEventBehaviour person && MapModel.Map != null && Sight.Person(person) is { } who) return who;
        if (ev is TileEventBehaviour tile && MapModel.Map != null && EventInfo.Classify(tile, out var kind, out var name) && kind is Kind.Person or Kind.Thing) return name;
        string figure = ev.eventStateData.spriteInfo.graphicIndexedStringKey.key ?? "";
        // Up in a tree; no person, so the list does not have it.
        if (System.Text.RegularExpressions.Regex.IsMatch(figure, "^16[56]-Small0[78]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return K("Small bird");
        return Catalogue.Person(figure) ?? "";
    }
}
