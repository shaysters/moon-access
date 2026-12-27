using HarmonyLib;

// The mod is tested by a player of its own that is not part of the release. Where the mod asks for it, this answers instead.
namespace MoonAccess
{
#if !SMOKE
    internal static class TestMode
    {
        internal static readonly bool On = false, Speak = false;
        internal static void KeepOffSaves(Harmony harmony) { }
        internal static void KeepOffDevices() { }
        internal static void Apply() { }
    }
#endif

    internal static class VirtualInput { internal static void Attach(Harmony harmony) { } }

    internal static class TestDriver
    {
        internal static void OnMainMenuReady() { }
        internal static void Tick() { }
    }
}

namespace MoonAccess.Speech
{
    internal static class CutCheck
    {
        internal static void Key() { }
        internal static void Spoken(string text, bool interrupt) { }
    }
}

namespace MoonAccess.Probes
{
    internal static class VisualProbe { internal static void Tick() { } }
}

namespace MoonAccess.World
{
    internal static class SceneLog
    {
        internal static readonly bool On = false;
        internal static void Said(string text) { }
        internal static void Command(ScenarioForge.CutsceneParser parser, object ev, int number, object command, bool own) { }
        internal static void Tick() { }
    }

    internal static class EdgeTest
    {
        internal static readonly bool Running = false;
        internal static void Attach(Harmony harmony) { }
        internal static void Tick() { }
    }

    internal static class MapSweep
    {
        internal static readonly bool Running = false;
        internal static void Attach(Harmony harmony) { }
    }

    internal static class BumpTest { internal static readonly bool Running = false; }
    internal static class RouteTest { internal static void Attach(Harmony harmony) { } }
    internal static class PuzzleTest { internal static void Attach(Harmony harmony) { } }
    internal static class BugTest { internal static void OnTitle() { } }
    internal static class StoryTest { internal static void OnTitle() { } }
}
