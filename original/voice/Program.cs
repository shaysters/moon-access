using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>
/// The voice of the mod for the 2011 games. Their engines (mkxp, and the RPG Maker XP runtime) cannot both
/// load a speech library, so the game starts this small program and sends it lines of UTF-8 text:
///   !text   speak now, cutting off what is being said
///   +text   speak after it
///   .       stop speaking
/// It speaks through Prism (prism.dll beside it), so with the running screen reader, or a Windows voice if
/// there is none. It ends when the game closes its end, or with -parent when the game itself is gone: a
/// program started by Ruby's IO.popen inherits the writing end too, so it never sees the end of its input.
///   MoonAccessVoice.exe                 lines come on standard input
///   MoonAccessVoice.exe -pipe NAME      lines come through the named pipe NAME; ends if nobody comes in 60 s
///   -parent PID                         end when that program ends, and write what is on its keys to
///                                       ..\keyboard.txt (Keyboard, below)
///   -log FILE                           write the lines to FILE instead of speaking (tests)
///   -stall MS                           take MS for every line, like a screen reader that hangs (tests)
/// Reading and speaking are apart: the lines are always taken from the pipe at once. A pipe holds 64 KB, and
/// the game stands still when it is full, so a screen reader that hangs must never keep us from reading.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string? pipe = null, log = null;
        int parent = 0, stall = 0;
        for (int i = 0; i + 1 < args.Length; i++) { if (args[i] == "-pipe") pipe = args[i + 1]; if (args[i] == "-log") log = args[i + 1]; if (args[i] == "-parent") int.TryParse(args[i + 1], out parent); if (args[i] == "-stall") int.TryParse(args[i + 1], out stall); }
        if (parent != 0) { EndWith(parent); Keyboard.Watch(parent); Updates.Look(test: log != null); }
        try
        {
            using var lines = pipe == null ? new StandardInput() : Wait(pipe);
            if (lines == null) return 2;
            using var reader = new StreamReader(lines, new UTF8Encoding(false));
            using var file = log == null ? null : new StreamWriter(log, append: true, new UTF8Encoding(false)) { AutoFlush = true };
            var speaker = new Thread(() => SpeakLines(silent: log != null, stall)) { IsBackground = true };
            speaker.Start();
            while (reader.ReadLine() is { } line)
            {
                line = line.TrimStart('\uFEFF');
                if (line.Length == 0) continue;
                file?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
                lock (Lines)
                {
                    if (line[0] != '+') Lines.Clear(); // it would be cut off at once
                    Lines.Enqueue(line);
                    Monitor.Pulse(Lines);
                }
            }
            lock (Lines) { _ended = true; Monitor.Pulse(Lines); }
            speaker.Join(3000);
            return 0;
        }
        catch (Exception ex) { Note(ex); return 1; }
    }

    private static readonly Queue<string> Lines = new();
    private static bool _ended;

    /// <summary>Everything that touches Prism happens on this one thread.</summary>
    private static void SpeakLines(bool silent, int stall)
    {
        try
        {
            while (true)
            {
                string line;
                lock (Lines)
                {
                    while (Lines.Count == 0) { if (_ended) return; Monitor.Wait(Lines); }
                    line = Lines.Dequeue();
                }
                if (stall > 0) Thread.Sleep(stall);
                if (silent) continue;
                if (line[0] == '.') Prism.Stop();
                else Prism.Speak(line.Substring(1), interrupt: line[0] == '!');
            }
        }
        catch (Exception ex) { Note(ex); Environment.Exit(1); } // the game starts us again
        finally { Prism.Shutdown(); }
    }

    internal static void Note(Exception ex)
    {
        try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "voice-error.txt"), $"{DateTime.Now:s} {ex}\r\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void EndWith(int id)
    {
        System.Diagnostics.Process game;
        try { game = System.Diagnostics.Process.GetProcessById(id); }
        catch (ArgumentException) { Environment.Exit(0); return; }
        new System.Threading.Thread(() => { game.WaitForExit(); System.Threading.Thread.Sleep(300); Environment.Exit(0); }) { IsBackground = true }.Start();
    }

    private static Stream? Wait(string name)
    {
        var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var wait = server.BeginWaitForConnection(null, null);
        if (!wait.AsyncWaitHandle.WaitOne(60000)) { server.Dispose(); return null; }
        server.EndWaitForConnection(wait);
        return server;
    }
}

/// <summary>
/// Standard input, read with an OVERLAPPED of our own. Ruby's IO.popen gives us a pipe end opened for overlapped
/// reading; .NET's console stream reads it without one, got the first line or two and then never another
/// (measured: 1 of 1636 lines in the 2011 main game). An OVERLAPPED is right for both kinds of handle.
/// </summary>
internal sealed class StandardInput : Stream
{
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ReadFile(IntPtr file, IntPtr to, int count, IntPtr read, IntPtr overlapped);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetOverlappedResult(IntPtr file, IntPtr overlapped, out int read, bool wait);

    private const int Pending = 997, BrokenPipe = 109, EndOfFile = 38;
    private const int Size = 4096;
    private readonly IntPtr _in = GetStdHandle(-10), _buffer = Marshal.AllocHGlobal(Size), _over = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
    private readonly ManualResetEvent _done = new(false);

    public override int Read(byte[] buffer, int offset, int count)
    {
        _done.Reset();
        Marshal.StructureToPtr(new NativeOverlapped { EventHandle = _done.SafeWaitHandle.DangerousGetHandle() }, _over, false);
        int error = ReadFile(_in, _buffer, Math.Min(count, Size), IntPtr.Zero, _over) ? 0 : Marshal.GetLastWin32Error();
        int read = 0;
        if ((error == 0 || error == Pending) && !GetOverlappedResult(_in, _over, out read, true)) error = Marshal.GetLastWin32Error();
        else if (error == Pending) error = 0;
        if (error == BrokenPipe || error == EndOfFile) return 0;
        if (error != 0) throw new IOException($"reading the game's lines, Windows error {error}");
        Marshal.Copy(_buffer, buffer, offset, read);
        return read;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// Asks once which version of the mod is the newest and writes it to ..\update.txt, for updates.rb. Not when the player
/// switched "Announce updates" off; in a test only when an address to ask is given.
/// </summary>
internal static class Updates
{
    internal static void Look(bool test)
    {
        string? url = test ? Environment.GetEnvironmentVariable("MOONACCESS_UPDATE_URL") : MoonAccess.NewestVersion.Url;
        if (string.IsNullOrEmpty(url)) return;
        string mod = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..");
        new Thread(() =>
        {
            try
            {
                string settings = Path.Combine(mod, "settings.txt");
                if (File.Exists(settings) && Array.IndexOf(File.ReadAllLines(settings), "updates=0") >= 0) return;
                string? newest = MoonAccess.NewestVersion.Ask(url!, out _);
                if (newest == null) return; // no network: no news
                string file = Path.Combine(mod, "update.txt");
                File.WriteAllText(file + ".new", newest);
                File.Delete(file);
                File.Move(file + ".new", file);
            }
            catch (Exception ex) { Program.Note(ex); }
        }) { IsBackground = true }.Start();
    }
}

/// <summary>Prism v0.18.4's C interface (include/prism.h): cdecl, UTF-8 strings.</summary>
internal static class Prism
{
    private const string Dll = "prism.dll";
    private const ulong IsScreenReader = 1UL << 56; // PrismBackendFeature

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryW(string path);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr prism_init(IntPtr cfg);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void prism_shutdown(IntPtr ctx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr prism_registry_create_best(IntPtr ctx);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void prism_backend_free(IntPtr backend);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ulong prism_backend_get_features(IntPtr backend);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int prism_backend_output(IntPtr backend, byte[] text, [MarshalAs(UnmanagedType.I1)] bool interrupt);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int prism_backend_stop(IntPtr backend);

    private static IntPtr _ctx, _voice;
    private static bool _reader;
    private static DateTime _looked;

    internal static void Speak(string text, bool interrupt)
    {
        if (_ctx == IntPtr.Zero)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Dll);
            if (LoadLibraryW(path) == IntPtr.Zero) throw new DllNotFoundException($"{path}, Windows error {Marshal.GetLastWin32Error()}");
            _ctx = prism_init(IntPtr.Zero);
            if (_ctx == IntPtr.Zero) throw new InvalidOperationException("prism_init gave nothing");
        }
        // A screen reader started after the game takes over from the Windows voice.
        if (_voice == IntPtr.Zero || (!_reader && (DateTime.UtcNow - _looked).TotalSeconds > 5)) Pick();
        if (_voice == IntPtr.Zero) return;
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        if (prism_backend_output(_voice, bytes, interrupt) == 0) return;
        Pick(force: true); // the screen reader was closed or restarted
        if (_voice != IntPtr.Zero) prism_backend_output(_voice, bytes, interrupt);
    }

    internal static void Stop() { if (_voice != IntPtr.Zero) prism_backend_stop(_voice); }

    internal static void Shutdown()
    {
        if (_voice != IntPtr.Zero) prism_backend_free(_voice);
        if (_ctx != IntPtr.Zero) prism_shutdown(_ctx);
        _voice = _ctx = IntPtr.Zero;
    }

    private static void Pick(bool force = false)
    {
        _looked = DateTime.UtcNow;
        var next = prism_registry_create_best(_ctx);
        if (next == IntPtr.Zero) return;
        bool reader = (prism_backend_get_features(next) & IsScreenReader) != 0;
        if (_voice != IntPtr.Zero && !force && !reader) { prism_backend_free(next); return; }
        if (_voice != IntPtr.Zero) prism_backend_free(_voice);
        _voice = next; _reader = reader;
    }
}

/// <summary>
/// mkxp tells the mod which place on the keyboard is down, not which letter is there, and Ruby cannot ask Windows.
/// So we write it down for the keyboard the game's window uses: "scancode sign" for each place, SDL's scancode and
/// what the key gives without Shift. Written again when the player switches to another keyboard.
/// </summary>
internal static class Keyboard
{
    private delegate bool EachWindow(IntPtr window, IntPtr with);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, IntPtr with);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint MapVirtualKeyExW(uint code, uint type, IntPtr layout);

    // SDL's scancodes and Windows' for the same places: A to Z, 1 to 0, and the signs.
    private static readonly byte[] Letters = { 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C };
    private static readonly (int Sdl, uint Windows)[] Signs = { (45, 0x0C), (46, 0x0D), (47, 0x1A), (48, 0x1B), (49, 0x2B), (51, 0x27), (52, 0x28), (53, 0x29), (54, 0x33), (55, 0x34), (56, 0x35), (100, 0x56) };

    internal static void Watch(int game)
    {
        new Thread(() =>
        {
            var last = IntPtr.Zero;
            try
            {
                for (; ; Thread.Sleep(1000))
                {
                    uint thread = 0;
                    EnumWindows((window, _) =>
                    {
                        uint its = GetWindowThreadProcessId(window, out int owner);
                        if (owner == game && (thread == 0 || IsWindowVisible(window))) thread = its;
                        return true;
                    }, IntPtr.Zero);
                    if (thread == 0) continue;
                    var layout = GetKeyboardLayout(thread);
                    if (layout == IntPtr.Zero || layout == last) continue;
                    last = layout;
                    Write(layout);
                }
            }
            catch (Exception ex) { Program.Note(ex); } // the mod goes on with the US keyboard
        }) { IsBackground = true }.Start();
    }

    private static void Write(IntPtr layout)
    {
        var text = new StringBuilder();
        void Add(int sdl, uint place)
        {
            uint key = MapVirtualKeyExW(place, 1, layout);
            uint sign = key == 0 ? 0 : MapVirtualKeyExW(key, 2, layout) & 0x7FFFFFFF; // the top bit marks a dead key
            if (sign > 0x20 && sign < 0x10000) text.Append(sdl).Append(' ').Append(char.ToLowerInvariant((char)sign)).Append('\n');
        }
        for (int i = 0; i < 26; i++) Add(4 + i, Letters[i]);
        for (int i = 0; i < 10; i++) Add(30 + i, (uint)(2 + i));
        foreach (var (sdl, place) in Signs) Add(sdl, place);
        string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "keyboard.txt"), part = file + ".new";
        File.WriteAllText(part, text.ToString(), new UTF8Encoding(false));
        File.Delete(file);
        File.Move(part, file);
    }
}
