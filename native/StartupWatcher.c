#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <tlhelp32.h>
#include <shellapi.h>
#include <stdio.h>
#include <wchar.h>

// A small, per-session helper. No .NET runtime, service, audit policy or elevation.
// Only the selected user's session and the two root Riot Client processes matter.
#define CAPACITY 128
#define ARRAY_LENGTH(array) (sizeof(array) / sizeof((array)[0]))
typedef struct { DWORD ids[CAPACITY]; DWORD count; BOOL hasUi; } RiotProcesses;

static BOOL snapshot(DWORD session, RiotProcesses *result) {
    HANDLE list = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    PROCESSENTRY32W entry = { sizeof(entry) };
    ZeroMemory(result, sizeof(*result));
    if (list == INVALID_HANDLE_VALUE) return FALSE;
    if (!Process32FirstW(list, &entry)) { CloseHandle(list); return FALSE; }
    do {
        BOOL ui = _wcsicmp(entry.szExeFile, L"RiotClientUx.exe") == 0;
        if (ui || _wcsicmp(entry.szExeFile, L"RiotClientServices.exe") == 0) {
            DWORD processSession;
            if (ProcessIdToSessionId(entry.th32ProcessID, &processSession) && processSession == session) {
                if (result->count >= CAPACITY) { CloseHandle(list); return FALSE; }
                result->ids[result->count++] = entry.th32ProcessID;
                result->hasUi |= ui;
            }
        }
    } while (Process32NextW(list, &entry));
    CloseHandle(list);
    return TRUE;
}

static BOOL newProcess(const RiotProcesses *before, const RiotProcesses *now) {
    DWORD i, j;
    for (i = 0; i < now->count; i++) {
        BOOL found = FALSE;
        for (j = 0; j < before->count; j++) if (now->ids[i] == before->ids[j]) { found = TRUE; break; }
        if (!found) return TRUE;
    }
    return FALSE;
}

static BOOL readSettings(const wchar_t *key, wchar_t *target, DWORD capacity) {
    DWORD mode = 0, length = sizeof(mode), bytes = (DWORD)(capacity * sizeof(wchar_t));
    if (RegGetValueW(HKEY_CURRENT_USER, key, L"Mode", RRF_RT_REG_DWORD, NULL, &mode, &length) != ERROR_SUCCESS || mode != 2) return FALSE;
    if (RegGetValueW(HKEY_CURRENT_USER, key, L"ApplicationPath", RRF_RT_REG_SZ, NULL, target, &bytes) != ERROR_SUCCESS) return FALSE;
    return target[0] != 0 && GetFileAttributesW(target) != INVALID_FILE_ATTRIBUTES;
}

static BOOL launch(const wchar_t *target, const wchar_t *appMutex) {
    HANDLE running = OpenMutexW(SYNCHRONIZE, FALSE, appMutex);
    wchar_t command[32768], directory[32768];
    STARTUPINFOW info = { sizeof(info) };
    PROCESS_INFORMATION process = { 0 };
    if (running) { CloseHandle(running); return TRUE; }
    if (wcschr(target, L'"') || wcslen(target) > 32000) return FALSE;
    if (_snwprintf_s(command, ARRAY_LENGTH(command), _TRUNCATE, L"\"%s\"", target) < 0) return FALSE;
    if (wcscpy_s(directory, ARRAY_LENGTH(directory), target) != 0) return FALSE;
    wchar_t *separator = wcsrchr(directory, L'\\');
    if (!separator) return FALSE;
    *separator = 0;
    // lpApplicationName is explicit; paths and metacharacters never reach a shell.
    if (!CreateProcessW(target, command, NULL, NULL, FALSE, NORMAL_PRIORITY_CLASS, NULL, directory, &info, &process)) return FALSE;
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return TRUE;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR commandLine, int show) {
    int argc = 0, exitCode = 0;
    wchar_t **argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    wchar_t key[256], mutexName[256], stopName[256], readyName[256], appMutex[256], target[32768];
    HANDLE mutex = NULL, stop = NULL, ready = NULL;
    DWORD session;
    RiotProcesses before = { 0 }, now;
    BOOL first = TRUE;
    UNREFERENCED_PARAMETER(instance); UNREFERENCED_PARAMETER(previous);
    UNREFERENCED_PARAMETER(commandLine); UNREFERENCED_PARAMETER(show);
    if (!argv || argc != 2 || wcslen(argv[1]) > 120 || wcslen(argv[1]) == 0) { exitCode = 2; goto done; }
    for (const wchar_t *c = argv[1]; *c; c++)
        if (!((*c >= L'a' && *c <= L'z') || (*c >= L'A' && *c <= L'Z') || (*c >= L'0' && *c <= L'9') || *c == L'-' || *c == L'_')) { exitCode = 2; goto done; }
    swprintf_s(key, ARRAY_LENGTH(key), L"Software\\%s\\Startup", argv[1]);
    swprintf_s(mutexName, ARRAY_LENGTH(mutexName), L"Local\\RiotAutoLogin.Watcher.%s", argv[1]);
    swprintf_s(stopName, ARRAY_LENGTH(stopName), L"Local\\RiotAutoLogin.WatcherStop.%s", argv[1]);
    swprintf_s(readyName, ARRAY_LENGTH(readyName), L"Local\\RiotAutoLogin.WatcherReady.%s", argv[1]);
    swprintf_s(appMutex, ARRAY_LENGTH(appMutex), L"Local\\RiotAutoLogin.App.%s", argv[1]);
    mutex = CreateMutexW(NULL, TRUE, mutexName);
    if (!mutex || GetLastError() == ERROR_ALREADY_EXISTS) goto done;
    stop = CreateEventW(NULL, TRUE, FALSE, stopName);
    ready = CreateEventW(NULL, TRUE, FALSE, readyName);
    if (!stop || !ready || !ProcessIdToSessionId(GetCurrentProcessId(), &session) || !readSettings(key, target, ARRAY_LENGTH(target))) { exitCode = 3; goto done; }
    SetPriorityClass(GetCurrentProcess(), IDLE_PRIORITY_CLASS);
    SetEvent(ready);
    do {
        if (!readSettings(key, target, ARRAY_LENGTH(target))) break;
        if (snapshot(session, &now)) {
            // An already-running background Riot service at sign-in does not open the app.
            // An existing visible Riot Client, or a later root-process start, does.
            BOOL trigger = first ? now.hasUi : newProcess(&before, &now);
            if (trigger) launch(target, appMutex);
            before = now;
            first = FALSE;
        }
    } while (WaitForSingleObject(stop, 2000) == WAIT_TIMEOUT);
done:
    if (ready) CloseHandle(ready);
    if (stop) CloseHandle(stop);
    if (mutex) CloseHandle(mutex);
    if (argv) LocalFree(argv);
    return exitCode;
}
