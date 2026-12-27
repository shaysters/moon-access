using System;
using System.Threading;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess;

/// <summary>
/// Says once per start that a newer version of the mod is out (NewestVersion), at a quiet moment: on the main menu once it
/// has been read, or, as the Minisodes start without one, once the player can walk. Setting "Announce updates".
/// </summary>
internal static class Updates
{
    private const float Quiet = 1.5f;
    private static volatile string? _latest;
    private static volatile string? _error;
    private static string? _newer;
    private static bool _done;
    private static float _calmSince = -1f;

    internal static void Start()
    {
        // A test must not depend on the network, except the one for this.
        string? url = TestMode.On ? Environment.GetEnvironmentVariable("MOONACCESS_UPDATE_URL") : NewestVersion.Url;
        if (string.IsNullOrEmpty(url) || !ModSettings.Updates) { _done = true; return; }
        new Thread(() =>
        {
            try { _latest = NewestVersion.Ask(url!, out var error); if (_latest == null) _error = error; }
            catch (Exception ex) { _error = ex.Message; }
        }) { IsBackground = true, Name = "MoonAccess updates" }.Start();
    }

    internal static void Tick()
    {
        if (_done) return;
        if (_newer == null)
        {
            if (_error != null) { Plugin.Log.LogInfo($"[Updates] not checked: {_error}"); _done = true; return; }
            if (_latest == null) return;
            Plugin.Log.LogInfo($"[Updates] installed {Plugin.PluginVersion}, newest {_latest}.");
            if (!Newer(_latest, Plugin.PluginVersion)) { _done = true; return; }
            _newer = _latest;
        }
        var now = Time.realtimeSinceStartup;
        bool calm = !ModSettings.Busy && !Describe.MenuNarrator.Showing && !Describe.DialogueNarrator.Showing && now > SpeechRouter.BusyUntil
            && (Patches.MainMenuReadyPatch.OnTitle || (World.MapWatcher.PlayerHasControl() && !World.Dangers.Action));
        if (!calm) { _calmSince = -1f; return; }
        if (_calmSince < 0f) _calmSince = now;
        if (now - _calmSince < Quiet) return;
        _done = true;
        if (ModSettings.Updates) SpeechRouter.News(F($"Moon Access {_newer} is available. Run the installer again to update."));
    }

    internal static bool Newer(string one, string than) => Version.TryParse(one, out var a) && Version.TryParse(than, out var b) && a > b;
}
