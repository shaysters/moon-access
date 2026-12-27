using System;
using ScenarioForge;
using MoonAccess.Speech;

namespace MoonAccess.Describe;

/// <summary>
/// Says how many memory links have been collected. On screen this is a row of
/// five bars. The game keeps the number in the variable
/// "# of MemCol Bars Received" (common events 31 to 35 add one, common event 39
/// sets it back to 0), and "MemCol active" says whether the row is in use.
/// The value is read each frame: in a test the manager's GameVariableUpdated
/// event did not fire for it.
/// The Minisodes do not have these variables, so nothing is said there.
/// </summary>
internal static class MemoryLinks
{
    private const int Needed = 5;
    private static readonly GameVar Count = new("# of MemCol Bars Received");
    private static readonly GameVar Active = new("MemCol active");
    private static float _last;

    internal static void Tick()
    {
        try
        {
            if (Count.Get() is not { } v) return;
            float before = _last;
            _last = v.numValue;
            if (_last == before) return;
            Plugin.Log.LogInfo($"[MemoryLinks] {before} -> {_last}");
            if (_last == before + 1) SpeechRouter.News(F($"{_last} of {Needed} memory links."));
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[MemoryLinks] {ex.Message}"); }
    }

    /// <summary>"2 of 5 memory links." while they are being collected, else null.</summary>
    internal static string? Now() =>
        Active.Get() is { boolValue: true } && Count.Get() is { } n ? F($"{n.numValue} of {Needed} memory links.") : null;
}
