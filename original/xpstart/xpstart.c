// MoonAccessStart.dll: starts the mod in the 2011 Minisodes.
//
// RPG Maker XP's game program loads the engine library named by "Library=" in the game's ini and calls a
// handful of its functions. This library stands in front of the real engine (RGSS104E.dll, untouched in the
// game's folder): every function goes straight on to it, and just before the game's scripts start, the
// engine is asked to run moonaccess\boot.rb. (Naming our own script file in the ini does not work: while the
// game's archive is there, the engine reads scripts from the archive only.)
//
// MoonSay sends a line to the voice program, which it starts first: RPG Maker XP's Ruby cannot start a
// program and write to it.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>

// The engine's other functions, each handed on by the system itself.
#pragma comment(linker, "/export:RGSSAddRTPPath=RGSS104E.RGSSAddRTPPath")
#pragma comment(linker, "/export:RGSSAudioFinalize=RGSS104E.RGSSAudioFinalize")
#pragma comment(linker, "/export:RGSSAudioInitialize=RGSS104E.RGSSAudioInitialize")
#pragma comment(linker, "/export:RGSSClearRTPPath=RGSS104E.RGSSClearRTPPath")
#pragma comment(linker, "/export:RGSSErrorMessage=RGSS104E.RGSSErrorMessage")
#pragma comment(linker, "/export:RGSSErrorType=RGSS104E.RGSSErrorType")
#pragma comment(linker, "/export:RGSSEval=RGSS104E.RGSSEval")
#pragma comment(linker, "/export:RGSSFinalize=RGSS104E.RGSSFinalize")
#pragma comment(linker, "/export:RGSSGC=RGSS104E.RGSSGC")
#pragma comment(linker, "/export:RGSSGetBool=RGSS104E.RGSSGetBool")
#pragma comment(linker, "/export:RGSSGetDouble=RGSS104E.RGSSGetDouble")
#pragma comment(linker, "/export:RGSSGetInt=RGSS104E.RGSSGetInt")
#pragma comment(linker, "/export:RGSSGetPathWithRTP=RGSS104E.RGSSGetPathWithRTP")
#pragma comment(linker, "/export:RGSSGetRTPPath=RGSS104E.RGSSGetRTPPath")
#pragma comment(linker, "/export:RGSSGetStringACP=RGSS104E.RGSSGetStringACP")
#pragma comment(linker, "/export:RGSSGetStringUTF8=RGSS104E.RGSSGetStringUTF8")
#pragma comment(linker, "/export:RGSSGetTable=RGSS104E.RGSSGetTable")
#pragma comment(linker, "/export:RGSSInitialize=RGSS104E.RGSSInitialize")
#pragma comment(linker, "/export:RGSSSetString=RGSS104E.RGSSSetString")
#pragma comment(linker, "/export:RGSSSetStringACP=RGSS104E.RGSSSetStringACP")
#pragma comment(linker, "/export:RGSSSetStringUTF8=RGSS104E.RGSSSetStringUTF8")
#pragma comment(linker, "/export:RGSSSetupRTP=RGSS104E.RGSSSetupRTP")

static HMODULE engine;
static FARPROC gameMain;
static HANDLE voice;
static int tries;

static const char *BOOT =
    "begin\n"
    "  eval(File.open('moonaccess/boot.rb', 'rb') { |f| f.read }, TOPLEVEL_BINDING, 'moonaccess/boot.rb')\n"
    "rescue Exception\n"
    "  File.open('moonaccess/error.txt', 'w') { |f| f.puts($!.class, $!.message, $!.backtrace) }\n"
    "end\n";

// Tests only: a copy the mod has not taken hold of within 15 seconds is closed, for the same reason as below.
static DWORD WINAPI Watch(LPVOID x) {
    WIN32_FILE_ATTRIBUTE_DATA log;
    Sleep(15000);
    if (!GetFileAttributesExA("moonaccess\\log.txt", GetFileExInfoStandard, &log) || log.nFileSizeLow < 40) ExitProcess(4);
    return 0;
}

static void __cdecl Boot(void) {
    // __cdecl: RGSS104E leaves the argument on the stack (measured: 4 bytes). As __stdcall the stack was
    // off by one word, and every start ended in "Critical Error C0000005".
    typedef int (__cdecl *Eval)(const char *);
    if (!engine) engine = LoadLibraryA("RGSS104E.dll");
    if (!engine) { MessageBoxA(NULL, "RGSS104E.dll is missing from the game's folder.", "Moon Access", MB_OK); ExitProcess(1); }
    gameMain = GetProcAddress(engine, "RGSSGameMain");
    Eval eval = (Eval)GetProcAddress(engine, "RGSSEval");
    DeleteFileA("moonaccess\\error.txt");
    if (eval) eval(BOOT);
    // A test must not go on without the mod: it would play with sound and the player's own saves.
    if (GetFileAttributesA("moonaccess\\error.txt") != INVALID_FILE_ATTRIBUTES && GetFileAttributesA("moonaccess\\test.txt") != INVALID_FILE_ATTRIBUTES) ExitProcess(3);
    if (GetFileAttributesA("moonaccess\\test.txt") != INVALID_FILE_ATTRIBUTES) CloseHandle(CreateThread(NULL, 0, Watch, NULL, 0, NULL));
}

// Passed on untouched, whatever its arguments are.
__declspec(naked) void MoonGameMain(void) {
    __asm {
        pushad
        call Boot
        popad
        jmp dword ptr [gameMain]
    }
}

static int Start(void) {
    char line[128];
    HANDLE theirs;
    SECURITY_ATTRIBUTES inherit = { sizeof inherit, NULL, TRUE };
    STARTUPINFOA si = { sizeof si };
    PROCESS_INFORMATION pi;
    if (tries++ > 3 || !CreatePipe(&theirs, &voice, &inherit, 0)) return 0;
    SetHandleInformation(voice, HANDLE_FLAG_INHERIT, 0);
    si.dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    si.hStdInput = theirs;
    sprintf(line, "moonaccess\\voice\\MoonAccessVoice.exe -parent %lu%s", GetCurrentProcessId(),
        GetFileAttributesA("moonaccess\\test.txt") != INVALID_FILE_ATTRIBUTES ? " -log moonaccess\\spoken.txt" : "");
    BOOL ok = CreateProcessA(NULL, line, NULL, NULL, TRUE, CREATE_NO_WINDOW, NULL, NULL, &si, &pi);
    CloseHandle(theirs);
    if (!ok) { CloseHandle(voice); voice = NULL; return 0; }
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return 1;
}

// 1 when the line was sent. The text is UTF-8, as the game's own data is.
int __stdcall MoonSay(const char *text) {
    DWORD done;
    if (!voice && !Start()) return 0;
    if (WriteFile(voice, text, (DWORD)strlen(text), &done, NULL)) return 1;
    CloseHandle(voice);
    voice = NULL;
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE me, DWORD why, LPVOID x) { return TRUE; }
