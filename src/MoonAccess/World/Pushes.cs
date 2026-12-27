using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Tiles where the game itself moves the player on: stairs drawn at a slant
/// (step onto them going right and the game moves you up and to the right),
/// gaps that are jumped, doorways that walk you through. They are touch events
/// whose commands hold a "Set Move Route" for the player.
///
/// The event's own commands are followed here the way the game runs them, with
/// the player where the route would have them:
///  - conditions: "player is facing ..." (RPGBoolSubdomain, CharacterIsFacing)
///    and numbers, including variables the event has just set from the player's
///    or an event's position (RPGNumSubdomain, CharacterParameter);
///  - moves: MoveRouteRunner.Execute. A move that is blocked is left out when
///    the route says "skip if cannot move" (MoveRouteManager.ProcessCommandsLoop).
///    A slanted move is allowed when either of its two orders of plain steps is
///    (CharacterController.IsValidMove, RPG Maker XP). Jumps ignore walls.
/// Anything this cannot follow for certain gives no answer, and the route then
/// treats the tile as a story trigger to go around.
/// </summary>
internal static class Pushes
{
    internal readonly struct Landing
    {
        internal readonly Vector2Int At; internal readonly RPGDir4 Facing; internal readonly bool Jump, Fires;
        internal Landing(Vector2Int at, RPGDir4 facing, bool jump, bool fires) { At = at; Facing = facing; Jump = jump; Fires = fires; }
    }

    // ---- Telling the player ----

    private static Vector2Int? _carriedFrom;
    private static int _carriedOn;
    private static bool _jump;

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(RPGCutsceneTrigger), "TriggerCutscene");
        if (m == null) { Plugin.Log.LogError("[Pushes] RPGCutsceneTrigger.TriggerCutscene not found; carried steps stay silent."); return; }
        harmony.Patch(m, prefix: new HarmonyMethod(typeof(Pushes), nameof(Started)));
    }

    public static void Started(RPGCutsceneTrigger __instance)
    {
        try
        {
            var ev = __instance.GetComponent<TileEventBehaviour>();
            if (ev == null || !Moves(__instance) || !Quiet(ev) || MapModel.PlayerTile is not { } tile) return;
            _carriedFrom ??= tile; // one push can lead to the next
            _carriedOn = MapModel.Map!.mapId;
            _jump = Commands(__instance).OfType<SetMoveRouteCommand>().Any(m => m.moveRoute.moveRouteData.Any(x => x.commandType == MoveRouteCommandType.Jump));
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Pushes] {ex.Message}"); }
    }

    /// <summary>The game moved the player somewhere: say so, or the player's own count of steps goes wrong.</summary>
    internal static void Tick()
    {
        if (_carriedFrom is not { } from) return;
        if (MapModel.Map == null || MapModel.Map.mapId != _carriedOn) { _carriedFrom = null; return; }
        if (!MapWatcher.PlayerCanMove() || MapModel.PlayerTile is not { } now) return;
        _carriedFrom = null;
        if (now == from) return;
        string way = Scanner.Offset(from, now);
        SpeechRouter.Speak(_jump ? F($"Jumped {way}.") : now.x != from.x && now.y != from.y ? F($"Slope, {way}.") : F($"Carried {way}."), interrupt: false);
    }

    /// <summary>Every touch event on the map that moves the player.</summary>
    internal static Dictionary<Vector2Int, TileEventBehaviour> Find()
    {
        var found = new Dictionary<Vector2Int, TileEventBehaviour>();
        var map = MapModel.Map;
        if (map == null) return found;
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || !ev.enabled || EventInfo.Page(ev) < 0) continue;
            var t = EventInfo.Trigger(ev);
            if (t == null) continue;
            if (Moves(t))
                found[ev.mapTransform.mapPosition] = ev;
        }
        return found;
    }

    private static bool Moves(RPGCutsceneTrigger t) =>
        (t.triggerType == RPGCutsceneTriggerType.PlayerTouch || t.triggerType == RPGCutsceneTriggerType.EventTouch) && t.HasMeaningfulCommandsToExecute()
        && Commands(t).Any(c => c is SetMoveRouteCommand m && m.moveRoute.targetEventType == TargetEventType.Player && m.moveRoute.moveRouteData.Any(Travels));

    internal static bool IsQuietPush(TileEventBehaviour ev) => EventInfo.Trigger(ev) is { } t && Moves(t) && Quiet(ev);

    /// <summary>It is a jump over a gap, set off by walking against it.</summary>
    internal static bool IsJump(TileEventBehaviour ev) => IsQuietPush(ev) && Commands(EventInfo.Trigger(ev))
        .OfType<SetMoveRouteCommand>().Any(m => m.moveRoute.moveRouteData.Any(x => x.commandType == MoveRouteCommandType.Jump));

    private static IEnumerable<Command> Commands(RPGCutsceneTrigger t)
    {
        var scheme = t.cutsceneParams.cutsceneGraph != null ? t.cutsceneParams.cutsceneGraph.cutsceneScheme : null;
        return scheme == null ? Enumerable.Empty<Command>() : scheme.Commands.Where(c => c != null && c.page == t.cutsceneParams.page);
    }

    internal static bool Travels(MoveRouteData m) =>
        m.commandType is >= MoveRouteCommandType.MoveDown and <= MoveRouteCommandType.Jump or MoveRouteCommandType.TeleportTo;

    // Variables such an event sets only to do its own work.
    private static readonly HashSet<string> OwnBusiness = new()
    {
        "IMMOBILIZE PLAYER", "player x", "player y", "scn x player [exclusive]", "scn y player [exclusive]",
        "~player jumped up", "Middleage 3 - cliff < side",
    };

    // Those of them that say where the player is: the event's own pages, and what it does the next time, hang on them.
    private static readonly HashSet<string> Sides = new() { "~player jumped up", "Middleage 3 - cliff < side" };

    /// <summary>Using it changes what it does the next time.</summary>
    internal static bool Flips(TileEventBehaviour ev) => EventInfo.Trigger(ev) is { } t && Commands(t)
        .Any(c => c is SetGameVariableCommand s && s.targetGameVariableRef.gameVariable is { } v && Sides.Contains(v.name));

    // A plain "True" is sometimes stored as a constant and sometimes as written text.
    private static bool IsTrue(ExpressionData x) => x.inputType == ExpressionData.InputType.Constant ? x.inputBool
        : (string.IsNullOrEmpty(x.contents) ? x.readableContents : x.contents)?.Trim() != "False";

    /// <summary>It only moves the player and tells no story: a route may use it freely.</summary>
    internal static bool Quiet(TileEventBehaviour ev) => Quiet(ev, heldIsFine: false);

    /// <summary>It only moves the player, though it leaves them held for the scene that comes next.</summary>
    internal static bool OnlyWalksThePlayer(TileEventBehaviour ev) => EventInfo.Trigger(ev) is { } t && Moves(t) && Quiet(ev, heldIsFine: true);

    private static bool Quiet(TileEventBehaviour ev, bool heldIsFine)
    {
        bool held = false;
        if (EventInfo.Trigger(ev) is not { } trigger) return false; // none of its pages is on
        foreach (var c in Commands(trigger))
        {
            if (c is SetGameVariableCommand h && h.targetGameVariableRef.gameVariable is { name: "IMMOBILIZE PLAYER" }) held = IsTrue(h.expressionData);
            switch (c)
            {
                case EntryCommand: case CommentCommand: case ConditionalCommand: case FlowLabel_ElseCommand: case FlowLabel_BranchEndCommand:
                case RPGPlayAudioCommand: case WaitCommand: case WaitForMoveRouteCompletionCommand: break;
                case SetMoveRouteCommand m when m.moveRoute.targetEventType == TargetEventType.Player: break;
                case SetGameVariableCommand s when s.targetGameVariableRef.gameVariable is { } v && OwnBusiness.Contains(v.name): break;
                default: return false;
            }
        }
        return heldIsFine || !held; // a scene takes over when the player is left unable to move
    }

    /// <summary>
    /// Where the player ends up when the event starts with the player at a tile,
    /// facing that way. Null when that cannot be told for certain.
    /// </summary>
    internal static Landing? After(TileEventBehaviour ev, Vector2Int at, RPGDir4 facing)
    {
        try
        {
            var walker = new Walker(at, facing);
            return walker.Run(Commands(EventInfo.Trigger(ev)).ToList()) ? new Landing(walker.At, walker.Facing, walker.Jumped, walker.Fires) : null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Pushes] event {ev.eventId}: {ex.Message}"); return null; }
    }

    /// <summary>The end of a branch that is not run, from the command it starts at.</summary>
    internal static int Skip(List<Command> commands, int i, bool stopAtElse)
    {
        for (int depth = 0, j = i + 1; j < commands.Count; j++)
        {
            if (commands[j] is ConditionalCommand) depth++;
            else if (commands[j] is FlowLabel_BranchEndCommand) { if (depth-- == 0) return j; }
            else if (stopAtElse && depth == 0 && commands[j] is FlowLabel_ElseCommand) return j;
        }
        return commands.Count;
    }

    private sealed class Walker
    {
        internal Vector2Int At; internal RPGDir4 Facing; internal bool Jumped, Fires;
        private bool _through, _fixed;
        private readonly Dictionary<string, float?> _set = new();

        internal Walker(Vector2Int at, RPGDir4 facing)
        {
            At = at; Facing = facing;
            var s = MapModel.Player!.eventStateData;
            _through = s.through; _fixed = s.directionFix;
        }

        internal bool Run(List<Command> commands)
        {
            for (int i = 0; i < commands.Count; i++)
                switch (commands[i])
                {
                    case ConditionalCommand cond:
                        if (Holds(cond.conditionalData) is not { } yes) return false;
                        if (!yes) i = Skip(commands, i, stopAtElse: true);
                        break;
                    case FlowLabel_ElseCommand: // the end of a branch that was taken
                        i = Skip(commands, i, stopAtElse: false);
                        break;
                    case SetGameVariableCommand set:
                        if (set.targetGameVariableRef.gameVariable is { } v)
                            _set[v.name] = set.setMode.ToString() == "Set" ? Number(set.expressionData, set.customVariablesCollection) : null;
                        break;
                    case SetMoveRouteCommand m when m.moveRoute.targetEventType == TargetEventType.Player:
                        if (m.moveRoute.repeatAction || !Walk(m.moveRoute)) return false;
                        break;
                    case FlowLabel_LoopCommand: case SetEventLocationCommand: case TransferPlayerCommand: case CallCommonEventCommand:
                        return false;
                }
            return true;
        }

        private bool? Holds(ConditionalData data)
        {
            bool all = true, any = false;
            foreach (var e in data.elements)
            {
                if (Holds(e, data.customVariablesCollection) is not { } yes) return null;
                all &= yes; any |= yes;
            }
            return data.andGroup ? all : any;
        }

        private bool? Holds(ConditionalDataElement e, CustomVariablesCollection vars)
        {
            if (e.elementType != ConditionalDataElement.ElementType.Compare) return null;
            if (e.comparisonType == ComparisonType.Number)
            {
                if (Number(e.leftExpression, vars) is not { } a || Number(e.rightExpression, vars) is not { } b) return null;
                bool? r = e.numberComparison.ToString() switch
                {
                    "EqualTo" => a == b,
                    "LessThan" => a < b,
                    "LessThanOrEqualTo" => a <= b,
                    "GreaterThan" => a > b,
                    "GreaterThanOrEqualTo" => a >= b,
                    _ => null,
                };
                return r == null ? null : r.Value != e.notComparison;
            }
            if (e.leftExpression.inputType == ExpressionData.InputType.CustomExpressionVariable)
            {
                var v = vars.GetCustomExpressionVariable(e.leftExpression.customExpressionVariableName);
                if (v == null) return null;
                if (v.comparisonType == ComparisonType.Bool && v.enumTypeIndex == (int)RPGBoolSubdomain.ExpressionType.CharacterIsFacing && v.GetCharacterIndex() == -1)
                    return e.rightExpression.inputType != ExpressionData.InputType.Constant ? null
                        : (Facing == v.GetRPGDir4()) == e.rightExpression.inputBool != e.notComparison;
            }
            if (e.leftExpression.inputType == ExpressionData.InputType.GameVariable && e.leftExpression.inputGVRef.gameVariable is { } g && _set.ContainsKey(g.name)) return null;
            return e.Evaluate(vars);
        }

        private float? Number(ExpressionData x, CustomVariablesCollection vars)
        {
            switch (x.inputType)
            {
                case ExpressionData.InputType.Constant: return x.inputNum;
                case ExpressionData.InputType.GameVariable:
                    return x.inputGVRef.gameVariable is not { } g ? null : _set.TryGetValue(g.name, out var was) ? was : g.numValue;
                case ExpressionData.InputType.CustomExpressionVariable:
                    var v = vars.GetCustomExpressionVariable(x.customExpressionVariableName);
                    if (v == null || v.comparisonType != ComparisonType.Number || v.enumTypeIndex != (int)RPGNumSubdomain.ExpressionType.CharacterParameter) return null;
                    var what = (RPGNumSubdomain.CharacterParameterType)v.GetRPGParameterIndex();
                    var tile = At;
                    if (v.GetEventId() != -1)
                    {
                        var ev = MapHandler.Instance.GetTileEventById(v.GetEventId());
                        if (ev == null) return null;
                        tile = ev.mapTransform.mapPosition;
                    }
                    return what switch
                    {
                        RPGNumSubdomain.CharacterParameterType.MapX => tile.x,
                        RPGNumSubdomain.CharacterParameterType.MapY => tile.y,
                        _ => null,
                    };
                default: return null;
            }
        }

        private bool Walk(MoveRoute route)
        {
            foreach (var m in route.moveRouteData)
            {
                var was = At;
                switch (m.commandType)
                {
                    case MoveRouteCommandType.MoveUp: if (!Go(route, RPGDir4.Up)) return false; break;
                    case MoveRouteCommandType.MoveDown: if (!Go(route, RPGDir4.Down)) return false; break;
                    case MoveRouteCommandType.MoveLeft: if (!Go(route, RPGDir4.Left)) return false; break;
                    case MoveRouteCommandType.MoveRight: if (!Go(route, RPGDir4.Right)) return false; break;
                    case MoveRouteCommandType.OneStepForward: if (!Go(route, Facing)) return false; break;
                    case MoveRouteCommandType.OneStepBackward: if (!Go(route, Back(Facing), turn: false)) return false; break;
                    case MoveRouteCommandType.MoveUpperLeft: if (!Slant(route, RPGDir4.Up, RPGDir4.Left)) return false; break;
                    case MoveRouteCommandType.MoveUpperRight: if (!Slant(route, RPGDir4.Up, RPGDir4.Right)) return false; break;
                    case MoveRouteCommandType.MoveLowerLeft: if (!Slant(route, RPGDir4.Down, RPGDir4.Left)) return false; break;
                    case MoveRouteCommandType.MoveLowerRight: if (!Slant(route, RPGDir4.Down, RPGDir4.Right)) return false; break;
                    case MoveRouteCommandType.Jump:
                        var j = m.vector2IntValue;
                        if (!MapModel.InBounds(At + j)) return false;
                        At += j;
                        if (j != Vector2Int.zero)
                        {
                            Jumped = true;
                            if (!_fixed) Facing = MapModel.DirOf(Math.Abs(j.x) > Math.Abs(j.y) ? new Vector2Int(j.x, 0) : new Vector2Int(0, j.y));
                        }
                        break;
                    case MoveRouteCommandType.TurnUp: Turn(RPGDir4.Up); break;
                    case MoveRouteCommandType.TurnDown: Turn(RPGDir4.Down); break;
                    case MoveRouteCommandType.TurnLeft: Turn(RPGDir4.Left); break;
                    case MoveRouteCommandType.TurnRight: Turn(RPGDir4.Right); break;
                    case MoveRouteCommandType.Turn180: Turn(Back(Facing)); break;
                    case MoveRouteCommandType.ThroughOn: _through = true; break;
                    case MoveRouteCommandType.ThroughOff: _through = false; break;
                    case MoveRouteCommandType.DirectionFixOn: _fixed = true; break;
                    case MoveRouteCommandType.DirectionFixOff: _fixed = false; break;
                    case MoveRouteCommandType.MoveAtRandom: case MoveRouteCommandType.MoveTowardPlayer: case MoveRouteCommandType.MoveAwayFromPlayer:
                    case MoveRouteCommandType.TurnAtRandom: case MoveRouteCommandType.Turn90RightOrLeft: case MoveRouteCommandType.Turn90Left:
                    case MoveRouteCommandType.Turn90Right: case MoveRouteCommandType.TurnTowardPlayer: case MoveRouteCommandType.TurnAwayFromPlayer:
                    case MoveRouteCommandType.TeleportTo:
                        return false;
                }
                Fires = At != was; // the last forced step ends the route, and may start what lies there
            }
            return true;
        }

        private static RPGDir4 Back(RPGDir4 d) => MapModel.DirOf(-MapModel.Offset(d));

        private void Turn(RPGDir4 d) { if (!_fixed) Facing = d; }

        private bool Open(Vector2Int from, RPGDir4 d) =>
            MapModel.InBounds(MapModel.Step(from, d)) && (_through || MapModel.CanStep(from, d) == StepResult.Open);

        /// <returns>False when the game would wait there until the way is free.</returns>
        private bool Go(MoveRoute route, RPGDir4 d, bool turn = true)
        {
            if (turn) Turn(d);
            if (Open(At, d)) At = MapModel.Step(At, d);
            else return route.skipIfCannotMove;
            return true;
        }

        private bool Slant(MoveRoute route, RPGDir4 a, RPGDir4 b)
        {
            if (Open(At, a) && Open(MapModel.Step(At, a), b) || Open(At, b) && Open(MapModel.Step(At, b), a))
            {
                At = MapModel.Step(MapModel.Step(At, a), b);
                Turn(b); // faces left or right (LOCK_DIAGONAL_MOVE_FACING_DIR_TO_HORIZONTAL)
                return true;
            }
            Turn(a); // refused: faces up or down (SetMovement, RPGMakerUtils.VectorToRPGDir4)
            return route.skipIfCannotMove;
        }
    }
}
