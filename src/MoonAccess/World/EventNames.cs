namespace MoonAccess.World;

/// <summary>Name for something that blocked a step, or null for "Something in the way."</summary>
internal static class EventNames
{
    internal static string? Describe(TileEventBehaviour ev)
    {
        string? name = null;
        if (EventInfo.Classify(ev, out var kind, out var n) && kind != Kind.Story && n != "Something to examine" && n != "Way out")
            name = n;
        name ??= Catalogue.Object(EventInfo.Graphic(ev));
        if (TestMode.On)
            Plugin.Log.LogInfo($"[EventNames] event id={ev.eventId} name='{ev.gameObject.name}' graphic='{EventInfo.Graphic(ev)}' map={MapModel.Map?.mapId} -> {name ?? "(none)"}");
        return name;
    }
}
