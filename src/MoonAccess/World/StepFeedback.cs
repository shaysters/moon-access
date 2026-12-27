using System;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Plays a soft footstep for every step a key press starts, and tells the
/// player why a step did not happen.
///
/// Hook: postfix on PlayerController.SetMovement(Vector2Int, SetMovementFlags)
/// (decompiled PlayerController.cs:339). Keyboard steps reach it from
/// PlayerController.Update (PlayerController.cs:313) with
/// SetMovementFlags.ValidateMovement, after the game has already checked
/// that the player may take input. The return value tells why a step
/// failed (CharacterController.cs:532 SetMovement):
///   InvalidSetMovement (-1)        tiles or map edge
///   InvalidSetMovementByPlayer (-3)
///   InvalidSetMovementByEvent (-4) a person or object
/// Only calls made inside PlayerController.Update count, so cutscene move
/// routes never speak.
///
/// While a direction key is held against a wall the game retries every
/// frame; we speak once, and again only after the key was let go (a gap
/// of more than ReleaseGap seconds) or the player moved.
/// </summary>
internal static class StepFeedback
{
    private const float ReleaseGap = 0.25f;

    private static bool _inPlayerUpdate;
    internal static bool InPlayerUpdate => _inPlayerUpdate;
    private static float _lastBumpTime = -10f;
    private static Vector2Int _lastBumpTile;
    private static RPGDir4 _lastBumpDir;

    internal static void Attach(Harmony harmony)
    {
        var update = AccessTools.Method(typeof(PlayerController), "Update");
        var set = AccessTools.Method(typeof(PlayerController), "SetMovement",
            new[] { typeof(Vector2Int), typeof(SetMovementFlags) });
        if (update == null || set == null)
        {
            Plugin.Log.LogError("[StepFeedback] PlayerController.Update or SetMovement not found; step feedback off.");
            return;
        }
        harmony.Patch(update,
            prefix: new HarmonyMethod(typeof(StepFeedback), nameof(UpdatePrefix)),
            finalizer: new HarmonyMethod(typeof(StepFeedback), nameof(UpdateFinalizer)));
        harmony.Patch(set, postfix: new HarmonyMethod(typeof(StepFeedback), nameof(SetMovementPostfix)));
        Plugin.Log.LogInfo("[StepFeedback] patched PlayerController.Update and SetMovement.");
    }

    public static void UpdatePrefix() => _inPlayerUpdate = true;

    public static Exception? UpdateFinalizer(Exception? __exception)
    {
        _inPlayerUpdate = false;
        return __exception;
    }

    public static void SetMovementPostfix(PlayerController __instance, Vector2Int movement,
        SetMovementFlags movementFlags, float __result)
    {
        if (!_inPlayerUpdate || !movementFlags.HasFlag(SetMovementFlags.ValidateMovement)) return;
        if (World.EdgeTest.Running) return;
        if (__result < 0f && AutoWalk.Turning) return; // only turns to the item

        if (__result >= 0f)
        {
            Sound.StepSound.Play(__instance.mapTransform.mapPosition); // already the target tile while in transition
            return;
        }

        bool blockedTile = Mathf.Approximately(__result, global::CharacterController.InvalidSetMovement);
        bool blockedEvent = Mathf.Approximately(__result, global::CharacterController.InvalidSetMovementByEvent);
        bool blockedPlayer = Mathf.Approximately(__result, global::CharacterController.InvalidSetMovementByPlayer);
        if (!blockedTile && !blockedEvent && !blockedPlayer) return;

        try
        {
            var from = __instance.mapTransform.mapPosition;
            var dir = MapModel.DirOf(movement);
            float now = Time.realtimeSinceStartup;
            bool sameBump = from == _lastBumpTile && dir == _lastBumpDir && now - _lastBumpTime < ReleaseGap;
            _lastBumpTime = now;
            _lastBumpTile = from;
            _lastBumpDir = dir;
            if (sameBump) return;
            // Walking against a gap is what starts the jump (Pushes says where it ends).
            if (Pushes.Find().TryGetValue(MapModel.Step(from, dir), out var push)
                && (!blockedEvent || MapModel.BlockingEventsAt(MapModel.Step(from, dir)).All(e => e == push))) return;

            var target = MapModel.Step(from, dir);
            string text;
            if (!MapModel.InBounds(target)) text = T("Edge of the map.");
            else if (blockedEvent)
            {
                var evs = MapModel.BlockingEventsAt(target);
                // What blocks can be a nameless tile with the thing itself drawn over it: the barrier around a memento
                // (maps 29 and 49, whole game of 2026-12-25).
                string? who = evs.Count > 0 ? EventNames.Describe(evs[0]) : null;
                if (who == null && MapModel.Map is { } m)
                    foreach (var ev in m.GetAllTileEvents(target))
                        if (ev != null && ev.enabled && !evs.Contains(ev) && (who = EventNames.Describe(ev)) != null) break;
                text = who != null ? F($"{T(who)} in the way.") : T("Something in the way.");
            }
            else text = T("Wall.");
            Plugin.Log.LogInfo($"[StepFeedback] bump at {from} going {MapModel.DirWord(dir)}: {text} (result {__result})");
            SpeechRouter.Speak(text);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[StepFeedback] {ex.GetType().Name}: {ex.Message}");
        }
    }
}
