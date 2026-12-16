/*
 * rackster_dram.c - Windows ETW DRAM read-bandwidth counter.
 *
 * Design derived from the MIT-licensed dramtop Windows backend:
 * the kernel's system logger records CPU performance counters at context
 * switches and sampled-profile interrupts; we keep the per-CPU delta of the
 * DRAM-related counters and expose the cumulative cache-line count.
 *
 * Intel: LLCMisses (last-level cache misses -> 64-byte DRAM line fills).
 * AMD Zen: custom PMC sources for demand DRAM fills and hardware-prefetch
 * DRAM fills (registered for the lifetime of the process).
 *
 * This counts CPU-side DRAM reads. Write-backs, non-temporal stores and DMA
 * are not represented by these counters.
 */
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <evntrace.h>
#include <evntcons.h>
#include <winternl.h>
#include <intrin.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>

#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "ntdll.lib")

NTSYSAPI NTSTATUS NTAPI NtSetSystemInformation(SYSTEM_INFORMATION_CLASS cls, PVOID info, ULONG len);

#define MAX_CTR 4
#define STATUS_OK 0
#define ERR_NOT_ELEVATED 1
#define ERR_NO_COUNTERS 2
#define ERR_SESSION 3
#define ERR_ACCESS 4
#define ERR_BUSY 5
#define ERR_NO_EVENTS 6

#define CTRL_CLASS 31            /* SystemPerformanceTraceInformation */
#define ETI_PROFILE_ADD 21
#define ETI_PROFILE_REMOVE 22
#define DT_SOURCE_INTERVAL 0x10000

typedef struct {
    ULONG cls;
    UCHAR version;
    union {
        struct { UCHAR event, unit; } x86;
        ULONG align[2];
    } ev;
    ULONG cpu[3];
    ULONG interval;
    BOOLEAN persist;
    WCHAR name[64];
} profile_add_t;

typedef struct {
    ULONG cls;
    ULONG source;
    ULONG cpu[3];
} profile_remove_t;

typedef struct {
    uint64_t ts;
    uint64_t raw[MAX_CTR];
    int have;
} cpu_last_t;

static struct {
    TRACEHANDLE session;
    TRACEHANDLE trace;
    HANDLE consumer;
    HANDLE lock_handle;
    SRWLOCK lock;
    volatile LONG active;
    volatile LONG quit;
    int nctr;
    int intel, amd;
    int family, model, stepping;
    ULONG source[MAX_CTR];
    ULONG owned[MAX_CTR];
    ULONG src_cpus[3][3];
    cpu_last_t *last;
    int maxcpus;
    uint64_t total;
    uint64_t events;
    char status[256];
    WCHAR name[64];
    DWORD self;
} g;

static void set_status(const char *s) {
    strncpy(g.status, s, sizeof(g.status) - 1);
    g.status[sizeof(g.status) - 1] = 0;
}

static int enable_privilege(const wchar_t *name) {
    HANDLE tok;
    TOKEN_PRIVILEGES tp;
    memset(&tp, 0, sizeof(tp));
    tp.PrivilegeCount = 1;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES, &tok)) return 0;
    if (LookupPrivilegeValueW(NULL, name, &tp.Privileges[0].Luid)) {
        tp.Privileges[0].Attributes = SE_PRIVILEGE_ENABLED;
        // AdjustTokenPrivileges returns TRUE even when a privilege is not in
        // the token - ERROR_NOT_ALL_ASSIGNED only surfaces via GetLastError
        // (audit 2026-12-16). Report failure so a dead enable is diagnosable
        // instead of a mystery StartTrace error later.
        if (!AdjustTokenPrivileges(tok, FALSE, &tp, 0, NULL, NULL) ||
            GetLastError() == ERROR_NOT_ALL_ASSIGNED) {
            CloseHandle(tok);
            return 0;
        }
    }
    CloseHandle(tok);
    return 1;
}

static int is_elevated(void) {
    HANDLE tok;
    TOKEN_ELEVATION e;
    DWORD n;
    memset(&e, 0, sizeof(e));
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &tok)) return 0;
    int ok = GetTokenInformation(tok, TokenElevation, &e, sizeof(e), &n) && e.TokenIsElevated;
    CloseHandle(tok);
    return ok;
}

static EVENT_TRACE_PROPERTIES *new_props(void) {
    size_t size = sizeof(EVENT_TRACE_PROPERTIES) + 2 * 1024;
    EVENT_TRACE_PROPERTIES *p = (EVENT_TRACE_PROPERTIES *)calloc(1, size);
    if (!p) return NULL;
    p->Wnode.BufferSize = (ULONG)size;
    p->LoggerNameOffset = sizeof(EVENT_TRACE_PROPERTIES);
    p->LogFileNameOffset = sizeof(EVENT_TRACE_PROPERTIES) + 1024;
    return p;
}

static void remove_source(const ULONG source, const ULONG cpu[3]);

static void stop_session_named(const wchar_t *name) {
    EVENT_TRACE_PROPERTIES *p = new_props();
    if (p) {
        ControlTraceW(0, name, p, EVENT_TRACE_CONTROL_STOP);
        free(p);
    }
}

/* Reader-exit gate: stop_session only retires the consumer thread when the
 * 3 s join actually succeeded. rackster_dram_stop frees g.last only when
 * this is set - freeing it under a still-running on_event would be a
 * use-after-free (audit finding). */
static int g_readerExited;

/* Drop every PMC source claim this process registered. Shared by
 * stop_session and the start-up failure paths (a partial select_amd leaves
 * earlier counters owned, and ERROR_BUSY on our own source blocks retries). */
static void release_owned_sources(void) {
    for (int k = 0; k < MAX_CTR; k++) {
        if (!g.owned[k]) continue;
        for (int c = 0; c < 3; c++) remove_source(g.owned[k], g.src_cpus[c]);
        g.owned[k] = 0;
    }
}

static void free_last(void) {
    if (g.last) { free(g.last); g.last = NULL; }
}

static void stop_session(void) {
    if (!g.active) return;
    g.active = 0;
    g.quit = 1;
    EVENT_TRACE_PROPERTIES *p = new_props();
    if (p) {
        ControlTraceW(g.session, g.name, p, EVENT_TRACE_CONTROL_STOP);
        free(p);
    }
    if (g.consumer) {
        // Only retire the consumer once it PROVABLY exited: on join timeout we
        // leak the handle instead of freeing state the reader may still touch.
        if (WaitForSingleObject(g.consumer, 3000) == WAIT_OBJECT_0) {
            CloseHandle(g.consumer);
            g.consumer = NULL;
            g_readerExited = 1;
            // CloseTrace ONLY after the reader provably exited - closing the
            // handle underneath a still-running ProcessTrace() is undefined
            // behavior (audit 2026-12-16). On join timeout both handles leak,
            // same policy as g.last in rackster_dram_stop.
            if (g.trace != INVALID_PROCESSTRACE_HANDLE) {
                CloseTrace(g.trace);
                g.trace = INVALID_PROCESSTRACE_HANDLE;
            }
        }
    }
    else if (g.trace != INVALID_PROCESSTRACE_HANDLE) {
        // No reader ever existed (start-failure paths close the trace here).
        CloseTrace(g.trace);
        g.trace = INVALID_PROCESSTRACE_HANDLE;
    }
    /* Remove only the sources we registered. */
    release_owned_sources();
    set_status("stopped");
}

static ULONG source_list(BYTE **buf) {
    ULONG size = 64 * 1024, need = 0;
    *buf = (BYTE *)malloc(size);
    if (!*buf) return 0;
    ULONG st = TraceQueryInformation(0, TraceProfileSourceListInfo, *buf, size, &need);
    if (st != ERROR_SUCCESS && need > size) {
        BYTE *nb = (BYTE *)realloc(*buf, need);
        if (!nb) { free(*buf); *buf = NULL; return 0; }
        *buf = nb;
        size = need;
        st = TraceQueryInformation(0, TraceProfileSourceListInfo, *buf, size, &need);
    }
    if (st != ERROR_SUCCESS) {
        free(*buf);
        *buf = NULL;
        return 0;
    }
    /* need == 0 (empty list) must return 0, NOT size: the caller would then
     * scan uninitialized malloc'd bytes looking for terminators. */
    if (need == 0) return 0;
    return need < size ? need : size;
}

static long source_id(const wchar_t *name) {
    BYTE *buf = NULL;
    ULONG size = source_list(&buf);
    long id = -1;
    if (!buf) return -1;
    for (const PROFILE_SOURCE_INFO *s = (const PROFILE_SOURCE_INFO *)buf;
         s && (const BYTE *)s + sizeof(PROFILE_SOURCE_INFO) <= buf + size;
         s = s->NextEntryOffset ? (const PROFILE_SOURCE_INFO *)((const BYTE *)s + s->NextEntryOffset) : NULL) {
        if (!wcscmp(s->Description, name)) { id = (long)s->Source; break; }
    }
    free(buf);
    return id;
}

static NTSTATUS add_source(const wchar_t *name, UCHAR event, UCHAR unit, const ULONG cpu[3]) {
    profile_add_t a;
    memset(&a, 0, sizeof(a));
    a.cls = ETI_PROFILE_ADD;
    a.version = 2;
    a.ev.x86.event = event;
    a.ev.x86.unit = unit;
    memcpy(a.cpu, cpu, sizeof(a.cpu));
    a.interval = DT_SOURCE_INTERVAL;
    a.persist = FALSE;
    wcsncpy(a.name, name, 63);
    ULONG size = (ULONG)(offsetof(profile_add_t, name) + (wcslen(a.name) + 1) * sizeof(WCHAR));
    return NtSetSystemInformation((SYSTEM_INFORMATION_CLASS)CTRL_CLASS, &a, size);
}

static void remove_source(const ULONG source, const ULONG cpu[3]) {
    profile_remove_t r;
    memset(&r, 0, sizeof(r));
    r.cls = ETI_PROFILE_REMOVE;
    r.source = source;
    memcpy(r.cpu, cpu, sizeof(r.cpu));
    NtSetSystemInformation((SYSTEM_INFORMATION_CLASS)CTRL_CLASS, &r, sizeof(r));
}

static void detect_cpu(void) {
    int r[4];
    __cpuid(r, 1);
    unsigned eax = (unsigned)r[0];
    g.family = (int)(eax >> 8 & 0xF);
    g.model = (int)(eax >> 4 & 0xF);
    g.stepping = (int)(eax & 0xF);
    if (g.family == 6 || g.family == 15) g.model |= (int)(eax >> 12 & 0xF0);
    if (g.family == 15) g.family += (int)(eax >> 20 & 0xFF);
    g.intel = 0;
    g.amd = 0;
    HKEY key;
    char vendor[64] = {0}, ident[128] = {0};
    if (RegOpenKeyExA(HKEY_LOCAL_MACHINE, "HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", 0, KEY_QUERY_VALUE, &key) == ERROR_SUCCESS) {
        DWORD len = sizeof(vendor) - 1;
        RegQueryValueExA(key, "VendorIdentifier", NULL, NULL, (LPBYTE)vendor, &len);
        len = sizeof(ident) - 1;
        RegQueryValueExA(key, "Identifier", NULL, NULL, (LPBYTE)ident, &len);
        RegCloseKey(key);
    }
    g.intel = !strcmp(vendor, "GenuineIntel");
    g.amd = (!strcmp(vendor, "AuthenticAMD") || !strcmp(vendor, "HygonGenuine")) && g.family >= 0x17;
    unsigned fam = (unsigned)g.family, mod = (unsigned)g.model, step = (unsigned)g.stepping;
    const char *f = strstr(ident, "Family ");
    if (f) sscanf(f, "Family %u Model %u Stepping %u", &fam, &mod, &step);
    const ULONG cpus[3][3] = {{fam, mod, step}, {fam, mod, ~0u}, {~0u, ~0u, ~0u}};
    memcpy(g.src_cpus, cpus, sizeof(g.src_cpus));
    g.maxcpus = (int)GetMaximumProcessorCount(ALL_PROCESSOR_GROUPS);
    if (g.maxcpus < 1) g.maxcpus = 64;
}

static int select_intel(void) {
    g.nctr = 0;
    long id = source_id(L"LLCMisses");
    if (id < 0) id = source_id(L"LLCMiss");
    if (id < 0) id = source_id(L"CacheMisses");
    if (id < 0) {
        set_status("Intel LLC-miss PMC source not found");
        return 0;
    }
    g.source[0] = (ULONG)id;
    g.nctr = 1;
    return 1;
}

static int select_amd(void) {
    static const struct { const wchar_t *name; UCHAR event, unit; } ev[2] = {
        {L"Rackster.DemandDramFills", 0x43, 0x48},
        {L"Rackster.PrefetchDramFills", 0x5a, 0x48},
    };
    g.nctr = 0;
    for (int k = 0; k < 2; k++) {
        long id = source_id(ev[k].name);
        if (id >= 0) {
            // A registration left behind by a previous instance (e.g. one that
            // was force-killed mid-trace) keeps the PMC claim BUSY and blocks
            // TracePmcCounterListInfo with ERROR_BUSY. Only Rackster registers
            // these namespaced sources, so taking them over is safe: drop the
            // stale claim, then register a fresh one this process owns.
            for (int c = 0; c < 3; c++) remove_source((ULONG)id, g.src_cpus[c]);
            id = -1;
        }
        if (id < 0) {
            NTSTATUS st = -1;
            for (int c = 0; id < 0 && c < 3; c++) {
                st = add_source(ev[k].name, ev[k].event, ev[k].unit, g.src_cpus[c]);
                id = source_id(ev[k].name);
            }
            if (id < 0) {
                set_status("Windows rejected the AMD DRAM PMC source");
                // k>0 failing here leaves k=0's fresh claim owned - release it
                // or the next start finds ERROR_BUSY on our own source.
                release_owned_sources();
                return 0;
            }
            g.owned[k] = (ULONG)id;
        }
        g.source[k] = (ULONG)id;
        g.nctr++;
    }
    return 1;
}

static void on_event(PEVENT_RECORD r) {
    if (r->EventHeader.EventDescriptor.Opcode == 0) return;
    /* Any delivered event with PMC extended data carries the CPU's counters. */
    const ULONG64 *v = NULL;
    for (USHORT i = 0; i < r->ExtendedDataCount; i++) {
        if (r->ExtendedData[i].ExtType == EVENT_HEADER_EXT_TYPE_PMC_COUNTERS &&
            r->ExtendedData[i].DataSize >= (USHORT)(g.nctr * sizeof(ULONG64))) {
            v = (const ULONG64 *)(ULONG_PTR)r->ExtendedData[i].DataPtr;
            break;
        }
    }
    if (!v) return;
    unsigned cpu = r->BufferContext.ProcessorIndex;
    if (cpu >= (unsigned)g.maxcpus) return;
    if (!g.last) return;   // defensive: session stopped mid-delivery
    uint64_t ts = (uint64_t)r->EventHeader.TimeStamp.QuadPart;
    AcquireSRWLockExclusive(&g.lock);
    cpu_last_t *last = &g.last[cpu];
    if (last->have && ts >= last->ts) {
        for (int k = 0; k < g.nctr; k++) {
            if (v[k] >= last->raw[k]) g.total += v[k] - last->raw[k];
        }
        g.events++;
    }
    for (int k = 0; k < g.nctr; k++) last->raw[k] = v[k];
    last->ts = ts;
    last->have = 1;
    ReleaseSRWLockExclusive(&g.lock);
}

static DWORD WINAPI consume(LPVOID arg) {
    (void)arg;
    ProcessTrace(&g.trace, 1, NULL, NULL);
    return 0;
}

__declspec(dllexport) int rackster_dram_start(void) {
    if (g.active) return STATUS_OK;
    g_readerExited = 0;   // fresh session: prior reader state must not gate this stop
    if (!is_elevated()) {
        set_status("Administrator elevation is required");
        return ERR_NOT_ELEVATED;
    }
    detect_cpu();
    if (g.intel) {
        if (!select_intel()) return ERR_NO_COUNTERS;
    } else if (g.amd) {
        if (!select_amd()) return ERR_NO_COUNTERS;
    } else {
        set_status("No supported DRAM PMC source for this CPU");
        return ERR_NO_COUNTERS;
    }

    g.last = (cpu_last_t *)calloc(g.maxcpus, sizeof(cpu_last_t));
    if (!g.last) {
        // select_amd may already own PMC claims - release them here too or the
        // next start finds ERROR_BUSY on our own sources (audit 2026-12-16;
        // the StartTraceW failure path already did this).
        release_owned_sources();
        set_status("Allocation failure");
        return ERR_SESSION;
    }
    g.total = 0;
    g.events = 0;
    g.self = GetCurrentProcessId();
    /* FIXED session name (not per-PID): a fixed name lets the stop below sweep
     * orphaned sessions left behind by force-killed previous instances. Those
     * orphans keep holding the AMD PMC counter list, which makes
     * TraceSetInformation(PmcCounterList) fail with ERROR_BUSY forever. They are
     * invisible to Get-EtwTraceSession because the session runs in
     * EVENT_TRACE_SYSTEM_LOGGER_MODE. */
    wcscpy(g.name, L"RacksterDram");
    stop_session_named(g.name);
    int priv = enable_privilege(L"SeSystemProfilePrivilege");

    EVENT_TRACE_PROPERTIES *p = new_props();
    if (!p) {
        free_last();
        set_status("Allocation failure");
        return ERR_SESSION;
    }
    p->Wnode.Flags = WNODE_FLAG_TRACED_GUID;
    p->Wnode.ClientContext = 1; /* QPC time stamps */
    p->LogFileMode = EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE;
    p->EnableFlags = EVENT_TRACE_FLAG_CSWITCH | EVENT_TRACE_FLAG_THREAD | EVENT_TRACE_FLAG_PROCESS | EVENT_TRACE_FLAG_PROFILE;
    p->BufferSize = 64;
    p->MinimumBuffers = 2 * (ULONG)g.maxcpus + 8;
    p->MaximumBuffers = p->MinimumBuffers + 256;
    p->FlushTimer = 1;
    p->LogFileNameOffset = 0;
    ULONG st = StartTraceW(&g.session, g.name, p);
    free(p);
    if (st != ERROR_SUCCESS) {
        // Remove any AMD PMC sources we registered before giving up —
        // stop_session() no-ops while inactive, so clean them up here.
        release_owned_sources();
        free_last();
        if (st == ERROR_ACCESS_DENIED) {
            set_status("Access denied starting the ETW session");
            return ERR_ACCESS;
        }
        if (st == ERROR_NO_SYSTEM_RESOURCES) {
            set_status("ETW session limit reached (WPR/xperf running?)");
            return ERR_BUSY;
        }
        set_status("Could not start the ETW session");
        return ERR_SESSION;
    }
    g.active = 1;

    st = TraceSetInformation(g.session, TracePmcCounterListInfo, g.source, (ULONG)(g.nctr * sizeof(g.source[0])));
    if (st != ERROR_SUCCESS) {
        stop_session();
        free_last();
        if (st == ERROR_ACCESS_DENIED) {
            set_status("Access denied configuring the PMC counter list");
            return ERR_ACCESS;
        }
        if (st == ERROR_BUSY) {
            set_status("CPU counters are in use by another profiler");
            return ERR_BUSY;
        }
        set_status("Could not configure the PMC counter list");
        return ERR_SESSION;
    }

    CLASSIC_EVENT_ID ev[2];
    memset(ev, 0, sizeof(ev));
    const GUID THREAD_GUID = {0x3d6fa8d1, 0xfe05, 0x11d0, {0x9d, 0xda, 0x00, 0xc0, 0x4f, 0xd7, 0xba, 0x7c}};
    const GUID PERFINFO_GUID = {0xce1dbfb4, 0x137e, 0x4da6, {0x87, 0xb0, 0x3f, 0x59, 0xaa, 0x10, 0x2c, 0xbc}};
    ev[0].EventGuid = THREAD_GUID;
    ev[0].Type = 36; /* CSwitch */
    ev[1].EventGuid = PERFINFO_GUID;
    ev[1].Type = 46; /* SampledProfile */
    st = TraceSetInformation(g.session, TracePmcEventListInfo, ev, sizeof(ev));
    if (st != ERROR_SUCCESS) {
        stop_session();
        free_last();
        set_status("Could not attach PMC counters to trace events");
        return ERR_SESSION;
    }

    EVENT_TRACE_LOGFILEW lf;
    memset(&lf, 0, sizeof(lf));
    lf.LoggerName = g.name;
    lf.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD | PROCESS_TRACE_MODE_RAW_TIMESTAMP;
    lf.EventRecordCallback = on_event;
    g.trace = OpenTraceW(&lf);
    if (g.trace == INVALID_PROCESSTRACE_HANDLE) {
        stop_session();
        free_last();
        set_status("Could not open the real-time trace");
        return ERR_SESSION;
    }
    g.consumer = CreateThread(NULL, 0, consume, NULL, 0, NULL);
    if (!g.consumer) {
        stop_session();
        free_last();
        set_status("Could not start the trace reader");
        return ERR_SESSION;
    }
    /* Give the session a moment to deliver its first counter event. */
    for (int i = 0; i < 10; i++) {
        Sleep(50);
        AcquireSRWLockShared(&g.lock);
        uint64_t events = g.events;
        ReleaseSRWLockShared(&g.lock);
        if (events > 0) break;
    }
    if (priv)
        set_status(g.intel ? "ETW PMC: LLC-miss DRAM reads" : "ETW PMC: AMD DRAM fills");
    else
        set_status("ETW session started WITHOUT SeSystemProfilePrivilege - counters may not flow");
    return STATUS_OK;
}

__declspec(dllexport) void rackster_dram_stop(void) {
    stop_session();
    // Only free the per-CPU table once the reader has PROVABLY exited:
    // freeing g.last while consume/on_event still runs would be a
    // use-after-free. If the 3 s join timed out, leak it instead - the
    // process is going away and a crash is worse than a small leak.
    if (g_readerExited && g.last) {
        free(g.last);
        g.last = NULL;
        g_readerExited = 0;
    }
}

__declspec(dllexport) unsigned long long rackster_dram_misses(void) {
    uint64_t v;
    if (!g.last) return 0;
    AcquireSRWLockShared(&g.lock);
    v = g.total;
    ReleaseSRWLockShared(&g.lock);
    return (unsigned long long)v;
}

__declspec(dllexport) int rackster_dram_active(void) {
    return (int)g.active;
}

__declspec(dllexport) int rackster_dram_status(char *buf, int len) {
    if (!buf || len <= 0) return 0;
    strncpy(buf, g.status, (size_t)len - 1);
    buf[len - 1] = 0;
    return (int)strlen(buf);
}
