using MoonAccess.Speech;

namespace MoonAccess.Describe;

/// <summary>
/// Speaks the start-up screens, which show no text, so a blind player is
/// not left in silence while the game starts.
///
/// Evidence (Tracking/RuntimeEvidence.md V21, main game):
///   SFStartupLoad  0.3–3.0 s   white gear loading icon (sprite SF_Gear)
///   SFLogo         3.0–9.5 s   Serenity Forge animated logo
///                              (ScenarioForge.SFLogoController)
///   Map010 → Map009 at ~10.5 s; title pictures are described by
///   PictureDescriber when the game shows them.
/// Minisode 1 and 2 go from SFStartupLoad straight to their first map.
/// </summary>
internal static class StartupAnnouncer
{
    private static bool _loadingSaid;

    /// <summary>The first line has been said.</summary>
    internal static bool Said => _loadingSaid;

    /// <summary>Called by TickProbe whenever the active scene changes.</summary>
    internal static void OnSceneEntered(string scene)
    {
        switch (scene)
        {
            case "SFStartupLoad":
                if (_loadingSaid) return;
                _loadingSaid = true;
                SpeechRouter.Speak(T("Moon Access is running. The game is loading."));
                break;
            case "SFLogo":
                SpeechRouter.Speak(
                    T("Serenity Forge logo: the word Serenity in green, with a small sprout growing from the letter i, above the word FORGE in bold white capitals, its letter O shaped like a gear."),
                    interrupt: false);
                break;
        }
    }
}
