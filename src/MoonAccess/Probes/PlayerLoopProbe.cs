using System;
using System.Text;
using HarmonyLib;
using UnityEngine.LowLevel;

namespace MoonAccess.Probes;

/// <summary>
/// Phase 1 probe — V7. The PlayerLoop DUMP is retained (it's pure
/// read-only evidence), but the V6 injection that called
/// SetPlayerLoop has been removed because (a) it produced no ticks
/// despite the loop appearing intact and (b) modifying the live
/// PlayerLoop carries a real risk of breaking subsystems the game
/// depends on.
///
/// V7 instead uses Harmony to patch
/// <c>UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop</c> so we see
/// every time the game replaces the loop after we observe it.
/// Combined with the V6 dump that proved the loop was vanilla at
/// plugin load time, this will tell us if the game installs a
/// custom loop later in startup (the leading hypothesis for why our
/// MonoBehaviour Updates don't fire while the game's own do).
/// </summary>
internal static class PlayerLoopProbe
{
    internal static void Attach(Harmony harmony)
    {
        // Read-only dump of the current loop at plugin load.
        DumpLoop(PlayerLoop.GetCurrentPlayerLoop(), "initial");

        // Monitor SetPlayerLoop calls so we catch any game-side
        // replacement.
        try
        {
            var setPlayerLoop = AccessTools.Method(
                typeof(PlayerLoop), nameof(PlayerLoop.SetPlayerLoop));
            harmony.Patch(setPlayerLoop,
                postfix: new HarmonyMethod(
                    typeof(PlayerLoopProbe), nameof(OnSetPlayerLoop)));
            Plugin.Log.LogInfo(
                "[PlayerLoopProbe] Harmony-patched PlayerLoop.SetPlayerLoop.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError(
                $"[PlayerLoopProbe] failed to patch SetPlayerLoop: {ex.Message}");
        }
    }

    private static int _setCount;

    /// <summary>
    /// Postfix on PlayerLoop.SetPlayerLoop. Fires every time anyone
    /// installs a new player loop. Dumps the new loop so we can see
    /// what changed.
    /// </summary>
    public static void OnSetPlayerLoop(PlayerLoopSystem loop)
    {
        _setCount++;
        Plugin.Log.LogInfo(
            $"[PlayerLoopProbe] SetPlayerLoop called (#{_setCount}).");
        DumpLoop(loop, $"after SetPlayerLoop #{_setCount}");
    }

    private static void DumpLoop(PlayerLoopSystem root, string label)
    {
        var sb = new StringBuilder();
        sb.Append("[PlayerLoopProbe] PlayerLoop dump (").Append(label).Append("):\n");
        DumpRecursive(root, 0, sb);
        Plugin.Log.LogInfo(sb.ToString());
    }

    private static void DumpRecursive(PlayerLoopSystem node, int depth, StringBuilder sb)
    {
        var typeName = node.type?.FullName ?? "(root)";
        var hasDelegate = node.updateDelegate != null ? " [updateDelegate]" : "";
        for (int i = 0; i < depth; i++) sb.Append("  ");
        sb.Append("- ").Append(typeName).Append(hasDelegate).Append('\n');

        if (node.subSystemList != null)
            foreach (var sub in node.subSystemList)
                DumpRecursive(sub, depth + 1, sb);
    }
}
