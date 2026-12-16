using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Rackster.App.Native;
using Rackster.App.Services;
using Rackster.App.Util;

namespace Rackster.App;

public partial class App : Application
{
    private static int _fatalHandled;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --self-test runs headless telemetry checks: it must never be blocked
        // by (or block) a running instance.
        bool selfTest = e.Args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase));

        // Crash hooks FIRST (audit 2026-12-16): exceptions raised in the
        // single-instance / pipe / toast block used to escape unlogged - the
        // hooks must cover the WHOLE startup path, not just the window build.
        DispatcherUnhandledException += (_, args) =>
        {
            if (Interlocked.Exchange(ref _fatalHandled, 1) == 1)
            {
                // Still log follow-on teardown exceptions — they are often the most informative.
                TryWriteCrash(args.Exception);
                args.Handled = true;
                return;
            }

            TryWriteCrash(args.Exception);
            MessageBox.Show("Rackster encountered an unexpected error.\n\n" + args.Exception.Message,
                "Rackster", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            TryWriteCrash(args.ExceptionObject as Exception);

        // Single instance: a duplicate launch would run a second telemetry
        // engine (double ETW sessions, doubled memory, competing collectors).
        // The duplicate asks the first copy to surface AND shows a visible
        // toast instead of exiting silently ("it didn't launch" confusion);
        // the toast is the first window shown, so its close ends the duplicate
        // via the default OnMainWindowClose shutdown mode.
        //
        // --elevated (audit 2026-12-16): ElevationService relaunches the app
        // elevated WHILE this process still holds the mutex - the child would
        // see it, conclude "duplicate", signal the dying parent and exit,
        // silently failing the elevation restart. An --elevated child waits
        // for the parent's teardown instead of taking the duplicate path.
        bool elevatedRelaunch = e.Args.Any(a => string.Equals(a, "--elevated", StringComparison.OrdinalIgnoreCase));
        if (!selfTest && !TryAcquireSingleInstance(elevatedRelaunch))
        {
            bool signalled = TrySignalExistingInstance();
            var toast = new Rackster.App.Controls.AlreadyRunningToastWindow(signalled);
            toast.Show();
            return;
        }

        if (selfTest)
        {
            bool ok = RunSelfTest();
            Shutdown(ok ? 0 : 1);   // CI must see a non-zero exit when the self-test fails
            return;
        }

        // Startup timing evidence (startup.log): the blank-canvas fix is a timing
        // behaviour, so every launch records its marks. Reset = fresh log per launch.
        StartupTiming.Reset();

        var startupSettings = SettingsStore.Load();
        ThemeService.Apply(startupSettings.Skin, startupSettings.Accent, startupSettings.DisplayFace, startupSettings.ColorOverrides);
        ThemeService.ApplyCardFrame(startupSettings.CardFrame);
        VisualOptions.PeakHold = startupSettings.PeakHold;
        VisualOptions.AlertGlow = startupSettings.AlertGlow;
        StartupTiming.Mark("settings + theme applied");

        var window = new MainWindow();   // ctor builds the VM (incl. the WMI facts read)
        MainWindow = window;
        window.Show();
        StartupTiming.Mark("window shown");

        // Surface-on-second-launch listener (paired with the mutex gate above).
        _ = Task.Run(PipeListenLoop);
    }

    private static bool RunSelfTest()
    {
        var lines = new List<string>();
        bool ok = true;
        try
        {
            using var engine = new TelemetryEngine();
            engine.ServicesEnabled = true;
            var snapshot = engine.Collect();

            lines.Add("RACKSTER SELF-TEST");
            lines.Add("timestamp: " + snapshot.Timestamp.ToLocalTime().ToString("O"));
            lines.Add("cpu: " + snapshot.Cpu.OverallPercent.ToString("0.00") + "% across " + snapshot.Cpu.LogicalProcessors + " logical processors");
            lines.Add("cpu model: " + snapshot.Cpu.ModelName);
            lines.Add("cpu clock: current=" + snapshot.Cpu.CurrentMhz.ToString("0.00") + " MHz nominal=" + snapshot.Cpu.NominalMhz + " MHz");
            lines.Add("memory: " + snapshot.Memory.TotalBytes + " bytes total / " + snapshot.Memory.UsedBytes + " used / " + snapshot.Memory.CachedBytes + " cached");
            var perf = new NativeMethods.PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<NativeMethods.PERFORMANCE_INFORMATION>() };
            bool perfOk = NativeMethods.GetPerformanceInfo(out perf, perf.cb);
            lines.Add("perfInfo: ok=" + perfOk + " cb=" + perf.cb + " commitPages=" + perf.CommitTotal + " cachePages=" + perf.SystemCache + " pageSize=" + perf.PageSize + " processes=" + perf.ProcessCount);
            lines.Add("processes: " + snapshot.Processes.Count);
            lines.Add("services: " + snapshot.Services.Count);
            lines.Add("connections: " + snapshot.Network.Connections.Count + " (available=" + snapshot.Network.ConnectionsAvailable + ")");
            lines.Add("adapters: " + snapshot.Network.Adapters.Count + " -> " + string.Join(" | ", snapshot.Network.Adapters.Select(a => a.Name + " [" + a.Description + "]")));
            lines.Add("flow: active=" + snapshot.Network.FlowActive + " status=" + snapshot.Network.FlowStatus);
            lines.Add("bandwidth: live=" + snapshot.Bandwidth.Live + " read=" + snapshot.Bandwidth.ReadBytesPerSecond.ToString("0") + " B/s status=" + snapshot.Bandwidth.Status);
            lines.Add("self: cpu=" + snapshot.Self.CpuPercent.ToString("0.00") + "% ws=" + snapshot.Self.WorkingSetBytes + " threads=" + snapshot.Self.Threads);
            lines.Add("elevation: " + (engine.Facts.IsElevated ? "admin" : "standard"));
            lines.Add("memory modules: " + engine.Facts.MemoryModules.Count + " | peak=" + SystemInfoService.TheoreticalPeakBytesPerSecond(engine.Facts.MemoryModules) + " B/s");
            lines.Add("module detail: " + string.Join(" | ", engine.Facts.MemoryModules.Select(m => m.Locator + " " + m.SizeBytes + " " + m.SpeedMtps + "MT/s " + m.MemoryType + " bank=" + m.Bank)));

            if (snapshot.Processes.Count == 0) lines.Add("WARNING: process enumeration returned zero rows");
            if (snapshot.Memory.TotalBytes == 0) lines.Add("WARNING: memory totals unavailable");
        }
        catch (Exception ex)
        {
            ok = false;
            lines.Add("FAILED: " + ex);
        }

        // Write to a user-writable location: AppContext.BaseDirectory is read-only for an
        // installed app (e.g. Program Files), where WriteAllText would silently fail.
        string path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rackster", "self-test.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
        catch
        {
            // Self-test report is best-effort.
        }
        return ok;
    }

    private static void TryWriteCrash(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Size guard: a render-loop exception repeats every frame (2026-12-10
            // incident: 138 MB). Rotate at 8 MB; .old keeps the most recent context.
            // If the rotation itself fails (.old locked by another handle) the
            // file would otherwise grow without bound - truncate instead (audit
            // 2026-12-16). Losing the old context beats a 138 MB repeat.
            try
            {
                if (new FileInfo(path).Length > 8L * 1024 * 1024)
                {
                    try { File.Move(path, path + ".old", overwrite: true); }
                    catch
                    {
                        try { new FileStream(path, FileMode.Create, FileAccess.Write).Close(); }
                        catch { }
                    }
                }
            }
            catch { }

            // Repeat guard: an identical failure within 10 s logs the first and
            // every 100th occurrence, so a fast loop cannot flood the file.
            string sig = ex.GetType().Name + "|" + ex.Message;
            lock (CrashGate)
            {
                var now = DateTime.UtcNow;
                if (sig == _lastCrashSig && (now - _lastCrashAt).TotalSeconds < 10)
                {
                    _crashRepeat++;
                    if (_crashRepeat % 100 != 0) return;
                    File.AppendAllText(path, "[repeated " + _crashRepeat + "x within 10 s]" + Environment.NewLine);
                }
                else
                {
                    _crashRepeat = 0;
                }
                _lastCrashSig = sig;
                _lastCrashAt = now;

                File.AppendAllText(path, DateTime.Now.ToString("O") + Environment.NewLine + ex + Environment.NewLine);
            }
        }
        catch
        {
            // Crash logging is best-effort.
        }
    }

    private static readonly object CrashGate = new();
    private static string _lastCrashSig = "";
    private static DateTime _lastCrashAt = DateTime.MinValue;
    private static int _crashRepeat;

    // --- Single instance ------------------------------------------------------
    // A mutex gates startup; a named pipe lets the second process ask the first
    // to surface its window. --self-test bypasses both (headless checks).

    private static Mutex? _instanceMutex;
    private const string MutexName = "Local\\Rackster.App.SingleInstance";
    private const string PipeName = "Rackster.Activate.Pipe";

    private static bool TryAcquireSingleInstance(bool elevatedRelaunch = false)
    {
        try
        {
            _instanceMutex = new Mutex(true, MutexName, out bool createdNew);
            if (createdNew) return true;
            if (!elevatedRelaunch) return false;

            // Elevation restart: the parent being replaced is shutting down and
            // will release the mutex momentarily. Wait for it (bounded) instead
            // of taking the duplicate path against a dying instance (audit
            // 2026-12-16). 20 x 500 ms covers a normal teardown; when the
            // parent process dies its mutex ownership is abandoned, which
            // WaitOne surfaces as AbandonedMutexException WITH ownership
            // transferred to us - exactly the "now run as primary" outcome.
            for (int i = 0; i < 20; i++)
            {
                Thread.Sleep(500);
                try
                {
                    if (_instanceMutex.WaitOne(0)) return true;
                }
                catch (AbandonedMutexException)
                {
                    return true;
                }
            }
            return false;   // parent still alive after 10 s: duplicate path decides
        }
        catch
        {
            // Abandoned mutex (previous owner died holding it) or any other
            // problem: start anyway - a rare double instance beats a bricked app.
            return true;
        }
    }

    private static bool TrySignalExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client);
            writer.Write("activate");
            writer.Flush();
            return true;
        }
        catch { return false; }   // unreachable (e.g. different user level) - the toast says so
    }

    private static void PipeListenLoop()
    {
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
                server.WaitForConnection();
                Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (Current?.MainWindow is { } w)
                        {
                            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                            w.Activate();
                            w.Topmost = true;
                            w.Topmost = false;   // flash to the front
                        }
                    }
                    catch { /* surfacing is best-effort */ }
                }));
                server.Disconnect();
            }
            catch
            {
                // Transient pipe failures (client abort, IO blip) must not kill
                // the listener - otherwise every later duplicate launch silently
                // loses the surface-this-window path (audit 2026-12-16). Only a
                // real shutdown (dispatcher gone / app closing) stops the loop.
                if (Current is null || Current.Dispatcher.HasShutdownStarted) return;
                Thread.Sleep(250);
            }
        }
    }
}

