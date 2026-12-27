using System;
using System.Linq;
using System.Collections.Generic;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// What a map event is to the player, read live from its active page: how it
/// is triggered, what its commands do, and what it looks like.
/// </summary>
internal static class EventInfo
{
    internal static string Graphic(TileEventBehaviour ev)
    {
        // Developers use character sprites at zero opacity as invisible
        // markers (map 38: the wrecked car's tiles carry a boy sprite), so
        // an invisible graphic says nothing about the event.
        try
        {
            var s = ev.eventStateData;
            if (s.opacity <= 0f || s.transparent) return "";
            return s.spriteInfo.graphicIndexedStringKey.key ?? "";
        }
        catch { return ""; }
    }

    // Every light switch in the game is a "c_powder" sprite (invisible once
    // the light is on) whose page changes the darkness fog.
    internal static string RawGraphic(TileEventBehaviour ev)
    {
        try { return ev.eventStateData.spriteInfo.graphicIndexedStringKey.key ?? ""; } catch { return ""; }
    }

    /// <summary>
    /// The event's page as the game will have it when the player comes near: the active
    /// one, or -1 for none. Events marked cullUpdatesByPlayerPos only look at their page
    /// conditions while the player is within 5 tiles (TileEventBehaviour.CanRunUpdate,
    /// TileEventBehaviour.cs:147, called from MapHandler.UpdateTileEvents, MapHandler.cs:803).
    /// From further away their page is stale, so it is worked out here the same way
    /// RefreshActiveTrigger does it (RPGCutsceneTriggerSwitcher.cs:137: the last page whose
    /// conditions hold), without changing anything in the game. The memory link spot on
    /// the building site (map 49, event 29) waits like this.
    /// </summary>
    internal static int Page(TileEventBehaviour ev)
    {
        var sw = ev.triggerSwitcher;
        if (sw == null) return 0;
        if (!ev.cullUpdatesByPlayerPos || !sw.enabled || PlayerController.Instance == null || ev.CanRunUpdate()) return sw.activeTriggerIndex;
        try
        {
            for (int i = sw.conditions.Count - 1; i >= 0; i--)
                if (sw.conditions[i].conditionalData.Evaluate()) return i;
            return -1;
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[EventInfo] page of event {ev.eventId}: {ex.Message}"); return sw.activeTriggerIndex; }
    }

    /// <summary>The trigger of <see cref="Page"/>, like GetCurrentCutsceneTrigger.</summary>
    internal static RPGCutsceneTrigger? Trigger(TileEventBehaviour ev)
    {
        if (ev.triggerSwitcher == null) return ev.GetCurrentCutsceneTrigger();
        int page = Page(ev);
        return page < 0 || page >= ev.triggerSwitcher.conditions.Count ? null : ev.triggerSwitcher.conditions[page].trigger as RPGCutsceneTrigger;
    }

    /// <summary>
    /// Some Action pages first check which way the player faces: Minisode 2's lift button on the
    /// office floor (map 19, event 20) only works from below, facing up; its door to the stairs
    /// (map 32, event 7) does something else when faced from below. The page's first command is
    /// then a ConditionalCommand on CharacterIsFacing for the player (index -1) (MapDump shows
    /// "[IF &lt;CharacterIsFacing -1 Up&gt; Bool 0/True]"). Must: the only facing that does the page's
    /// work. Never: the facing that does nothing (the IF holds only an exit or goes straight to Else).
    /// </summary>
    internal static void Facing(TileEventBehaviour ev, out RPGDir4? must, out RPGDir4? never)
    {
        must = never = null;
        try
        {
            if (Trigger(ev) is not { } t || t.cutsceneParams.cutsceneGraph?.cutsceneScheme is not { } scheme) return;
            var cmds = scheme.Commands.Where(c => c != null && c.page == t.cutsceneParams.page && c is not EntryCommand && c is not CommentCommand).Take(2).ToList();
            if (cmds.Count < 2 || cmds[0] is not ConditionalCommand cond || cond.conditionalData.elements.Count != 1) return;
            var e = cond.conditionalData.elements[0];
            if (e.elementType != ConditionalDataElement.ElementType.Compare || e.leftExpression.inputType != ExpressionData.InputType.CustomExpressionVariable
                || e.rightExpression.inputType != ExpressionData.InputType.Constant) return;
            var v = cond.conditionalData.customVariablesCollection?.GetCustomExpressionVariable(e.leftExpression.customExpressionVariableName, ComparisonType.Bool);
            if (v == null || v.enumTypeIndex != (int)RPGBoolSubdomain.ExpressionType.CharacterIsFacing || v.GetCharacterIndex() != -1) return;
            bool facing = e.rightExpression.inputBool != e.notComparison; // the IF holds when facing that way
            var next = cmds[1].GetType().Name;
            bool empty = next.StartsWith("FlowLabel_Else") || next.StartsWith("FlowLabel_ExitEventProcessing") || next.StartsWith("FlowLabel_BranchEnd");
            if (facing == !empty) must = v.GetRPGDir4(); else never = v.GetRPGDir4();
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[EventInfo] facing of event {ev.eventId}: {ex.Message}"); }
    }

    /// <summary>Kind and spoken name, or false when the player has no use for the event now.</summary>
    internal static bool Classify(TileEventBehaviour ev, out Kind kind, out string name)
    {
        kind = Kind.Hidden; name = "";
        var map = MapModel.Map;
        if (map == null || !ev.enabled || !ev.gameObject.activeInHierarchy) return false;
        if (ev.gameObject.name.StartsWith("\\cat_actor")) return false; // party followers
        if (Page(ev) < 0) return false; // no active page

        var at = ev.mapTransform.mapPosition;
        if (Catalogue.Away(map.mapId, ev.eventId, at.x, at.y) || Catalogue.Gone(map.mapId, ev.eventId, Page(ev))) return false;
        var trigger = Trigger(ev);
        string graphic = Graphic(ev);
        bool arrow = graphic.StartsWith("direction arrows");
        bool action = trigger != null && trigger.triggerType == RPGCutsceneTriggerType.ActionButton;
        bool touch = trigger != null && (trigger.triggerType == RPGCutsceneTriggerType.PlayerTouch
                                         || trigger.triggerType == RPGCutsceneTriggerType.EventTouch);
        Read(trigger, out bool any, out bool leaves, out bool tells, out bool fog);
        bool usable = any && (action || (touch && (leaves || tells)));

        if (Catalogue.Event(map.mapId, ev.eventId, out var k, out var n))
        {
            // A person in view counts even with nothing to say; the scanner marks them.
            bool seen = k == Kind.Person && graphic.Length > 0;
            if (k == Kind.Hidden || !(usable || arrow || seen || (any && touch) || Catalogue.Always(map.mapId, ev.eventId))) return false;
            kind = k; name = n;
            return true;
        }
        if (arrow && Pushes.IsJump(ev)) { kind = Kind.Thing; name = K("Gap to jump over"); return true; }
        // A jump set off by pressing Action at the arrow (map 47 events 20 to 22, the only way off the
        // ledge after the hacky sack scene; map 30 events 24, 25; map 72 events 20, 21). Routes cannot
        // use it, so it is listed, and the guide brings the player beside it, facing it.
        if (arrow && action && usable && JumpsPlayer(trigger!)) { kind = Kind.Thing; name = K("Gap to jump over"); return true; }
        if (arrow)
        {
            kind = Kind.Exit;
            name = MapModel.PathName(ev.eventStateData.spriteInfo.rpgDir4);
            return true;
        }
        if (Catalogue.Person(graphic) is { } person) { kind = Kind.Person; name = person; return true; }
        if (touch && graphic.Length == 0 && Link(trigger!) is { } gives)
        {
            if (!gives) return false; // its colour is collected and it does nothing else
            kind = Kind.Thing; name = K("Memory link spot"); return true;
        }
        if (touch && tells && !leaves && graphic.Length == 0 && Idle(ev, trigger!)) return false;
        if (!usable && any && touch && graphic.Length == 0 && StartsScene(ev, trigger!)) { kind = Kind.Story; name = K("Story trigger"); return true; }
        if (!usable) return false;
        // The other doctor with the helmet on (map 2 event 14 pages 8, 9): a drawing on a sheet several people share.
        if (action && Sight.WhoIs(ev) is { } drawn) { kind = Kind.Person; name = drawn; return true; }
        string? obj = Catalogue.Object(graphic);
        if (leaves) { kind = Kind.Exit; name = obj ?? K("Way out"); }
        else if (action)
        {
            kind = Kind.Thing;
            name = obj ?? (fog && RawGraphic(ev) == "c_powder" ? K("Light switch") : K("Something to examine"));
        }
        else { kind = obj != null ? Kind.Thing : Kind.Story; name = obj ?? K("Story trigger"); }
        return true;
    }

    /// <summary>
    /// Stepping here starts a scene although the page itself shows nothing: it
    /// takes control away (map 27, sitting down), moves the view to something
    /// (Minisode 1 map 27, the moles that block the way), or sets a variable that a
    /// running page of another event waits for (map 49 event 23, map 118 event 78).
    /// </summary>
    // The variables the link counter reads (common event 121 SF_MemColBarsRefresh counts the five colours;
    // map 49 event 30 sets "---TAKE BLUE", which a running page turns into the blue link).
    // Each maps to the colour the counter reads, so a spot drops off the list once its colour is got
    // (map 49 has twelve spots that all give blue).
    private static readonly Dictionary<string, GameVar> LinkVariables = new(StringComparer.Ordinal)
    {
        ["*GOT* BLUE"] = new("*GOT* BLUE"), ["---TAKE BLUE"] = new("*GOT* BLUE"), ["GREEN"] = new("GREEN"),
        ["YELLOW"] = new("YELLOW"), ["RED"] = new("RED"), ["PURPLE"] = new("PURPLE"),
    };

    /// <summary>
    /// Walking onto this invisible spot gives a memory link ("Memory links may also be acquired
    /// from exploration", map 49 events 25, 29, 30). A sighted player finds them by looking around.
    /// </summary>
    private static bool JumpsPlayer(RPGCutsceneTrigger t) => t.cutsceneParams.cutsceneGraph != null
        && t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands.Any(c => c.page == t.cutsceneParams.page && c is SetMoveRouteCommand m
            && m.moveRoute.targetEventType == TargetEventType.Player && m.moveRoute.moveRouteData.Any(x => x.commandType == MoveRouteCommandType.Jump));

    /// <returns>True: gives a link not yet got. False: sets only link variables, all got. Null: not a link spot.</returns>
    private static bool? Link(RPGCutsceneTrigger t)
    {
        if (t.cutsceneParams.cutsceneGraph == null) return null;
        bool any = false, other = false;
        foreach (var c in t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands)
        {
            if (c.page != t.cutsceneParams.page || c is not SetGameVariableCommand set) continue;
            if (set.selfSwitchIndex >= 0 || set.targetGameVariableRef.gameVariable is not { } v) continue; // its own switch
            if (!LinkVariables.TryGetValue(v.name, out var got)) { other = true; continue; }
            any = true;
            if (got.Get() is not { boolValue: true }) return true;
        }
        return any && !other ? false : null;
    }

    /// <summary>
    /// The yes or no a command always sets, or null when it depends on something. The games store it
    /// as the text "True" or "False" (ExpressionData.EvaluateBool, InputType.StringExpression), seldom as a constant.
    /// </summary>
    internal static bool? FixedBool(ExpressionData e) => e.inputType switch
    {
        ExpressionData.InputType.Constant => e.inputBool,
        ExpressionData.InputType.StringExpression => e.contents switch { "True" or "true" => true, "False" or "false" => false, _ => null },
        _ => null,
    };

    /// <summary>
    /// The page has something to say, but not now: its own conditions leave only sounds, and flags nothing on the
    /// map answers to. Map 2 event 19 (and its copy on map 151): the doctor calls the player back there while he
    /// has the monitor to give, and that opens the stairs; before and after, it is an empty square. Hiding it by
    /// hand left no way on (whole run Z-main-new, 2026-12-23). Whatever cannot be told for certain counts as "it does".
    /// </summary>
    private static bool Idle(TileEventBehaviour ev, RPGCutsceneTrigger t)
    {
        var commands = t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands.Where(c => c != null && c.page == t.cutsceneParams.page).ToList();
        var set = new HashSet<GameVariable>();
        bool held = false;
        for (int i = 0; i < commands.Count; i++)
            switch (commands[i])
            {
                case ConditionalCommand cond:
                    if (Certain(cond.conditionalData, set) is not { } yes) return false;
                    if (!yes) i = Pushes.Skip(commands, i, stopAtElse: true);
                    break;
                case FlowLabel_ElseCommand: i = Pushes.Skip(commands, i, stopAtElse: false); break; // the end of a branch that was taken
                case EntryCommand: case CommentCommand: case FlowLabel_BranchEndCommand: case RPGPlayAudioCommand: break;
                case SetGameVariableCommand s:
                    if (s.selfSwitchIndex >= 0 || s.targetGameVariableRef.gameVariable is not { } v) return false;
                    if (v.name == "IMMOBILIZE PLAYER") { if (FixedBool(s.expressionData) is not { } hold) return false; held = hold; break; }
                    if (v.variableType == GameVariableType.Bool && FixedBool(s.expressionData) == v.boolValue && !set.Contains(v)) break;
                    if (Matters(v, ev)) return false;
                    set.Add(v);
                    break;
                default: return false;
            }
        return !held;
    }

    /// <summary>What a condition comes to now, or null when that hangs on more than flags and numbers.</summary>
    private static bool? Certain(ConditionalData data, HashSet<GameVariable> set)
    {
        bool Plain(ExpressionData x) => x.inputType switch
        {
            ExpressionData.InputType.Constant => true,
            ExpressionData.InputType.GameVariable => x.inputGVRef.gameVariable is { } g && !set.Contains(g),
            ExpressionData.InputType.StringExpression => FixedBool(x) != null || float.TryParse(x.contents, out _),
            _ => false,
        };
        return data.elements.All(e => e.elementType != ConditionalDataElement.ElementType.Compare || Plain(e.leftExpression) && Plain(e.rightExpression)) ? data.Evaluate() : null;
    }

    /// <summary>Another event of the map does something else once this flag changes; also when none of them reads it (it may count elsewhere).</summary>
    private static bool Matters(GameVariable v, TileEventBehaviour self)
    {
        bool Reads(ConditionalData d) => d.elements.Any(e => e.elementType == ConditionalDataElement.ElementType.Compare
            && (e.leftExpression.inputType == ExpressionData.InputType.GameVariable && e.leftExpression.inputGVRef.gameVariable == v
                || e.rightExpression.inputType == ExpressionData.InputType.GameVariable && e.rightExpression.inputGVRef.gameVariable == v));
        bool read = false;
        foreach (var other in MapModel.Map!.tileEvents)
        {
            if (other == null || other == self || other.triggerSwitcher == null) continue;
            foreach (var page in other.triggerSwitcher.conditions)
            {
                var p = page.trigger as RPGCutsceneTrigger;
                if (Reads(page.conditionalData)) { read = true; if (p == null || Noticeable(p)) return true; }
                if (p != null && p.cutsceneParams.cutsceneGraph?.cutsceneScheme is { } scheme
                    && scheme.Commands.Any(c => c is ConditionalCommand cond && c.page == p.cutsceneParams.page && Reads(cond.conditionalData))) return true;
            }
        }
        return !read;
    }

    private static bool StartsScene(TileEventBehaviour ev, RPGCutsceneTrigger t)
    {
        var sets = new HashSet<GameVariable>();
        foreach (var c in t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands)
        {
            if (c is ScrollMapCommand && c.page == t.cutsceneParams.page) return true;
            if (c is not SetGameVariableCommand set || c.page != t.cutsceneParams.page || set.targetGameVariableRef.gameVariable is not { } v) continue;
            if (v.name == "IMMOBILIZE PLAYER" && !v.boolValue) return true;
            // Setting it to what it already is wakes nothing (map 142 events 31 and 32 after the waiting scene).
            if (v.variableType == GameVariableType.Bool && FixedBool(set.expressionData) == v.boolValue) continue;
            if (v.name != "LIGHT VERT ACTIV") sets.Add(v); // lighting in the last hallways
        }
        if (sets.Count == 0) return false;
        foreach (var other in MapModel.Map!.tileEvents)
        {
            var sw = other == null || other == ev ? null : other.triggerSwitcher;
            if (sw == null) continue;
            // The highest page whose conditions hold is the active one (RPGCutsceneTriggerSwitcher.RefreshActiveTrigger
            // counts down), so a new flag can only wake a page above it.
            for (int i = Page(other!) + 1; i < sw.conditions.Count; i++)
            {
                if (sw.conditions[i].trigger is not RPGCutsceneTrigger p || p.triggerType != RPGCutsceneTriggerType.OnUpdate || !Noticeable(p)) continue;
                foreach (var e in sw.conditions[i].conditionalData.elements)
                    if (e.leftExpression.inputType == ExpressionData.InputType.GameVariable && e.leftExpression.inputGVRef.gameVariable is { } g && sets.Contains(g)) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The page does more than tidy up: many events only erase themselves once a flag is set (map 29 events 42
    /// to 47, map 8 events 40 and 41), and some only turn a figure round (map 2 event 37, map 89 event 40).
    /// </summary>
    private static bool Noticeable(RPGCutsceneTrigger t)
    {
        if (t.cutsceneParams.cutsceneGraph?.cutsceneScheme is not { } scheme) return false;
        foreach (var c in scheme.Commands)
        {
            if (c == null || c.page != t.cutsceneParams.page || c is EntryCommand or CommentCommand or WaitCommand or EraseEventCommand) continue;
            if (c is SetMoveRouteCommand m && m.moveRoute.moveRouteData.All(x => x.commandType is >= MoveRouteCommandType.TurnDown and <= MoveRouteCommandType.TurnAwayFromPlayer or MoveRouteCommandType.Wait)) continue;
            return true;
        }
        return false;
    }

    /// <summary>
    /// What the event's page says, as one string (empty when it shows no text). Two neighbouring
    /// events of the same name are one thing only if they say the same: the study's two books on the
    /// upper shelf (map 3, events 24 and 25) are not, and the key is in only one of them.
    /// </summary>
    internal static string Says(TileEventBehaviour ev)
    {
        var t = Trigger(ev);
        if (t?.cutsceneParams.cutsceneGraph?.cutsceneScheme is not { } scheme) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var c in scheme.Commands)
            if (c is ShowTextCommand st && c.page == t.cutsceneParams.page) sb.Append(st.dialogueData.dialogueString).Append('|');
        return sb.ToString();
    }

    /// <summary>Pressing the action button on it, or touching it, does something now.</summary>
    internal static bool Usable(TileEventBehaviour ev)
    {
        var t = Trigger(ev);
        if (t == null || t.triggerType == RPGCutsceneTriggerType.OnUpdate) return false;
        Read(t, out bool any, out _, out _, out _);
        return any;
    }

    /// <param name="any">The page does something.</param>
    /// <param name="leaves">It takes the player to another map.</param>
    /// <param name="tells">It shows text, a choice, or gives an item.</param>
    /// <param name="fog">It changes the darkness overlay, as light switches do.</param>
    private static void Read(RPGCutsceneTrigger? t, out bool any, out bool leaves, out bool tells, out bool fog)
    {
        any = leaves = tells = fog = false;
        if (t == null || t.cutsceneParams.cutsceneGraph == null || t.cutsceneParams.cutsceneGraph.cutsceneScheme == null) return;
        any = t.HasMeaningfulCommandsToExecute();
        if (!any) return;
        int here = MapModel.Map?.mapId ?? -1;
        foreach (var c in t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands)
        {
            if (c == null || c.page != t.cutsceneParams.page) continue;
            if (c is TransferPlayerCommand tp)
            {
                if (tp.transferPlayerData.locationData.locationDesignation != LocationData.LocationDesignation.DirectDesignation
                    || tp.transferPlayerData.map != here) leaves = true;
            }
            else if (c is ShowTextCommand or ShowChoicesCommand or ChangeInventoryCommand) tells = true;
            else if (c is ShowFogCommand) fog = true;
        }
    }

    /// <summary>
    /// Tiles the player can stand on whose event starts by stepping there,
    /// under the game's own rule (PlayerController.TriggerCutscenesForMapPosition
    /// with TOUCH_TRIGGER_TYPES, not adjacent), and whether it leaves the map.
    /// </summary>
    internal static Dictionary<Vector2Int, (TileEventBehaviour ev, bool leaves)> TouchTiles()
    {
        var tiles = new Dictionary<Vector2Int, (TileEventBehaviour, bool)>();
        var map = MapModel.Map;
        if (map == null) return tiles;
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || Page(ev) < 0) continue;
            var t = Trigger(ev);
            if (t == null || (t.triggerType != RPGCutsceneTriggerType.PlayerTouch && t.triggerType != RPGCutsceneTriggerType.EventTouch)) continue;
            Read(t, out bool any, out bool leaves, out _, out _);
            var at = ev.mapTransform.mapPosition;
            if (any && (leaves || !tiles.ContainsKey(at))) tiles[at] = (ev, leaves);
        }
        return tiles;
    }

    /// <summary>
    /// The tiles where the map is really left. Outdoor paths have no door
    /// event: an always-running event compares the variables "player x" and
    /// "player y" with a row or column and transfers the player once it is
    /// crossed (map 38 event 5: y at most 1, while the arrow is drawn on
    /// row 2). Each such rule is returned as a test on a tile. Only a comparison whose own branch takes the player
    /// away counts: map 39 also compares y with 29, but only to start a small scene, and map 38 asks for x only
    /// inside "y at most 1" to tell its two roads apart.
    /// </summary>
    /// <param name="ends">Also the rules that only turn the player back (map 40 at "y at least 30"): nobody walks on
    /// past those either.</param>
    internal static List<System.Func<Vector2Int, bool>> ExitLines(bool ends = false)
    {
        var lines = new List<System.Func<Vector2Int, bool>>();
        var map = MapModel.Map;
        if (map == null) return lines;
        foreach (var ev in map.tileEvents)
        {
            if (ev == null || !ev.enabled || Page(ev) < 0) continue;
            var t = Trigger(ev);
            if (t == null || t.triggerType != RPGCutsceneTriggerType.OnUpdate) continue;
            Read(t, out _, out bool leaves, out _, out _);
            if (!leaves && !ends) continue;
            var commands = t.cutsceneParams.cutsceneGraph.cutsceneScheme.Commands.Where(c => c != null && c.page == t.cutsceneParams.page).ToList();
            for (int i = 0; i < commands.Count; i++)
            {
                if (commands[i] is not ConditionalCommand cond || cond.conditionalData.elements.Count != 1) continue;
                var e = cond.conditionalData.elements[0];
                if (e.elementType != ConditionalDataElement.ElementType.Compare || e.comparisonType != ComparisonType.Number || e.notComparison
                    || e.leftExpression.inputType != ExpressionData.InputType.GameVariable
                    || e.rightExpression.inputType != ExpressionData.InputType.Constant) continue;
                string? v = e.leftExpression.inputGVRef.gameVariable != null ? e.leftExpression.inputGVRef.gameVariable.name : null;
                if (v != "player x" && v != "player y") continue;
                bool isX = v == "player x";
                float n = e.rightExpression.inputNum;
                var op = e.numberComparison;
                int end = Pushes.Skip(commands, i, stopAtElse: true);
                if (!commands.Skip(i + 1).Take(end - i - 1).Any(c => c is TransferPlayerCommand
                    || c is SetMoveRouteCommand m && m.moveRoute.targetEventType == TargetEventType.Player && m.moveRoute.moveRouteData.Any(Pushes.Travels))) continue;
                i = end - 1; // what is asked inside it only tells its cases apart
                lines.Add(p => ComparisonHelper.CompareFloat(isX ? p.x : p.y, n, op));
            }
        }
        return lines;
    }
}
