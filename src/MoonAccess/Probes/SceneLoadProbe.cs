using UnityEngine;
using UnityEngine.SceneManagement;

namespace MoonAccess.Probes;

/// <summary>
/// Phase 1 probe — V6. The PlayerLoopProbe is now the primary tick
/// mechanism. This class still owns the event-subscription wiring and
/// the one-shot root-object dump, but no longer runs its own Update.
///
/// PlayerLoopProbe calls <see cref="OnTickReportActiveScene"/> when it
/// observes a loaded scene with a non-empty name, and this class
/// handles the "first scene seen" dump.
/// </summary>
internal static class SceneLoadProbe
{
    private static bool _eventsSubscribed;
    private static bool _loggedRoots;
    private static string _lastReportedScene = "<none>";

    internal static void Attach()
    {
        if (_eventsSubscribed) return;
        SceneManager.sceneLoaded        += OnSceneLoaded;
        SceneManager.sceneUnloaded      += OnSceneUnloaded;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        _eventsSubscribed = true;
        Plugin.Log.LogInfo("[SceneLoadProbe] event subscriptions attached.");

        try
        {
            var active = SceneManager.GetActiveScene();
            Plugin.Log.LogInfo(
                $"[SceneLoadProbe] startup active scene: name='{active.name}', " +
                $"buildIndex={active.buildIndex}, path='{active.path}', " +
                $"isLoaded={active.isLoaded}");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogError($"[SceneLoadProbe] startup GetActiveScene threw: {ex}");
        }
    }

    internal static void Detach()
    {
        if (!_eventsSubscribed) return;
        SceneManager.sceneLoaded        -= OnSceneLoaded;
        SceneManager.sceneUnloaded      -= OnSceneUnloaded;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        _eventsSubscribed = false;
    }

    /// <summary>
    /// Called from <see cref="PlayerLoopProbe.OnTick"/> when a loaded,
    /// named scene is observed. Logs whenever the scene changes and
    /// dumps root GameObjects once on the first real scene.
    /// </summary>
    internal static void OnTickReportActiveScene(Scene s)
    {
        if (s.name == _lastReportedScene) return;
        Plugin.Log.LogInfo(
            $"[SceneLoadProbe] active scene now '{s.name}' " +
            $"(was '{_lastReportedScene}', idx={s.buildIndex})");
        _lastReportedScene = s.name;

        if (!_loggedRoots) { _loggedRoots = true; DumpRoots(s); }
    }

    private static void DumpRoots(Scene s)
    {
        try
        {
            var roots = s.GetRootGameObjects();
            Plugin.Log.LogInfo(
                $"[SceneLoadProbe] scene '{s.name}' root objects ({roots.Length}):");
            for (int i = 0; i < roots.Length; i++)
            {
                var go = roots[i];
                Plugin.Log.LogInfo(
                    $"[SceneLoadProbe]   [{i}] '{go.name}' " +
                    $"(active={go.activeSelf}, children={go.transform.childCount})");
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[SceneLoadProbe] root dump failed: {ex.Message}");
        }
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Plugin.Log.LogInfo(
            $"[SceneLoadProbe] sceneLoaded (event): name='{scene.name}', " +
            $"buildIndex={scene.buildIndex}, mode={mode}");
    }

    private static void OnSceneUnloaded(Scene scene)
    {
        Plugin.Log.LogInfo(
            $"[SceneLoadProbe] sceneUnloaded (event): name='{scene.name}', " +
            $"buildIndex={scene.buildIndex}");
    }

    private static void OnActiveSceneChanged(Scene from, Scene to)
    {
        Plugin.Log.LogInfo(
            $"[SceneLoadProbe] activeSceneChanged (event): " +
            $"from='{from.name}'(idx={from.buildIndex}) → " +
            $"to='{to.name}'(idx={to.buildIndex})");
    }
}
