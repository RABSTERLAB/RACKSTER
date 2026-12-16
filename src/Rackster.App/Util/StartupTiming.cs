using System.Diagnostics;
using System.IO;

namespace Rackster.App.Util;

/// <summary>
/// Process-lifetime stopwatch + append-only startup log
/// (%LocalAppData%\Rackster\startup.log). The launch "blank canvas" fix is a
/// timing behaviour, so the marks make it measurable on any machine:
/// settings/theme -> window shown (window construction incl. the WMI facts
/// read) -> sampling started -> first data applied. Reset() gives every
/// launch a fresh log; writes are best-effort and never break a launch.
/// </summary>
public static class StartupTiming
{
    private static readonly Stopwatch Sw = Stopwatch.StartNew();
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rackster", "startup.log");
    private static readonly object Gate = new();

    /// <summary>Starts a fresh log for this launch (call once, early).</summary>
    public static void Reset()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.WriteAllText(LogPath, "[launch " + DateTime.Now.ToString("HH:mm:ss") + "]" + Environment.NewLine);
        }
        catch
        {
            // Diagnostics are best-effort.
        }
    }

    public static void Mark(string what)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(LogPath,
                    "[" + DateTime.Now.ToString("HH:mm:ss") + "] +" + Sw.ElapsedMilliseconds.ToString().PadLeft(5) + " ms  " + what + Environment.NewLine);
            }
        }
        catch
        {
            // Never break a launch over a log line.
        }
    }
}