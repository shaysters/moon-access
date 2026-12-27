using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Describe;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// The two booby traps of the main game's hallway (map 63). Whoever steps on
/// their column sets one off: after 0.4 s a globe or computer flies down one
/// row (Quick), or after 0.8 s down the other (Slow), which is chance. A hit
/// throws the player back in front of the column, so the next one comes, and
/// so on: the guide of the 2011 games once led into it 72 times in a row
/// (2026-12-26). It cannot be waited for, only gone through: onto the column
/// in the slow row, then a step aside if it is that row's turn, and on once
/// the thing is past.
/// </summary>
internal static class Throwers
{
    internal enum State { None, Wait, Aside }

    // Turns = on from the step until it is over; Thrower = the event that draws the row and throws.
    private sealed class Trap
    {
        internal GameVar Turns = null!;
        internal int Thing, Column, Quick, Slow, Thrower;
        internal float Since = -1f;
    }

    private static readonly Trap[] Traps =
    {
        new() { Turns = new("Shoot globe"), Thing = 13, Column = 27, Quick = 11, Slow = 12, Thrower = 32 },
        new() { Turns = new("Shoot Computers"), Thing = 26, Column = 47, Quick = 12, Slow = 11, Thrower = 17 },
    };
    private const string Row = "Random# (bullet y final mg)"; // 0 = Quick
    private static readonly GameVar Drawn = new(Row);
    private static Vector2Int _tile;
    private static float _came;

    /// <summary>-moonaccess-nothrowers: as it was before, to see that the test finds the hits.</summary>
    internal static bool Off;
    private static bool Here => !Off && ModSettings.MainGame && MapModel.Map is { mapId: 63 };
    internal static bool Thing(TileEventBehaviour? ev) => ev != null && ev.eventId is 13 or 19 or 24 or 26 && Here;
    private static Trap? At(Vector2Int tile) => Here ? Traps.FirstOrDefault(t => t.Column == tile.x && (tile.y == t.Quick || tile.y == t.Slow)) : null;

    /// <summary>The row that leaves no time for a step aside: ways lead through the other one.</summary>
    internal static bool QuickRow(Vector2Int tile) => At(tile) is { } t && t.Quick == tile.y;
    internal static bool SetsOff(Vector2Int tile) => At(tile) is { } t && t.Turns.Get() is not { boolValue: true };

    internal static void Tick()
    {
        if (!Here || MapModel.PlayerTile is not { } me) return;
        if (me != _tile) { _tile = me; _came = Time.time; }
        foreach (var t in Traps) t.Since = t.Turns.Get() is { boolValue: true } ? (t.Since < 0f ? Time.time : t.Since) : -1f;
    }

    /// <summary>On such a column: Aside when the thing comes down this row, Wait while it is not past.</summary>
    internal static State Now
    {
        get
        {
            if (MapModel.PlayerTile is not { } me || At(me) is not { } t) return State.None;
            // It goes off when the step ends, a moment after the square has changed.
            if (t.Since < 0f) return me != _tile || Time.time - _came < 0.6f ? State.Wait : State.None;
            float on = Time.time - t.Since;
            if (on < 0.08f) return State.Wait; // the row is not drawn yet
            var thing = MapModel.Map!.tileEvents.FirstOrDefault(e => e != null && e.eventId == t.Thing);
            if (thing == null) return State.None;
            var at = thing.mapTransform.mapPosition;
            if (at.x < me.x || (at.y < Mathf.Min(t.Quick, t.Slow) && on > 0.5f)) return State.None;
            return (IsQuick ? t.Quick : t.Slow) == me.y ? State.Aside : State.Wait;
        }
    }

    private static bool IsQuick => Drawn.Get() is { } v && Mathf.RoundToInt(v.numValue) == 0;

    /// <summary>The step out of the way, or null when spikes or a person are there.</summary>
    internal static Step? Aside(Vector2Int me)
    {
        if (At(me) is not { } t) return null;
        var to = new Vector2Int(me.x, me.y == t.Quick ? t.Slow : t.Quick);
        return !Dangers.Spikes(to) && new Routes(me).Take(me, MapModel.DirOf(to - me)) is { } s && s.To == to ? s : null;
    }

    internal static void Attach(Harmony harmony)
    {
        var set = AccessTools.Method(typeof(SetGameVariableCommand), "OnCommandStart");
        if (set == null) { Plugin.Log.LogError("[Throwers] The command that draws the row was not found."); return; }
        harmony.Patch(set, postfix: new HarmonyMethod(typeof(Throwers), nameof(HasDrawn)));
    }

    /// <summary>
    /// The spikes of this hallway jump about, and when they lie on the square to step aside to, nobody gets out of the
    /// way. When they leave only the quick row to enter by, a person has half a second to hear it and press the key.
    /// Then it flies down the other row.
    /// </summary>
    public static void HasDrawn(SetGameVariableCommand __instance, CutsceneContext context)
    {
        try
        {
            if (!Here || __instance.targetGameVariableRef.gameVariable is not { } v || v.name != Row) return;
            if (!ModSettings.HoldShots || MapModel.PlayerTile is not { } me || At(me) is not { } t) return;
            if (context.cutsceneParser.gameObject.GetComponent<TileEventBehaviour>() is not { } by || by.eventId != t.Thrower) return;
            bool quick = Mathf.RoundToInt(v.numValue) == 0;
            if ((quick ? t.Quick : t.Slow) != me.y || (Aside(me) != null && (!quick || AutoWalk.On))) return;
            v.SetNumValue(quick ? 1f : 0f);
            if (TestMode.On) Plugin.Log.LogInfo($"[Throwers] no way out at {me}: it flies down the other row.");
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Throwers] {ex}"); }
    }
}
