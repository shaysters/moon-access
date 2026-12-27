using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;

namespace MoonAccess;

/// <summary>
/// Which key on the player's own keyboard is meant, and what it is called there.
///
/// The Input System's Key is a place on a US keyboard, not a letter: Key.M is where a French
/// keyboard has the comma. A blind player goes by the letter, so the mod's letter keys are looked
/// up by what the keyboard writes (Of), and every key is named by what stands on it (Letter, Sign).
/// Keyboards without Latin letters (Russian, Ukrainian) carry them as well, in the US places.
///
/// The "Keyboard layout" setting. Compact is for keyboards without Page Up, Page Down, Home and
/// End (many laptops): four keys every keyboard has stand in for them, and the full keys keep
/// working too. These go by place, two pairs side by side on every keyboard, whatever is on them:
///   comma          Page Up    the previous item; in a list, the previous one
///   period         Page Down  the next item
///   left bracket   Home       the previous group; in a list, the first line
///   right bracket  End        the next group; in a list, the last line; in a puzzle, skip
/// None of the three games reads them: KeyTest logs every keyboard binding of the game's own
/// InputWrapper actions and checks.
/// </summary>
internal static class KeyLayout
{
    internal static readonly (Key extra, Key standsFor)[] Compact =
    {
        (Key.Comma, Key.PageUp), (Key.Period, Key.PageDown), (Key.LeftBracket, Key.Home), (Key.RightBracket, Key.End),
    };

    private static readonly Key[] Mine = { Key.M, Key.K, Key.C, Key.O, Key.N, Key.G, Key.F };

    // What the games read by place (KeyTest logs it). A letter of the mod never moves onto one of these.
    private static readonly Key[] Games =
    {
        Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.R, Key.T, Key.Y, Key.Z, Key.X, Key.B, Key.L,
    };

    /// <summary>Test only: what the test keyboard writes on its keys, by place.</summary>
    internal static Dictionary<Key, string>? TestSigns;

    private static readonly Dictionary<Key, Key> Places = new();
    private static string? _of;

    /// <summary>What the keyboard writes with the key at this place, in the player's own layout: "m", "ü", ";".</summary>
    private static string On(Keyboard kb, Key place) =>
        TestSigns != null && TestSigns.TryGetValue(place, out var sign) ? sign : (kb[place].displayName ?? "").Trim();

    /// <summary>The place of one of the mod's letters on this keyboard. Other keys are where they always are.</summary>
    internal static Key Of(Keyboard kb, Key key)
    {
        string now = kb.deviceId + "|" + kb.keyboardLayout + "|" + (TestSigns?.Count ?? 0);
        if (now != _of)
        {
            _of = now; Places.Clear();
            foreach (var letter in Mine)
            {
                var place = letter;
                for (var k = Key.Space; k <= Key.Digit0; k++) // every key that writes something
                    if (string.Equals(On(kb, k), letter.ToString(), StringComparison.OrdinalIgnoreCase)) { place = k; break; }
                if (Games.Contains(place) || Compact.Any(c => c.extra == place)) place = letter;
                Places[letter] = place;
            }
            string moved = string.Join(", ", Places.Where(p => p.Key != p.Value).Select(p => $"{p.Key} at {p.Value}"));
            Plugin.Log.LogInfo($"[KeyLayout] keyboard '{kb.keyboardLayout}'{(moved.Length > 0 ? ", " + moved : "")}; compact keys {string.Join(" ", Compact.Select(c => On(kb, c.extra)))}");
        }
        return Places.TryGetValue(key, out var at) ? at : key;
    }

    /// <summary>The key, or the compact key that stands for it, was pressed in this frame.</summary>
    internal static bool Pressed(Keyboard kb, Key key)
    {
        if (kb[Of(kb, key)].wasPressedThisFrame) return true;
        if (!ModSettings.CompactKeys) return false;
        foreach (var (extra, standsFor) in Compact)
            if (standsFor == key && kb[extra].wasPressedThisFrame) return true;
        return false;
    }

    /// <summary>What the player is told to press for one of the full keys.</summary>
    internal static string Name(Key key, string full)
    {
        if (!ModSettings.CompactKeys) return T(full);
        foreach (var (extra, standsFor) in Compact)
            if (standsFor == key) return Sign(extra);
        return T(full);
    }

    /// <summary>What to call one of the mod's letter keys: the Latin letter on it.</summary>
    internal static string Letter(Key key)
    {
        var kb = Keyboard.current;
        return kb == null ? key.ToString() : Latin(On(kb, Of(kb, key)), key);
    }

    /// <summary>A key the game reads by its place, such as W for shooting up: Z on a French keyboard.</summary>
    internal static string At(Key place) => Keyboard.current is { } kb ? Latin(On(kb, place), place) : place.ToString();

    private static string Latin(string sign, Key place) =>
        sign.Length == 1 && char.ToUpperInvariant(sign[0]) is >= 'A' and <= 'Z' and var c ? c.ToString() : place.ToString();

    /// <summary>The name of a compact key. Screen readers often skip a lone sign, so the signs have names.</summary>
    internal static string Sign(Key place)
    {
        string sign = Keyboard.current is { } kb ? On(kb, place) : "";
        return sign switch
        {
            "," => T("comma"),
            "." => T("period"),
            "[" => T("left bracket"),
            "]" => T("right bracket"),
            ";" => T("semicolon"),
            ":" => T("colon"),
            "+" => T("plus"),
            "$" => T("dollar sign"),
            "@" => T("at sign"),
            "^" => T("circumflex accent"),
            "´" => T("acute accent"),
            "`" => T("grave accent"),
            "" => place switch { Key.Comma => T("comma"), Key.Period => T("period"), Key.LeftBracket => T("left bracket"), _ => T("right bracket") },
            _ => sign.ToUpper(System.Globalization.CultureInfo.InvariantCulture),
        };
    }
}
