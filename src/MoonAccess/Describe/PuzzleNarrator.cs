using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MoonAccess.Speech;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MoonAccess.Describe;

/// <summary>
/// Speaks the memento puzzles (main game, maps 96 to 109). A picture is cut
/// into tiles; flipping a row, a column or the diagonal turns each of its tiles
/// over. The puzzle is solved when no tile is covered.
///
/// Everything is read from the game's variables, as its common events use them:
///  - "Empty (401)" to "Empty (425)": five rows A to E of five tiles; two of
///    them carry other names. On = covered (each tile event switches to its
///    second page, the cover, when its variable is on; common event 74 waits
///    until all are off).
///  - "Memento Puzzle": which puzzle, which gives the size (events 60 to 72):
///    1-2 rows C-E, columns 1-3; 3-4 rows B-E, columns 1-3; 5-7 rows B-E,
///    columns 1-4; 8-10 rows A-E, columns 1-4; 11 and up all five.
///  - "Placement": what is chosen (event 60): 1-5 rows A-E, 6 the diagonal from
///    the bottom left tile up to the right, 7-11 columns 1-5.
///  - "Counter Ones", "Counter Tens": moves made.
///  - The first puzzles show a hint; common event 78 does not count Enter for
///    turning tiles while it is up. The first Enter only closes the hint.
/// The arrow keys and Enter are the game's own keys here. K repeats the chosen
/// line, C reads the whole board.
/// </summary>
internal static class PuzzleNarrator
{
    private static readonly GameVar[] Tiles = Enumerable.Range(401, 25).Select(i => new GameVar(
        i == 420 ? "[can'tuse] Initialize hammer time" : i == 421 ? "[can't use] out of time" : $"Empty ({i})")).ToArray();
    private static readonly GameVar Number = new("Memento Puzzle"), Placement = new("Placement"),
        Started = new("[M]Game Start"), Won = new("[M]Victory"), Finished = new("[M~ success don't take input no more]"),
        Flipping = new("[M~] FlippingTiles"), Ones = new("Counter Ones"), Tens = new("Counter Tens"),
        TutorialShowing = new("[M~tut showing in process]"), TutorialUp = new("[M~] don't cnt click - tut atm");

    private static bool _playing;
    private static int _placement, _board;
    private static float _calmSince;
    private static bool _explained, _tutorial;

    private static bool On(GameVar v) => v.Get() is { boolValue: true };
    private static int Num(GameVar v) => v.Get() is { } x ? Mathf.RoundToInt(x.numValue) : 0;

    /// <summary>A puzzle is on screen and takes keys.</summary>
    internal static bool Playing => World.MapModel.Map is { } m && m.mapId >= 96 && m.mapId <= 109
        && On(Started) && !On(Won) && !On(Finished) && Num(Number) > 0;

    // ---- The board ----

    private static int Columns(int puzzle) => puzzle < 5 ? 3 : puzzle < 11 ? 4 : 5;
    private static int FirstRow(int puzzle) => puzzle < 3 ? 2 : puzzle < 8 ? 1 : 0;

    /// <summary>The tiles (0-24) a choice flips, in reading order; empty if it does not exist on this board.</summary>
    internal static List<int> Line(int placement, int puzzle)
    {
        int cols = Columns(puzzle), top = FirstRow(puzzle);
        if (placement is >= 1 and <= 5 && placement - 1 >= top)
            return Enumerable.Range(0, cols).Select(c => (placement - 1) * 5 + c).ToList();
        if (placement == 6)
            return Enumerable.Range(0, 5).Where(i => i < cols && 4 - i >= top).Select(i => (4 - i) * 5 + i).ToList();
        if (placement is >= 7 and <= 11 && placement - 7 < cols)
            return Enumerable.Range(top, 5 - top).Select(r => r * 5 + placement - 7).ToList();
        return new List<int>();
    }

    internal static int Board()
    {
        int b = 0;
        for (int i = 0; i < 25; i++) if (On(Tiles[i])) b |= 1 << i;
        return b;
    }

    /// <summary>Fewest flips that clear the board; each line is worth flipping once at most.</summary>
    internal static List<int> Solve(int board, int puzzle)
    {
        var lines = Enumerable.Range(1, 11).Where(p => Line(p, puzzle).Count > 0).ToArray();
        var masks = lines.Select(p => Line(p, puzzle).Aggregate(0, (m, t) => m | 1 << t)).ToArray();
        List<int>? best = null;
        for (int pick = 0; pick < 1 << masks.Length; pick++)
        {
            int b = board;
            var used = new List<int>();
            for (int i = 0; i < masks.Length; i++) if ((pick & 1 << i) != 0) { b ^= masks[i]; used.Add(lines[i]); }
            if (b == 0 && (best == null || used.Count < best.Count)) best = used;
        }
        return best ?? new List<int>();
    }

    internal static int Placed => Num(Placement);
    internal static int MovesMade => Num(Tens) * 10 + Num(Ones);

    /// <summary>A hint covers the puzzle, and the next Enter closes it.</summary>
    internal static bool HintUp => On(TutorialUp) && !On(TutorialShowing);
    internal static bool HintComing => On(TutorialShowing);

    // ---- Words ----

    private static string Name(int placement, int puzzle) => placement == 6 ? T("Diagonal")
        : placement < 6 ? F($"Row {placement - FirstRow(puzzle)}") : F($"Column {placement - 6}");

    private static string LineText(int placement, int puzzle, int board)
    {
        var line = Line(placement, puzzle);
        return line.Count == 0 ? "" : $"{Name(placement, puzzle)}: {string.Join(", ", line.Select(t => (board & 1 << t) != 0 ? T("covered") : T("clear")))}.";
    }

    private static string Left(int board)
    {
        int n = 0;
        for (int i = 0; i < 25; i++) if ((board & 1 << i) != 0) n++;
        return N(n, $"{n} covered.", $"{n} covered.");
    }

    private static string Moves(int n) => N(n, $"{n} move.", $"{n} moves.");

    private static string Ideal(int board, int puzzle) => Solve(board, puzzle).Count is > 0 and var n ? F($"Ideal, {Moves(n)}") + " " : "";

    internal static string WholeBoard()
    {
        int puzzle = Num(Number), board = Board();
        var parts = new List<string>();
        for (int p = FirstRow(puzzle) + 1; p <= 5; p++) parts.Add(LineText(p, puzzle, board));
        parts.Add(Left(board));
        parts.Add(Moves(MovesMade));
        return string.Join(" ", parts);
    }

    private static string Chosen() => LineText(Num(Placement), Num(Number), Board());

    // ---- The mouse ----

    // Common event 77 sets the chosen line from the mouse pointer again and
    // again, even when the mouse lies still, so a pointer left over the board
    // would undo every arrow key. The game is told the pointer is off the board
    // until the mouse is really moved, and again after the next arrow key.
    private static Vector2Int? _mouseRest;
    private static bool _mouseUsed;

    // The game asks whether an arrow key is held, and again only two of its short waits later (the Placement
    // event), so an ordinary slow tap moved the choice two or three lines. One press is one line here; a key
    // held for longer goes on, slowly enough to hear where it is.
    internal static bool RawArrows;
    private const float FirstRepeat = 0.6f, NextRepeat = 0.4f, ShortTap = 0.2f;
    private static readonly Dictionary<InputWrapperAction, (int From, float Since, bool Down)> _arrows = new();

    /// <summary>After InputWrapper.IsActionPressed (InputWrapper.cs:123), also when a test answers in its place.</summary>
    public static void ArrowPostfix(InputWrapperAction action, bool pressedThisFrame, ref bool __result)
    {
        if (!_playing || RawArrows || pressedThisFrame || action is not (InputWrapperAction.UP or InputWrapperAction.DOWN or InputWrapperAction.LEFT or InputWrapperAction.RIGHT)) return;
        if (!Playing) { _arrows.Clear(); return; }
        float now = Time.realtimeSinceStartup;
        int at = Placed;
        bool known = _arrows.TryGetValue(action, out var press);
        if (__result)
        {
            if (!known || !press.Down) press = (at, now, true);
            else if (at != press.From && now - press.Since > FirstRepeat) press = (at, now - FirstRepeat + NextRepeat, true);
        }
        else if (!known) return;
        else if (now - press.Since > ShortTap) { _arrows.Remove(action); return; }
        else press.Down = false; // a tap shorter than the game's wait still counts
        _arrows[action] = press;
        __result = press.From == at;
    }

    internal static void Attach(Harmony harmony)
    {
        var keys = AccessTools.Method(typeof(InputWrapper), "IsActionPressed", new[] { typeof(InputWrapperAction), typeof(bool) });
        if (keys == null) Plugin.Log.LogError("[Puzzle] InputWrapper.IsActionPressed not found; a slow tap can move the choice two lines.");
        else harmony.Patch(keys, postfix: new HarmonyMethod(typeof(PuzzleNarrator), nameof(ArrowPostfix)) { priority = Priority.Last });
        var m = AccessTools.Method(typeof(RPGMakerUtils), "GetPointerRPGMScreenPosition");
        if (m == null) { Plugin.Log.LogError("[Puzzle] RPGMakerUtils.GetPointerRPGMScreenPosition not found; a mouse over the board can disturb the arrow keys."); return; }
        harmony.Patch(m, postfix: new HarmonyMethod(typeof(PuzzleNarrator), nameof(PointerPostfix)));
    }

    public static void PointerPostfix(ref Vector2Int pointerRPGMScreenPosition)
    {
        if (!_playing) return;
        var at = pointerRPGMScreenPosition;
        _mouseRest ??= at;
        if (!_mouseUsed && Mathf.Max(Mathf.Abs(at.x - _mouseRest.Value.x), Mathf.Abs(at.y - _mouseRest.Value.y)) > 12) _mouseUsed = true;
        if (!_mouseUsed) pointerRPGMScreenPosition = new Vector2Int(-1000, -1000);
    }

    private static void ForgetMouse() { _mouseUsed = false; _mouseRest = null; }

    // ---- Every frame ----

    internal static void Tick()
    {
        try
        {
            if (!Playing)
            {
                if (_playing) { _playing = false; if (On(Won) || On(Finished)) SpeechRouter.Speak(T("Puzzle solved.")); }
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (!_playing || InputWrapper.GetMovementVectorInt() != Vector2Int.zero) ForgetMouse();
            int board = Board(), placement = Num(Placement);
            if (!_playing)
            {
                _playing = true; _tutorial = false;
                _board = board; _placement = placement; _calmSince = -1f;
                int puzzle = Num(Number), rows = 5 - FirstRow(puzzle);
                string how = _explained ? "" : " " + T("Every tile must be clear to show the picture. Choose a row, a column or the diagonal with <arrows>, and press <Enter> to turn all its tiles over. The diagonal goes from the bottom left tile up to the right. <C> reads the whole board.") + " " + Help();
                _explained = true;
                SpeechRouter.Speak($"{F($"Memento puzzle, {rows} rows of {Columns(puzzle)} tiles.")}{how} {Ideal(board, puzzle)}{WholeBoard()} {Chosen()}", interrupt: false);
                return;
            }
            if (HintUp != _tutorial)
            {
                _tutorial = !_tutorial;
                if (_tutorial) SpeechRouter.Speak(T("Press <Enter> to close the hint."), interrupt: false);
                else SpeechRouter.Speak($"{T("Hint closed.")} {Chosen()}");
            }
            // Tiles turn one after another: wait until they rest, then say the result once.
            if (board != _board) { _board = board; _calmSince = now; }
            else if (_calmSince >= 0f && now - _calmSince > 0.5f && !On(Flipping))
            {
                _calmSince = -1f;
                _placement = placement;
                // Before the first move it is the game that lays out the board.
                SpeechRouter.Speak(MovesMade == 0 ? $"{Ideal(board, Num(Number))}{WholeBoard()} {Chosen()}" : $"{Chosen()} {Left(board)} {Moves(MovesMade)}");
            }
            else if (placement != _placement && placement > 0)
            {
                _placement = placement;
                string line = Chosen();
                if (line.Length > 0) SpeechRouter.Speak(line);
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Puzzle] {ex}"); }
    }

    internal static void OnKey(Key key)
    {
        CutCheck.Key();
        if (key != Key.End) _skipAsked = -100f;
        if (key == Key.C) SpeechRouter.Speak(WholeBoard());
        else if (key == Key.K) SpeechRouter.Speak(Chosen());
        else if (key == Key.N) SpeechRouter.Speak(Hint());
        else if (key == Key.End) Skip();
    }

    // ---- Help ----

    private static bool Resting => !On(Flipping) && _calmSince < 0f;

    // Both kinds of help are off until the player switches them on in the mod settings.
    private static string Help() =>
        (ModSettings.PuzzleHints ? T("<N> tells you a line to turn. ") : "") + (ModSettings.PuzzleSkip ? T("<End>, twice, skips the puzzle. ") : "")
        + (ModSettings.PuzzleHints || ModSettings.PuzzleSkip ? "" : T("Hints and skipping can be switched on in the mod settings, <M>."));

    private static string Hint()
    {
        if (!ModSettings.PuzzleHints) return T("Puzzle hints are off. The mod settings, <M>, switch them on.");
        if (HintUp || HintComing) return T("Press <Enter> to close the hint first.");
        if (!Resting) return T("Wait until the tiles rest.");
        var plan = Solve(Board(), Num(Number));
        if (plan.Count == 0) return Chosen();
        int at = plan[0], first = FirstRow(Num(Number));
        return (at == 6 ? T("Turn over the diagonal.") : at < 6 ? F($"Turn over row {at - first}.") : F($"Turn over column {at - 6}.")) + " " + (plan.Count == 1 ? T("That solves it.") : F($"After that, {Moves(plan.Count - 1)}"));
    }

    private static float _skipAsked = -100f;

    /// <summary>
    /// End, twice, solves the puzzle the way the game itself sees it: common event
    /// 74 waits until no tile is covered, then runs the ending. The count of moves
    /// is set to 99 first, because the "Move Minimum" events give the achievements
    /// for perfect play from it, and a skipped puzzle has not earned those. The
    /// count for the whole game is left alone.
    /// </summary>
    private static void Skip()
    {
        if (!ModSettings.PuzzleSkip) { SpeechRouter.Speak(T("Skipping puzzles is off. The mod settings, <M>, switch it on.")); return; }
        // While a hint is up the game remembers that Enter is not for tiles, and
        // would still do so in the next puzzle.
        if (HintUp || HintComing) { SpeechRouter.Speak(T("Press <Enter> to close the hint first.")); return; }
        if (!Resting) { SpeechRouter.Speak(T("Wait until the tiles rest.")); return; }
        float now = Time.realtimeSinceStartup;
        if (now - _skipAsked > 8f) { _skipAsked = now; SpeechRouter.Speak(T("Skip this puzzle? <press End> again to skip it.")); return; }
        _skipAsked = -100f;
        Tens.Get()?.SetNumValue(9f); Ones.Get()?.SetNumValue(9f);
        foreach (var t in Tiles) t.Get()?.SetBoolValue(false);
        _board = 0; _calmSince = -1f;
        Plugin.Log.LogInfo($"[Puzzle] puzzle {Num(Number)} skipped.");
        SpeechRouter.Speak(T("Skipped."));
    }
}
