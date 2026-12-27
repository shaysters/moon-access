using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>What the game says about one step.</summary>
internal enum StepResult
{
    Open = 0,           // MovementValidity.Valid
    BlockedByPlayer = 1,
    BlockedByEvent = 2, // a person or object stands there
    BlockedByTile = 3,  // wall, water, furniture, or the map edge
}

/// <summary>
/// The current map as the player can walk it. Every answer comes from the
/// game's own step rule, never from our own reading of the tiles:
///
///   CharacterController.IsValidMoveDirection(Vector2Int fromRPGPosition, RPGDir4)
///   (decompiled CharacterController.cs:736) → IsValidMoveDirectionSequence:
///   map bounds, MapHandler.CanMoveInOutOfTile_XP leaving and entering,
///   then MapHandler.IsEventBlocking(isPlayerMovement) for people/objects.
///
/// Called on the player's own PlayerController, exactly as the game does
/// for keyboard steps (PlayerController.Update → SetMovement(ValidateMovement)
/// → IsValidMove). IsValidMove first lets everything through when the
/// player's "through" flag is on (CharacterController.cs IsValidMove), so
/// we do the same.
///
/// Coordinates are RPG Maker map positions: x to the right, y downward.
/// Up is y − 1 (RPGDirExtensions.ToVector2Int).
/// </summary>
internal static class MapModel
{
    internal static readonly RPGDir4[] Dirs = { RPGDir4.Up, RPGDir4.Right, RPGDir4.Down, RPGDir4.Left };

    private static MethodInfo? _isValidMoveDirection;
    private static bool _resolved;

    private static void Resolve()
    {
        if (_resolved) return;
        _resolved = true;
        _isValidMoveDirection = AccessTools.Method(typeof(global::CharacterController), "IsValidMoveDirection",
            new[] { typeof(Vector2Int), typeof(RPGDir4) });
        if (_isValidMoveDirection == null)
            Plugin.Log.LogError("[MapModel] CharacterController.IsValidMoveDirection(Vector2Int, RPGDir4) not found.");
    }

    internal static MapHandler? Map => MapHandler.Instance;

    internal static PlayerController? Player
    {
        get
        {
            var pe = PlayerEventBehaviour.Instance;
            return pe == null ? null : pe.GetComponent<PlayerController>();
        }
    }

    /// <summary>The player's tile, or null when there is no map or player.</summary>
    internal static Vector2Int? PlayerTile
    {
        get
        {
            var p = Player;
            if (p == null || Map == null) return null;
            return p.mapTransform.mapPosition;
        }
    }

    internal static bool InBounds(Vector2Int pos)
    {
        var m = Map;
        return m != null && pos.x >= 0 && pos.y >= 0 && pos.x < m.size.x && pos.y < m.size.y;
    }

    /// <summary>
    /// One tile in a direction, RPG coordinates. Same mapping as the game's
    /// internal RPGDirExtensions.ToVector2Int (decompiled RPGDirExtensions.cs:267):
    /// Up = (0,−1), Down = (0,+1), Left = (−1,0), Right = (+1,0).
    /// </summary>
    internal static Vector2Int Offset(RPGDir4 dir) => dir switch
    {
        RPGDir4.Up => new Vector2Int(0, -1),
        RPGDir4.Down => new Vector2Int(0, 1),
        RPGDir4.Left => new Vector2Int(-1, 0),
        RPGDir4.Right => new Vector2Int(1, 0),
        _ => Vector2Int.zero,
    };

    /// <summary>Direction of a unit RPG-coordinate vector.</summary>
    internal static RPGDir4 DirOf(Vector2Int v) =>
        v.y < 0 ? RPGDir4.Up : v.y > 0 ? RPGDir4.Down : v.x < 0 ? RPGDir4.Left : v.x > 0 ? RPGDir4.Right : RPGDir4.Undefined;

    internal static Vector2Int Step(Vector2Int from, RPGDir4 dir) => from + Offset(dir);

    /// <summary>Would the game let the player step from <paramref name="from"/> in this direction now?</summary>
    internal static StepResult CanStep(Vector2Int from, RPGDir4 dir)
    {
        Resolve();
        var player = Player;
        if (player == null || Map == null || _isValidMoveDirection == null) return StepResult.BlockedByTile;
        if (player.eventStateData.through) return StepResult.Open;
        object? r = _isValidMoveDirection.Invoke(player, new object[] { from, dir });
        return (StepResult)Convert.ToInt32(r);
    }

    /// <summary>For planning a way: like CanStep, but an enemy that will be gone or shot by then does not close it.</summary>
    internal static StepResult CanPlan(Vector2Int from, RPGDir4 dir)
    {
        var can = CanStep(from, dir);
        return can == StepResult.BlockedByEvent && Dangers.ShotAway(Step(from, dir)) ? StepResult.Open : can;
    }

    /// <summary>
    /// Every tile the player can reach from <paramref name="start"/> right
    /// now, with its walking distance in steps (breadth-first, whole map).
    /// </summary>
    internal static Dictionary<Vector2Int, int> Reachable(Vector2Int start, int maxTiles = 20000)
    {
        var dist = new Dictionary<Vector2Int, int> { [start] = 0 };
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        while (queue.Count > 0 && dist.Count < maxTiles)
        {
            var cur = queue.Dequeue();
            foreach (var d in Dirs)
            {
                var next = Step(cur, d);
                if (dist.ContainsKey(next) || !InBounds(next)) continue;
                if (CanStep(cur, d) != StepResult.Open) continue;
                dist[next] = dist[cur] + 1;
                queue.Enqueue(next);
            }
        }
        return dist;
    }

    /// <summary>Events standing on a tile that stop the player.</summary>
    internal static List<TileEventBehaviour> BlockingEventsAt(Vector2Int pos)
    {
        var result = new List<TileEventBehaviour>();
        var m = Map;
        if (m == null) return result;
        foreach (var ev in m.GetAllTileEvents(pos))
            if (ev != null && ev.enabled && !ev.CanPassThroughEvent(isPlayerMovement: true))
                result.Add(ev);
        return result;
    }

    // ---- Directions, said the way the player chose (mod settings, "Directions") ----
    // 0: up, down, left, right (the screen). 1: north, south, east, west (up is north).
    // 2: clock face (up is 12 o'clock, right 3, down 6, left 9). Keys are always called by
    // their own names (KeyWord): the arrow keys and the D-pad do not change.

    internal static string DirWord(RPGDir4 d) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => "north", RPGDir4.Down => "south", RPGDir4.Left => "west", RPGDir4.Right => "east", _ => "?" },
        2 => d switch { RPGDir4.Up => "12 o'clock", RPGDir4.Down => "6 o'clock", RPGDir4.Left => "9 o'clock", RPGDir4.Right => "3 o'clock", _ => "?" },
        _ => KeyWord(d),
    };

    /// <summary>The arrow key, or D-pad direction, that walks that way.</summary>
    internal static string KeyWord(RPGDir4 d) => d switch
    {
        RPGDir4.Up => "up",
        RPGDir4.Down => "down",
        RPGDir4.Left => "left",
        RPGDir4.Right => "right",
        _ => "?",
    };

    /// <summary>The same, as the player hears it.</summary>
    internal static string KeyName(RPGDir4 d) => d switch
    {
        RPGDir4.Up => T("up|arrow key"), RPGDir4.Down => T("down|arrow key"), RPGDir4.Left => T("left|arrow key"), RPGDir4.Right => T("right|arrow key"), _ => "?",
    };

    /// <summary>"go ..." / "then ...": up, north, to 12 o'clock.</summary>
    internal static string Toward(RPGDir4 d) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => T("north"), RPGDir4.Down => T("south"), RPGDir4.Left => T("west"), RPGDir4.Right => T("east"), _ => "?" },
        2 => F($"to {Hour(d)} o'clock"),
        _ => d switch { RPGDir4.Up => T("up"), RPGDir4.Down => T("down"), RPGDir4.Left => T("left"), RPGDir4.Right => T("right"), _ => "?" },
    };

    /// <summary>The name of a way across the screen, English like every name in the code.</summary>
    internal static string PathName(RPGDir4 d) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => K("Path north"), RPGDir4.Down => K("Path south"), RPGDir4.Left => K("Path west"), _ => K("Path east") },
        2 => d switch { RPGDir4.Up => K("Path to 12 o'clock"), RPGDir4.Down => K("Path to 6 o'clock"), RPGDir4.Left => K("Path to 9 o'clock"), _ => K("Path to 3 o'clock") },
        _ => d switch { RPGDir4.Up => K("Path up"), RPGDir4.Down => K("Path down"), RPGDir4.Left => K("Path left"), _ => K("Path right") },
    };

    private static int Hour(RPGDir4 d) => d == RPGDir4.Up ? 12 : d == RPGDir4.Right ? 3 : d == RPGDir4.Down ? 6 : 9;

    /// <summary>The direction by itself, as the name of a side.</summary>
    internal static string SideWord(RPGDir4 d) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => T("north|name of a side"), RPGDir4.Down => T("south|name of a side"), RPGDir4.Left => T("west|name of a side"), _ => T("east|name of a side") },
        2 => F($"{Hour(d)} o'clock"),
        _ => d switch { RPGDir4.Up => T("up|name of a side"), RPGDir4.Down => T("down|name of a side"), RPGDir4.Left => T("left|name of a side"), _ => T("right|name of a side") },
    };

    /// <summary>"Facing left."</summary>
    internal static string FacingWords(RPGDir4 d) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => T("Facing north."), RPGDir4.Down => T("Facing south."), RPGDir4.Left => T("Facing west."), RPGDir4.Right => T("Facing east."), _ => "" },
        2 => d == RPGDir4.Undefined ? "" : F($"Facing {Hour(d)} o'clock."),
        _ => d switch { RPGDir4.Up => T("Facing up."), RPGDir4.Down => T("Facing down."), RPGDir4.Left => T("Facing left."), RPGDir4.Right => T("Facing right."), _ => "" },
    };

    /// <summary>What is on that side of you: "Up: wall."</summary>
    internal static string Look(RPGDir4 d, string what) => ModSettings.Directions switch
    {
        1 => d switch { RPGDir4.Up => F($"North: {what}."), RPGDir4.Down => F($"South: {what}."), RPGDir4.Left => F($"West: {what}."), _ => F($"East: {what}.") },
        2 => F($"{Hour(d)} o'clock: {what}."),
        _ => d switch { RPGDir4.Up => F($"Up: {what}."), RPGDir4.Down => F($"Down: {what}."), RPGDir4.Left => F($"Left: {what}."), _ => F($"Right: {what}.") },
    };

    /// <summary>A leg of a way: 3 up, 3 north, 3 steps to 12 o'clock.</summary>
    internal static string Steps(int n, RPGDir4 d) =>
        ModSettings.Directions switch
        {
            1 => d switch { RPGDir4.Up => F($"{n} north"), RPGDir4.Down => F($"{n} south"), RPGDir4.Left => F($"{n} west"), _ => F($"{n} east") },
            2 => N(n, $"{n} step to {Hour(d)} o'clock", $"{n} steps to {Hour(d)} o'clock"),
            _ => d switch { RPGDir4.Up => F($"{n} up"), RPGDir4.Down => F($"{n} down"), RPGDir4.Left => F($"{n} left"), _ => F($"{n} right") },
        };

    /// <summary>Where something is from you: above you, left of you, west of you, at 9 o'clock.</summary>
    internal static string Side(RPGDir4 d) => ModSettings.Directions switch
    {
        2 => F($"at {Hour(d)} o'clock"),
        1 => d switch { RPGDir4.Up => T("north of you"), RPGDir4.Down => T("south of you"), RPGDir4.Left => T("west of you"), _ => T("east of you") },
        _ => d switch { RPGDir4.Up => T("above you"), RPGDir4.Down => T("below you"), RPGDir4.Left => T("left of you"), _ => T("right of you") },
    };

    /// <summary>
    /// How far and which way from one tile to another: "3 up, 2 left", "3 north, 2 west", or on
    /// the clock face the hour it lies at and the steps across the grid: "10 o'clock, 5 steps".
    /// </summary>
    internal static string Offset(Vector2Int from, Vector2Int to)
    {
        var d = to - from;
        if (d == Vector2Int.zero) return ""; // callers say "here" in their own words
        if (ModSettings.Directions == 2)
        {
            // Up is a smaller y. Angle from 12 o'clock, clockwise.
            float angle = Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg;
            int hour = Mathf.RoundToInt((angle + 360f) % 360f / 30f) % 12;
            int n = Math.Abs(d.x) + Math.Abs(d.y);
            int at = hour == 0 ? 12 : hour;
            // Two phrases: the hour and the steps each have number forms of their own (French "1 heure, 5 pas").
            return N(at, $"{at} o'clock", $"{at} o'clock|where it lies") + ", " + N(n, $"{n} step", $"{n} steps|how far away");
        }
        var parts = new List<string>();
        if (d.y != 0) parts.Add(Away(Math.Abs(d.y), d.y < 0 ? RPGDir4.Up : RPGDir4.Down));
        if (d.x != 0) parts.Add(Away(Math.Abs(d.x), d.x < 0 ? RPGDir4.Left : RPGDir4.Right));
        return string.Join(", ", parts);
    }

    private static string Away(int n, RPGDir4 d) => ModSettings.Directions == 1
        ? d switch { RPGDir4.Up => F($"{n} north|how far away"), RPGDir4.Down => F($"{n} south|how far away"), RPGDir4.Left => F($"{n} west|how far away"), _ => F($"{n} east|how far away") }
        : d switch { RPGDir4.Up => F($"{n} up|how far away"), RPGDir4.Down => F($"{n} down|how far away"), RPGDir4.Left => F($"{n} left|how far away"), _ => F($"{n} right|how far away") };
}
