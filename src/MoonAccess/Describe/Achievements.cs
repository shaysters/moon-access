using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MoonAccess.Speech;
using ScenarioForge;

namespace MoonAccess.Describe;

/// <summary>
/// Says when an achievement is unlocked, and gives the list for the settings.
///
/// Every achievement goes through SteamworksWrapper.UnlockAchievement (called
/// by AchievementsWrapper.UnlockAchievement, which AchievementCommand calls).
/// It answers true only when the achievement was not unlocked before and Steam
/// took it. The game itself holds no names or descriptions, only Steam's ids
/// (Achievement.api_id), so both are asked from Steam, in Steam's language.
/// Without Steam there are none, and nothing is said. The main game holds twelve
/// ids, but Steam knows only one of them, ACH_DEBUG_MOON (seen 2026-12-21); the
/// others unlock nothing there and are left out.
///
/// Reads only: nothing here unlocks or clears anything.
/// </summary>
internal static class Achievements
{
    internal static void Attach(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(SteamworksWrapper), "UnlockAchievement");
        if (m == null) { Plugin.Log.LogError("[Achievements] SteamworksWrapper.UnlockAchievement not found; new achievements stay silent."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(Achievements), nameof(Unlocked)));
    }

    public static void Unlocked(string achievement_apiID, bool __result) { if (__result) Say(achievement_apiID); }

    internal static void Say(string id)
    {
        try
        {
            var (name, about, _, _) = Ask(id);
            SpeechRouter.News(name.Length == 0 ? T("Achievement unlocked.") : F($"Achievement unlocked: {Sentence(name)} {Sentence(about)}").TrimEnd());
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Achievements] {id}: {ex.Message}"); }
    }

    /// <summary>One line for each achievement of this game: the unlocked ones first. Empty without Steam.</summary>
    internal static List<string> List(out int unlocked)
    {
        var have = new List<string>();
        var others = new List<string>();
        try
        {
            foreach (var a in GameManagementBehaviour<AchievementsWrapper>.Instance.Achievements.Achievements)
            {
                if (a == null || string.IsNullOrEmpty(a.api_id)) continue;
                var (name, about, hidden, done) = Ask(a.api_id);
                if (name.Length == 0) continue;
                if (done) have.Add(F($"{Sentence(name)} Unlocked. {Sentence(about)}").TrimEnd());
                // Steam keeps what a hidden achievement is for to itself until it is unlocked.
                else others.Add(F($"{Sentence(name)} Locked. {(hidden ? T("Steam hides what it is for until you unlock it.") : Sentence(about))}").TrimEnd());
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Achievements] list: {ex.Message}"); }
        unlocked = have.Count;
        have.AddRange(others);
        return have;
    }

    private static string Sentence(string s) => s.Length == 0 || Ends(s) ? s : s + ".";

    internal static bool OnSteam { get { try { return SteamManager.Initialized; } catch (Exception) { return false; } } }

    // Kept apart, so that a version of the game without Steam's library fails here only.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string name, string about, bool hidden, bool done) Ask(string id)
    {
        if (!SteamManager.Initialized) return ("", "", false, false);
        Steamworks.SteamUserStats.GetAchievement(id, out bool done);
        string Get(string what) => (Steamworks.SteamUserStats.GetAchievementDisplayAttribute(id, what) ?? "").Trim(' ', '"');
        return (Get("name"), Get("desc"), Get("hidden") == "1", done);
    }
}
