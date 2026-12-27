using System;
using ScenarioForge;
using MoonAccess.Speech;
using UnityEngine;

namespace MoonAccess.Describe;

/// <summary>
/// The time line of the main game: a golden bar with six ages of Johnny, and
/// a pointer at the age the memory is from (picture 48, "time zone bar", and
/// picture 49, "time zone pointer"; common events 8, 9 and 97). The pointer is
/// placed by the variable "time pter: X", which each memory sets: common event
/// 8 shows it beside the screen at X -150, lets it in, and moves it there. So it
/// is read when it has arrived. (Until 2026-12-23 it was read as it was shown,
/// at its waiting place, which said "age 2" in every memory.)
/// </summary>
internal static class TimeLine
{
    // Written from the picture, left to right.
    private static readonly string[] Ages =
    {
        K("a small boy"), K("a youth in a green jacket"), K("a young man"), K("a grown man"), K("a man with grey hair"), K("an old man with white hair"),
    };

    // Measured in the two pictures: where the bar's dividers stand, and the arrow's tip in the pointer's own picture.
    private static readonly float[] Dividers = { 151f, 237f, 320f, 402f, 487f };
    private const float Tip = 26.5f;

    private const int Pointer = 49;
    private static int _age = -1;
    private static float _saidAt = -1000f, _until = -1f;
    private static PictureUI? _ui;
    private static readonly GameVar CanSee = new("Can see time line"), Target = new("time pter: X");

    /// <summary>The pointer was shown, still beside the screen.</summary>
    internal static void OnPointer(PictureUI ui)
    {
        _ui = ui;
        _until = Time.realtimeSinceStartup + 10f;
    }

    internal static void Tick()
    {
        if (_ui == null || Time.realtimeSinceStartup > _until) { _ui = null; return; }
        if (_ui.GetPictureElement(Pointer) is not { } pointer || pointer.image == null || Target.Get() is not { } target) return;
        var p = pointer.image.rectTransform;
        float left = p.anchoredPosition.x - p.pivot.x * p.sizeDelta.x * p.localScale.x;
        if (target.numValue <= 0f || Mathf.Abs(left - target.numValue) > 2f) return;
        _ui = null;
        float tip = left + Tip * p.localScale.x;
        int age = 0;
        while (age < Dividers.Length && tip > Dividers[age]) age++;
        Plugin.Log.LogInfo($"[TimeLine] pointer at {tip}: age {age + 1}.");
        float now = Time.realtimeSinceStartup;
        // Common event 9 shows it again whenever the mouse is at the top of the screen.
        if (age == _age && now - _saidAt < 120f) return;
        _age = age; _saidAt = now;
        SpeechRouter.Aside(Text(age), interrupt: false);
    }

    private static string Text(int age) => F($"Time line of Johnny's life, age {age + 1} of {Ages.Length}: {T(Ages[age])}.");

    /// <summary>For the C key, while the game lets the player see the time line.</summary>
    internal static string? Now() => _age >= 0 && CanSee.Get() is { boolValue: true } ? Text(_age) : null;
}
