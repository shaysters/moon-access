using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Notices when a new map is active and whether the player can be
/// controlled. Logs map facts (id, names, size, loop type, event count) so
/// map names and announcements can be decided from evidence.
///
/// "Can take input" uses the game's own PlayerController.CanAcceptInput()
/// (private, returns (bool canMove, bool canTrigger)), the same check
/// PlayerController.Update makes before reading the arrow keys
/// (decompiled PlayerController.cs:238).
/// </summary>
internal static class MapWatcher
{
    private static int _lastMapId = int.MinValue;
    private static MethodInfo? _canAcceptInput;

    internal static int CurrentMapId => MapModel.Map?.mapId ?? -1;

    /// <summary>Seconds the player has continuously been able to move.</summary>
    internal static float ControlSeconds { get; private set; }
    private static float _controlSince = -1f;

    private static int _nameSaidFor = -1;
    private static bool _listening;

    /// <summary>A game was loaded: the place is named again, also when it is the one the player was in.</summary>
    private static void Listen()
    {
        if (_listening || !GameManagementBehaviour<SavegameDataManager>.HasInstance()) return;
        _listening = true;
        GameManagementBehaviour<SavegameDataManager>.Instance.LoadGamePrepared += () => _nameSaidFor = -1; // MainMenuFaker.Start listens the same way
    }
    private static float _enteredAt;
    private static readonly HashSet<int> _scenesSaid = new();
    internal static int ScenesSaid => _scenesSaid.Count;

    /// <summary>
    /// Story scenes that show something and say nothing. Scenes open on
    /// black, so the words wait a moment. A line about a figure waits until
    /// that figure is drawn (CharacterAnimator.cs 323: the sprite's alpha
    /// follows the event's opacity, which move routes change).
    /// </summary>
    private static void TellScenes(MapHandler map, float now)
    {
        var scenes = Catalogue.Scenes(map.mapId);
        if (scenes.Count == 0 || !ModSettings.Pictures || now - _enteredAt < 1.5f) return;
        for (int i = 0; i < scenes.Count; i++)
        {
            if (_scenesSaid.Contains(i)) continue;
            var (id, text) = scenes[i];
            if (id >= 0)
            {
                TileEventBehaviour? shown = null;
                foreach (var ev in map.tileEvents) if (ev != null && ev.eventId == id) { shown = ev; break; }
                var sprite = shown == null ? null : shown.GetComponentInChildren<SpriteRenderer>();
                if (sprite == null || !sprite.enabled || sprite.sprite == null || sprite.color.a < 0.4f) continue;
            }
            _scenesSaid.Add(i);
            Speech.SpeechRouter.Speak(T(text), interrupt: false);
        }
    }

    /// <summary>Standing or walking under the player's control, not in a scene, menu or dialogue.</summary>
    internal static bool PlayerHasControl() => InputState(out bool can, out bool walking) && (can || walking);

    internal static bool PlayerCanMove() => InputState(out bool can, out _) && can;

    private static bool InputState(out bool canMove, out bool walking)
    {
        canMove = walking = false;
        var p = MapModel.Player;
        if (p == null || !p.isActiveAndEnabled) return false;
        _canAcceptInput ??= AccessTools.Method(typeof(PlayerController), "CanAcceptInput");
        if (_canAcceptInput == null) return false;
        try
        {
            var tuple = _canAcceptInput.Invoke(p, null);
            if (tuple is not ValueTuple<bool, bool> t) return false;
            canMove = t.Item1;
            walking = t.Item2;
            return true;
        }
        catch { return false; }
    }

    internal static void Tick()
    {
        Listen();
        var map = MapModel.Map;
        int id = map?.mapId ?? -1;
        if (id != _lastMapId)
        {
            _lastMapId = id;
            _controlSince = -1f;
            _enteredAt = Time.realtimeSinceStartup;
            _scenesSaid.Clear();
            if (map != null)
            {
                int events = map.tileEvents?.Length ?? 0;
                Plugin.Log.LogInfo(
                    $"[Map] entered map {map.mapId}: display='{map.displayName}' internal='{map.internalName}' " +
                    $"size={map.size} scroll={map.scrollType} events={events} player={MapModel.PlayerTile}");
            }
        }

        float now = Time.realtimeSinceStartup;
        if (EdgeTest.Running || BumpTest.Running || MapSweep.Running) return; // the test moves the player itself
        if (map != null) TellScenes(map, now);
        if (map != null && PlayerCanMove())
        {
            if (_controlSince < 0f)
            {
                _controlSince = now;
                Plugin.Log.LogInfo($"[Map] player can move on map {map.mapId} at {MapModel.PlayerTile}.");
                // Say where we are the first time the player can act on a map.
                if (_nameSaidFor != map.mapId && ModSettings.Places && Catalogue.MapName(map.mapId) is { } name)
                {
                    Speech.SpeechRouter.Speak(T(name) + ".", interrupt: false);
                    Dangers.LetSpeak(T(name));
                }
                _nameSaidFor = map.mapId;
            }
            ControlSeconds = now - _controlSince;
        }
        else
        {
            if (_controlSince >= 0f && map != null)
                Plugin.Log.LogInfo($"[Map] player control lost on map {map.mapId} at {MapModel.PlayerTile}.");
            _controlSince = -1f;
            ControlSeconds = 0f;
        }
    }
}
