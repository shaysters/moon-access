using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;

namespace MoonAccess;

/// <summary>
/// The mod's keys on a controller. Optional: everything works from the
/// keyboard alone. The games play with a controller by themselves (left stick
/// or D-pad, bottom button or either bumper, right button, Start), so only what the mod
/// adds is here, on buttons no event of the three games uses (all bindings and all
/// ButtonBeingPressed conditions, MapDump):
///   right stick right, left   Page Down, Page Up
///   right stick down, up      End, Home
///   right trigger             F (where the right stick shoots, map 129: Page Down until the guide is on)
///   left button (X)           G
///   top button (Y)            K
///   right stick pressed in    C
///   left trigger              N
///   Select                    M
/// On the typing screen: up and down pick a letter, right adds it, left or the right button
/// deletes the last one, the bottom button finishes (MenuNarrator.PadTyping).
/// While the settings are open, D-pad or left stick, the bottom button and the right one
/// work as arrows, Enter and Escape.
/// </summary>
internal static class Pad
{
    /// <summary>The player used the controller last, so keys are called by its names.</summary>
    internal static bool InUse { get; private set; }

    private static Key? _key;         // pressed this frame
    private static readonly System.Collections.Generic.Dictionary<int, (bool stick, bool arrow)> _pushed = new(); // sticks already reported, for each controller
    private static Gamepad? _last;       // the one in the player's hands
    private static int _frame = -1;

    private static bool StickShoots => MapModelId == 129 && !Application.productName.Contains("Minisode");
    private static int MapModelId => World.MapModel.Map is { } m ? m.mapId : -1;

    internal static string Seen = ""; // test mode only

    /// <summary>The mod key a controller button stands for, if one was pressed in this frame.</summary>
    internal static Key? Pressed()
    {
        if (_frame != Time.frameCount) { _frame = Time.frameCount; _key = Read(); if (_key != null && TestMode.On) Seen += _key + " "; }
        return _key;
    }

    /// <summary>A button that closes the settings is still down (the right button, Select).</summary>
    internal static bool ClosingHeld
    {
        get
        {
            foreach (var p in Gamepad.all) if (p.buttonEast.isPressed || p.selectButton.isPressed) return true;
            return false;
        }
    }

    // Pressed in this frame, not merely down: a button or stick that never comes to rest must not count as playing on.
    private static bool Fresh(Gamepad p) => p.buttonSouth.wasPressedThisFrame || p.buttonEast.wasPressedThisFrame || p.buttonWest.wasPressedThisFrame || p.buttonNorth.wasPressedThisFrame
        || p.selectButton.wasPressedThisFrame || p.startButton.wasPressedThisFrame || p.leftShoulder.wasPressedThisFrame || p.rightShoulder.wasPressedThisFrame
        || p.leftTrigger.wasPressedThisFrame || p.rightTrigger.wasPressedThisFrame || p.rightStickButton.wasPressedThisFrame;

    private static Key? Read()
    {
        if (Keyboard.current is { } kb && kb.anyKey.wasPressedThisFrame) InUse = false;
        // Every controller counts, as in the game: a PC can have more than one,
        // and Gamepad.current is only the one that sent something last.
        Key? key = null;
        foreach (var p in Gamepad.all) { var k = Read(p); key ??= k; }
        return key;
    }

    private static Key? Read(Gamepad p)
    {
        _pushed.TryGetValue(p.deviceId, out var was);
        bool _stick = was.stick, _arrow = was.arrow;
        Key? stick = Push(p.rightStick.ReadValue(), ref _stick, Key.PageDown, Key.PageUp, Key.End, Key.Home);
        Vector2 walk = p.dpad.ReadValue();
        if (walk == Vector2.zero) walk = p.leftStick.ReadValue();
        Key? arrow = Push(walk, ref _arrow, Key.RightArrow, Key.LeftArrow, Key.DownArrow, Key.UpArrow);
        _pushed[p.deviceId] = (_stick, _arrow);
        if (_stick && !was.stick || _arrow && !was.arrow || Fresh(p))
        { InUse = true; _last = p; }
        // Typing an answer (map 51, the Animorphs question): Steam's own controller keyboard is drawn
        // on screen only, so the mod picks letters (MenuNarrator.PadTyping).
        if (Describe.MenuNarrator.Typing)
            return p.buttonSouth.wasPressedThisFrame ? Key.Enter : p.buttonEast.wasPressedThisFrame ? Key.Backspace : arrow;
        if (p.selectButton.wasPressedThisFrame) return Key.M;
        if (ModSettings.Open)
            return p.buttonSouth.wasPressedThisFrame ? Key.Enter : p.buttonEast.wasPressedThisFrame ? Key.Escape : p.buttonNorth.wasPressedThisFrame ? Key.K : arrow;
        // Holding the left stick in belongs to the developers' own shortcuts (DEBUG_…, FAST_FORWARD).
        if (p.leftStickButton.isPressed) return null;
        if (p.buttonNorth.wasPressedThisFrame) return Key.K;
        if (p.buttonWest.wasPressedThisFrame && !p.rightStickButton.isPressed) return Key.G;
        if (p.rightStickButton.wasPressedThisFrame) return Key.C;
        if (p.leftTrigger.wasPressedThisFrame) return Key.N;
        if (p.rightTrigger.wasPressedThisFrame) return StickShoots && !World.Guide.On ? Key.PageDown : Key.F;
        return StickShoots ? null : stick;
    }

    private static Key? Push(Vector2 v, ref bool pushed, Key right, Key left, Key down, Key up)
    {
        if (v.magnitude < 0.35f) { pushed = false; return null; }
        if (pushed || v.magnitude < 0.6f) return null;
        pushed = true;
        return Mathf.Abs(v.x) >= Mathf.Abs(v.y) ? (v.x > 0f ? right : left) : v.y < 0f ? down : up;
    }

    // ---- Names ----

    private enum Make { Xbox, PlayStation, Switch }

    private static Make Of(Gamepad? p) => p is DualShockGamepad ? Make.PlayStation
        : p != null && p.GetType().Name.IndexOf("Switch", StringComparison.OrdinalIgnoreCase) >= 0 ? Make.Switch : Make.Xbox;

    private static string Button(string xbox, string playStation, string nintendo) =>
        Of(_last) switch { Make.PlayStation => playStation, Make.Switch => nintendo, _ => xbox };

    private static string South => Button("A", T("Cross"), "B");
    private static string West => Button("X", T("Square"), "Y");
    private static string East => Button("B", T("Circle"), "A");
    private static string Select => SelectOf(_last);

    internal static string SelectOf(Gamepad? p) => Of(p) switch
    {
        Make.PlayStation => p!.GetType().Name.Contains("DualSense") ? T("Create") : T("Share"),
        Make.Switch => T("Minus"),
        _ => T("Select"),
    };

    /// <summary>
    /// Texts name a key as &lt;Enter&gt;; the player hears the key, or the
    /// button while a controller is in use.
    /// </summary>
    internal static string Words(string text)
    {
        if (text.IndexOf('<') < 0) return text;
        bool pad = InUse;
        return text
            .Replace("<Enter>", pad ? South : T("Enter"))
            .Replace("<Space>", pad ? South : T("Space"))
            .Replace("<Escape>", pad ? East : T("Escape"))
            .Replace("<Menu>", pad ? T("Start") : T("Escape"))
            .Replace("<arrows>", pad ? T("the left stick or the D-pad") : T("the arrow keys"))
            .Replace("<shoot>", pad ? T("Push the right stick") : F($"Press {KeyLayout.At(Key.W)}, {KeyLayout.At(Key.A)}, {KeyLayout.At(Key.S)} and {KeyLayout.At(Key.D)} on the keyboard"))
            .Replace("<M>", pad ? Select : KeyLayout.Letter(Key.M))
            .Replace("<F>", pad ? T("The right trigger") : KeyLayout.Letter(Key.F))
            .Replace("<press F>", pad ? T("Pull the right trigger") : F($"Press {KeyLayout.Letter(Key.F)}"))
            .Replace("<press G>", pad ? F($"Press {West}") : F($"Press {KeyLayout.Letter(Key.G)}"))
            .Replace("<N>", pad ? T("The left trigger") : KeyLayout.Letter(Key.N))
            .Replace("<C>", pad ? T("Pressing the right stick in") : KeyLayout.Letter(Key.C))
            .Replace("<previous>", KeyLayout.Sign(Key.Comma)).Replace("<next>", KeyLayout.Sign(Key.Period))
            .Replace("<first>", KeyLayout.Sign(Key.LeftBracket)).Replace("<last>", KeyLayout.Sign(Key.RightBracket))
            .Replace("<End>", pad ? T("The right stick pushed down") : Capital(KeyLayout.Name(Key.End, K("End"))))
            .Replace("<press End>", pad ? T("Push the right stick down") : F($"Press {KeyLayout.Name(Key.End, K("End"))}"))
            .Replace("<press PageDown>", pad ? T("Push the right stick to the right") : F($"Press {KeyLayout.Name(Key.PageDown, K("Page Down"))}"));
    }

}
