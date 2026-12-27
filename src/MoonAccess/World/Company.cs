using HarmonyLib;
using ScenarioForge;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Someone who strolls about stands still once the guide has brought the player to them, until the
/// player has walked on. A sighted player sees them step away and turns with them; a blind player
/// hears "You are facing it", and by the time Enter is down there is nobody there (the faceless man
/// of map 27, event 33, 2026-12-25).
///
/// The game stops these walks itself while the person talks: MoveRouteManager.Update asks
/// HaltAutonomousMovement every frame (MoveRouteManager.cs:94, 402) and goes on later from the same
/// command. It also skips a route whose lastFrameUpdated is this frame (MoveRouteManager.cs:106), so
/// that is set here. Only a person's own stroll that starts over and over is held: never a route a scene
/// gives them, and never a walk made once, which can carry the story (Lily leaves the room on map 1,
/// event 55, and a switch is set at the end). And only while the player has control.
/// </summary>
internal static class Company
{
    private static TileEventBehaviour? _who;
    private static int _map;
    private static Vector2Int? _from; // where the player stood when they got there; null: still on the way
    private static bool _told;

    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(MoveRouteManager), "HaltAutonomousMovement");
        if (m == null) { Plugin.Log.LogError("[Company] MoveRouteManager.HaltAutonomousMovement not found; people walk on."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(Company), nameof(Halt)));
    }

    /// <summary>The player is one step away, or there (at).</summary>
    internal static void Keep(Scanner.Entry e, Vector2Int? at)
    {
        if (e.Kind != Kind.Person || e.RidesPast || e.Hurts || !ModSettings.PeopleWait) return;
        if (_who != e.Events[0]) _told = false;
        _who = e.Events[0]; _map = MapModel.Map!.mapId; _from = at;
    }

    public static void Halt(MoveRouteManager.MoveRouteState state)
    {
        if (_who == null || state.startedTileEvent != _who || !state.moveRoute.repeatAction || !Stays()) return;
        state.lastFrameUpdated = Time.frameCount;
        if (_told) return;
        _told = true;
        Plugin.Log.LogInfo($"[Company] event {_who.eventId} stands still at {_who.mapTransform.mapPosition}.");
    }

    private static bool Stays()
    {
        bool with = ModSettings.PeopleWait && MapModel.Map?.mapId == _map && (_from == null ? Guide.LeadsTo(_who!) : MapModel.PlayerTile == _from);
        if (with) return MapWatcher.PlayerHasControl();
        if (_told) Plugin.Log.LogInfo($"[Company] event {_who!.eventId} walks on.");
        _who = null;
        return false;
    }
}
