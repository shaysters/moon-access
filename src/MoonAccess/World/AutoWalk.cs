using System;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Auto-walk (F): the player is walked along the guide's own route to the item
/// chosen in the list. It is the guide with somebody else holding the arrow keys,
/// so it uses the same steps, waits for enemies in the same way, and ends in the
/// same place, facing the item. It never talks, opens, picks up or pushes: the
/// last key is the player's.
///
/// The keys are held where the game asks for them: a postfix on
/// InputWrapper.GetMovementVectorInt (InputWrapper.cs:211), only for the call in
/// PlayerController.Update (PlayerController.cs:268). Every step then goes
/// through the game's own checks and events, as with a key. The game's own
/// clickBasedWalkPath is not used: it is dropped at the first thing in the way
/// and presses Action on arrival (PlayerController.cs:328-335).
///
/// It stops, and the guide goes on speaking, when the player presses a
/// direction, after a scene, where no safe moment comes between enemies, and
/// when something keeps the player from moving.
/// </summary>
internal static class AutoWalk
{
    internal static bool On { get; private set; }

    /// <summary>-moonaccess-autowalk: the tests let it walk instead of holding keys themselves.</summary>
    internal static bool Test;
    internal static int Taken; // how often it handed over to the player, for the tests

    private static bool _keyWasUp;          // a direction still held from before does not count as taking over
    private static bool _takenOver;
    private static RPGDir4 _face = RPGDir4.Undefined;
    private static float _faceUntil, _stuckSince = -1f, _lostSince = -1f;
    private static Vector2Int _at;
    private static string _sure = "";       // the item whose way crosses something, already warned about

    /// <summary>Turning to the item at the end: walking against it is meant, so nothing is said about it.</summary>
    internal static bool Turning => On && _face != RPGDir4.Undefined;

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(InputWrapper), "GetMovementVectorInt");
        if (m == null) { Plugin.Log.LogError("[AutoWalk] InputWrapper.GetMovementVectorInt not found; no auto-walk."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(AutoWalk), nameof(Keys)));
    }

    public static void Keys(ref Vector2Int __result)
    {
        if (!On || !StepFeedback.InPlayerUpdate || ModSettings.Busy) return;
        if (Scene(Time.realtimeSinceStartup)) return; // over since this frame: Tick hands over in a moment
        if (__result == Vector2Int.zero) _keyWasUp = true;
        else if (_keyWasUp) { _takenOver = true; return; }
        var dir = _face != RPGDir4.Undefined ? _face : Guide.Wanted;
        // The game's input has up as positive y (InputWrapper.cs:226), unlike the map.
        __result = dir switch
        {
            RPGDir4.Up => Vector2Int.up,
            RPGDir4.Down => Vector2Int.down,
            RPGDir4.Left => Vector2Int.left,
            RPGDir4.Right => Vector2Int.right,
            _ => Vector2Int.zero,
        };
    }

    // ---- Starting and stopping ----

    /// <summary>F: walk to the chosen item; while walking, stop.</summary>
    internal static void Toggle(Scanner.Entry? e)
    {
        if (Guide.Next(e) is { } next) { Begin(next, sure: true); return; }
        if (On) { Off(); Guide.Stop(null); SpeechRouter.Speak(T("Stopped walking.")); return; }
        if (Guide.Back is { } back) { Begin(back, sure: true); return; }
        if (e == null) { SpeechRouter.Speak(Scanner.NothingChosen); return; }
        string id = $"{MapModel.Map!.mapId}/{e.Events[0].eventId}/{MapModel.PlayerTile}";
        Begin(e, sure: _sure == id);
        _sure = Guide.Asked ? id : "";
    }

    /// <param name="sure">The player was told what the way crosses, and asked again.</param>
    internal static void Begin(Scanner.Entry e, bool sure)
    {
        Guide.Stop(null);
        LastSaid = ""; On = true; _keyWasUp = _takenOver = false; _face = RPGDir4.Undefined; _stuckSince = _lostSince = -1f; _carried = false;
        if (!Guide.Begin(e, walked: true, sure: sure)) On = false;
        else Plugin.Log.LogInfo($"[AutoWalk] to {e.Name}.");
    }

    /// <summary>No more walking; the guide is left as it is.</summary>
    internal static void Off()
    {
        if (!On) return;
        On = false; _face = RPGDir4.Undefined;
    }

    /// <summary>The player walks from here on, with the guide.</summary>
    internal static void HandOver(string? why)
    {
        if (!On) return;
        Off(); Taken++; Guide.NewWalker();
        Plugin.Log.LogInfo($"[AutoWalk] handed over: {why ?? "silently"}");
        if (why != null) SpeechRouter.Speak($"{why} {Guide.Now}{T(" <F> walks on.")}");
    }

    // ---- Arriving ----

    /// <summary>
    /// The way is done. Turn to the item, then say where the player is.
    /// Not for what starts at a touch: walking into that is the player's to do.
    /// </summary>
    internal static void Arrive(Scanner.Entry e, Func<string> say)
    {
        _say = say;
        _face = RPGDir4.Undefined;
        var dir = e.Stand == e.Tile || e.RidesPast ? RPGDir4.Undefined : MapModel.DirOf(e.Tile - e.Stand);
        if (dir == RPGDir4.Undefined || MapModel.PlayerTile != e.Stand || MapModel.Player!.characterAnimator.GetDirection() == dir || !SafeToFace(e, dir)) { Said(); return; }
        _face = dir;
        _faceUntil = Time.realtimeSinceStartup + 1f;
    }

    private static Func<string>? _say;
    internal static string LastSaid = ""; // on arriving, for the tests

    private static bool SafeToFace(Scanner.Entry e, RPGDir4 dir) =>
        MapModel.CanStep(e.Stand, dir) != StepResult.Open && !Pushes.Find().ContainsKey(e.Tile)
        && !MapModel.Map!.tileEvents.Any(ev => ev != null && ev.mapTransform.mapPosition == e.Tile && EventInfo.Trigger(ev) is { } t
            && (t.triggerType == RPGCutsceneTriggerType.PlayerTouch || t.triggerType == RPGCutsceneTriggerType.EventTouch));

    private static void Said()
    {
        Off();
        if (_say == null) return;
        LastSaid = _say();
        SpeechRouter.Direction(LastSaid, urgent: false);
        _say = null;
    }

    // ---- While walking ----

    private static bool _carried;
    private static bool Scene(float now) => _lostSince >= 0f && !_carried && (now - _lostSince > 1.5f || _talk);
    private static bool _talk;

    internal static void Tick()
    {
        if (!On) return;
        if (ModSettings.Open) { _stuckSince = -1f; _faceUntil = Time.realtimeSinceStartup + 1f; return; }
        float t = Time.realtimeSinceStartup;
        if (MapModel.Map == null || MapModel.PlayerTile is not { } tile) { Off(); return; }
        if (_takenOver)
        {
            _takenOver = false;
            if (_face != RPGDir4.Undefined) Said(); // arrived already
            else HandOver(T("You walk."));
            return;
        }
        if (_face != RPGDir4.Undefined)
        {
            if (MapModel.Player!.characterAnimator.GetDirection() == _face) { Said(); return; }
            if (MapModel.CanStep(tile, _face) == StepResult.Open) { Said(); return; } // walked off: the key would now take a step
            if (!MapWatcher.PlayerCanMove() && MapWatcher.PlayerHasControl()) _faceUntil = t + 1f; // the last step is still being taken
            if (t > _faceUntil) Said();
            return;
        }
        if (!Guide.On) { Off(); return; } // another map, or the goal is gone: the guide has said so

        // A scene: when it is over, the player decides how to go on. Doorways and gaps that move the
        // player on take the keys away for a moment only.
        if (!MapWatcher.PlayerHasControl())
        {
            if (_lostSince < 0f) { _lostSince = t; _carried = _talk = false; }
            _carried |= Guide.Carrying; _talk |= Describe.DialogueNarrator.Showing || Describe.MenuNarrator.Showing;
            _stuckSince = -1f;
            return;
        }
        if (_lostSince >= 0f)
        {
            bool scene = Scene(t);
            _lostSince = -1f;
            if (scene) { Guide.OfferWalk = true; HandOver(null); return; } // the guide says the new way itself
        }
        if (tile != _at || Guide.Wanted == RPGDir4.Undefined || !MapWatcher.PlayerCanMove()) { _at = tile; _stuckSince = -1f; return; }
        if (_stuckSince < 0f) _stuckSince = t;
        else if (t - _stuckSince > 3f) { _stuckSince = -1f; HandOver(T("Something keeps you from walking on.")); }
    }
}
