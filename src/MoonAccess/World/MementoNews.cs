using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.World;

/// <summary>
/// Minisode 1, Neil's arcade game: says when a memento appears, is picked up
/// and is delivered. The game shows that with pictures and sounds only.
/// The squares' own events set the switches read here ("local memento: 1
/// given", "memento delivered"); picking up sets "got local memento" (common
/// event 43). In every level the memento is event 1 or a neighbour of the
/// player's square, so its place is read from the event itself.
/// </summary>
internal static class MementoNews
{
    private static readonly GameVar Given = new("local memento: 1 given"), Got = new("got local memento"), Delivered = new("memento delivered");
    private static bool _given, _got, _delivered;
    private static int _map = -1;
    private static string _name = K("Memento");

    // Main game memories: the barrier round a memento breaks once every collected link has hit it (common
    // events 100-103 raise "barrier state"; the barrier's last page, state 6, has a custom move route that
    // sets this switch a few seconds later). The game shows it with the ring vanishing and a sound only.
    private static readonly GameVar Broken = new("barrier broken (reset every new mem)");
    private static bool _broken;
    private static int _brokenMap = -1;

    private static void BarrierTick()
    {
        if (MapModel.Map is not { } map || Broken.Get() is not { } v) { _brokenMap = -1; return; }
        bool now = v.boolValue;
        if (map.mapId == _brokenMap && now && !_broken) { Plugin.Log.LogInfo("[MementoNews] barrier"); SpeechRouter.News(T("The barrier around the memento breaks.")); }
        _broken = now; _brokenMap = map.mapId;
    }

    internal static void Tick()
    {
        BarrierTick();
        MementoRow.Tick();
        if (!Dangers.Arcade || MapModel.Map is not { } map) { _map = -1; return; }
        bool given = On(Given), got = On(Got), delivered = On(Delivered);
        if (map.mapId != _map) { _map = map.mapId; _name = K("Memento"); }
        else
        {
            if (given && !_given && Find() is { } ev && MapModel.PlayerTile is { } me)
            {
                if (EventInfo.Classify(ev, out _, out var name)) _name = name;
                var at = ev.mapTransform.mapPosition;
                Say(at == me ? F($"{T(_name)} appeared, right here.") : F($"{T(_name)} appeared, {Scanner.Offset(me, at)}."));
            }
            if (got && !_got) Say(F($"{T(_name)} picked up. Now take it to the square where a memento is delivered."));
            if (delivered && !_delivered) Say(F($"{T(_name)} delivered."));
        }
        _given = given; _got = got; _delivered = delivered;
    }

    private static bool On(GameVar v) => v.Get() is { boolValue: true };

    /// <summary>The memento itself: its own page plays common event 43, "get memento".</summary>
    private static TileEventBehaviour? Find()
    {
        foreach (var ev in MapModel.Map!.tileEvents)
        {
            if (ev == null || !ev.enabled || EventInfo.Trigger(ev) is not { } t) continue;
            foreach (var c in t.cutsceneParams.cutsceneGraph?.cutsceneScheme?.Commands ?? System.Linq.Enumerable.Empty<ScenarioForge.Command>())
                if (c is CallCommonEventCommand { callByVariable: false, commonEventIndex: 43 } && c.page == t.cutsceneParams.page) return ev;
        }
        return null;
    }

    private static void Say(string text)
    {
        Plugin.Log.LogInfo($"[MementoNews] {text}");
        SpeechRouter.Speak(text);
        Dangers.LetSpeak(text, text, later: true);
    }
}
