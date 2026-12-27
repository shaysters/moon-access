using System;
using MoonAccess.Speech;
using MoonAccess.World;
using ScenarioForge;

namespace MoonAccess.Describe;

/// <summary>
/// Tells what a press did when the game itself only shows it: a light going on or off, elevator doors
/// or a gate opening, an office door that stays shut. Without this a press seems to do nothing.
/// These are answers, not descriptions, so the scene descriptions setting does not turn them off.
///
/// Called by SceneNarrator for each command an event starts. SetGameVariableCommand.OnCommandStart runs
/// right after its callback, and in every case below the doors have finished moving by then (the event
/// waits for the move, or for the time it takes, before it sets the variable):
///   light switches  graphic "c_powder", page 0 sets the room's variable (light on), page 1 clears it
///   elevators       main maps 142 to 145 "elev = open"; Minisodes maps 19, 31, 38, 40, a button that
///                   sets a variable starting with "elev"
///   NASA doors      maps 142 and 145 "4F gate open" and "4F gate open 2"
///   floor switches  Minisode 1 map 18 event 9, map 25 event 9, map 27 events 28, 30, 32: stepping on one
///                   moves another event one square, plays a sound and erases the switch
///   office doors    Minisodes map 19 events 4, 6, 18: a page of one sound and a wait
/// </summary>
internal static class Answers
{
    /// <summary>How many answers were given (tests).</summary>
    internal static int Given { get; private set; }

    internal static void On(TileEventBehaviour ev, Command c)
    {
        // On its own: an event that cannot be read here must not cost the scene its description.
        try { Tell(ev, c); }
        catch (Exception ex) { if (_failed++ < 5) Plugin.Log.LogWarning($"[Answers] event {ev.eventId}, {c.GetType().Name}: {ex}"); }
    }

    private static int _failed;

    private static void Tell(TileEventBehaviour ev, Command c)
    {
        string? text = c switch
        {
            EntryCommand => StaysShut(ev, c) ? T("The door stays shut.") : FloorSwitch(ev) ? T("A block moves out of the way.") : null,
            SetGameVariableCommand set => Changed(ev, set),
            _ => null,
        };
        if (text == null) return;
        Given++;
        if (TestMode.On)
            foreach (var x in c.cutsceneScheme.Commands)
                if (x is ShowFogCommand f && x.page == c.page) Plugin.Log.LogInfo($"[Answers] {text} fog: " + string.Join(", ", System.Array.ConvertAll(typeof(ShowFogCommand).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic), a => $"{a.Name}={a.GetValue(f)}")));
        SpeechRouter.News(text);
    }

    private static string? Changed(TileEventBehaviour ev, SetGameVariableCommand set)
    {
        if (set.targetGameVariableRef.gameVariable is not { } v || v.variableType != GameVariableType.Bool
            || set.setMode != SetGameVariableCommand.SetMode.Set || EventInfo.FixedBool(set.expressionData) is not { } to) return null;
        string name = v.name.Trim();
        // Map 11 also notes that its light was used once ("turned on light at orig room").
        if (EventInfo.RawGraphic(ev) == "c_powder") return name.StartsWith("turned on") ? null : to ? T("Light on.") : T("Light off.");
        if (name == "elev = open") return to ? T("The elevator doors open.") : T("The elevator doors close.");
        if (name.StartsWith("4F gate open")) return to ? T("The door opens.") : T("The door closes.");
        if (to && name.StartsWith("elev") && Starts(ev, RPGCutsceneTriggerType.ActionButton)) return T("The elevator doors open.");
        return null;
    }

    // An event whose page just changed has no trigger, and the game's own comparison (EnumerationBase) fails on nothing.
    private static bool Starts(TileEventBehaviour ev, CutsceneTriggerType type) => EventInfo.Trigger(ev) is { triggerType: { } its } && its == type;

    private static bool FloorSwitch(TileEventBehaviour ev) =>
        Starts(ev, RPGCutsceneTriggerType.PlayerTouch)
        && EventInfo.Classify(ev, out _, out var name) && name.StartsWith("Floor switch", StringComparison.Ordinal);

    private static bool StaysShut(TileEventBehaviour ev, Command entry)
    {
        if (!Starts(ev, RPGCutsceneTriggerType.ActionButton)) return false;
        bool sound = false;
        foreach (var c in entry.cutsceneScheme.Commands)
        {
            if (c == null || c.page != entry.page || c is EntryCommand or CommentCommand or WaitCommand) continue;
            if (c is not RPGPlayAudioCommand) return false;
            sound = true;
        }
        return sound && EventInfo.Classify(ev, out _, out var name) && name.EndsWith("door", StringComparison.OrdinalIgnoreCase);
    }
}
