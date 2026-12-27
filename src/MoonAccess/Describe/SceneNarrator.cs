using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using MoonAccess.World;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// Audio description: says what happens in a scene at the moment it happens.
///
/// A scene is a list of numbered commands that a CutsceneParser runs one by
/// one. Just before each it calls its own startedParsingCommand callback
/// (ParsingRoutines.cs:93), also when the player skips ahead. A "cue" line in
/// the names file ties a description to one command of one event:
///   cue MAP EVENT NUMBER TEXT
/// NUMBER is the command's place in its CutsceneScheme.Commands, as written
/// by SceneLog. The texts come from what SceneLog recorded there.
/// </summary>
internal static class SceneNarrator
{
    // Each parser and the scheme it was started on. A scene that calls a common
    // event runs it on the same parser (RunPageCommand.cs) with another scheme,
    // whose numbers mean something else.
    private static readonly Dictionary<CutsceneParser, CutsceneScheme?> _known = new();
    private static readonly Dictionary<(int, int, int), float> _said = new();

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(CutsceneParser), "BeginParsing");
        if (m == null) { Plugin.Log.LogError("[Scenes] CutsceneParser.BeginParsing not found; scenes are not described."); return; }
        harmony.Patch(m, prefix: new HarmonyMethod(typeof(SceneNarrator), nameof(Begin)));
        Plugin.Log.LogInfo("[Scenes] patched CutsceneParser.BeginParsing.");
    }

    public static void Begin(CutsceneParser __instance, CutsceneParams cutsceneParams)
    {
        try
        {
            if (__instance.isRunning) return; // BeginParsing refuses then
            var parser = __instance;
            var scheme = cutsceneParams.cutsceneGraph != null ? cutsceneParams.cutsceneGraph.cutsceneScheme : null;
            bool known = _known.ContainsKey(parser);
            if (!known) foreach (var gone in _known.Keys.Where(p => p == null).ToList()) _known.Remove(gone); // maps that are left
            _known[parser] = scheme;
            if (known) return;
            parser.startedParsingCommand += c => OnCommand(parser, c);
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Scenes] {ex.Message}"); }
    }

    private static void OnCommand(CutsceneParser parser, Command c)
    {
        try
        {
            var map = MapModel.Map;
            if (map == null || c == null || c.cutsceneScheme == null) return;
            if (c is EntryCommand or SetGameVariableCommand && parser.GetComponentInParent<TileEventBehaviour>() is { } presser) Answers.On(presser, c);
            if (!SceneLog.On && !Catalogue.HasCues(map.mapId)) return;
            var ev = parser.GetComponentInParent<TileEventBehaviour>();
            if (ev == null) return;
            int number = c.cutsceneScheme.IndexOf(c);
            bool own = _known.TryGetValue(parser, out var scheme) && c.cutsceneScheme == scheme;
            if (SceneLog.On) SceneLog.Command(parser, ev, number, c, own);
            if (!own) return;
            if (!ModSettings.Scenes || Catalogue.Cue(map.mapId, ev.eventId, number) is not { } text) return;
            // An event that starts over and over must not talk without end.
            var key = (map.mapId, ev.eventId, number);
            float now = Time.realtimeSinceStartup;
            if (_said.TryGetValue(key, out float at) && now - at < 20f) return;
            _said[key] = now;
            DialogueNarrator.Between(T(text));
            Dangers.LetSpeak(T(text)); // a scene in the arcade levels can end before its description does
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Scenes] {ex.Message}"); }
    }
}
