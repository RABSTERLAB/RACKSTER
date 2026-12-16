using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QRCoder;
using Rackster.App.Models;

namespace Rackster.App.Services;

/// <summary>
/// Phase 6 - LAN web dashboard. An HttpListener serves a self-contained dark
/// dashboard (ring gauges + throughput strips + sensor panels, 1 Hz polling)
/// plus a JSON snapshot endpoint, guarded by a per-startup random token carried
/// in the URL (the in-app QR encodes it, so a phone joins by scanning).
///
/// Transport: HTTPS first via a machine-local CA (WebCertificateService) -
/// iOS 18.2+ blocks plain-HTTP navigation from QR scans, and a trusted CA also
/// makes desktop browsers warning-free. Plain HTTP is the automatic fallback
/// when the certificate stack is unavailable. Requests from this machine
/// itself (loopback or its own IPs) skip the token; LAN devices need it.
/// Best-effort Windows Firewall inbound rule (domain+private) while enabled.
/// Nothing is bound unless the user turns the dashboard on; the token
/// regenerates every start. System-agnostic: every value comes from the live
/// snapshot, nulls stay null - the page shows em-dashes, never invented data.
/// </summary>
public sealed class WebDashboardService : IDisposable
{
    private const string FirewallRule = "Rackster Web Dashboard";
    private const string SslAppId = "{4F8A2C1E-9B3D-4E7A-A5C6-0D2E8F7B9134}";
    private static readonly TimeSpan Cadence = TimeSpan.FromMilliseconds(950);

    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _token = "";
    private int _port;
    private bool _httpsActive;
    private X509Certificate2? _cert;
    private byte[]? _caDer;
    private DateTime _lastPush = DateTime.MinValue;
    private volatile string _latestJson = "{\"warming\":\"up\"}";

    public bool IsRunning { get; private set; }
    public string Url { get; private set; } = "";
    public byte[]? QrPng { get; private set; }
    public string StatusText { get; private set; } = "OFF";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // ---------- lifecycle -------------------------------------------------------

    public bool Start(int port)
    {
        Stop();
        _port = port;
        _token = Guid.NewGuid().ToString("N");
        CacheSelfAddresses();
        string ip = LanIp();

        // HTTPS first (local CA); plain HTTP is the fallback so the dashboard
        // still works when the certificate stack is unavailable.
        WebCertificateService.CertResult cert = WebCertificateService.Ensure(ip);
        DiagReq("cert: ok=" + cert.Ok + " · " + cert.Message);
        _httpsActive = false;
        if (cert.Ok && cert.Leaf is not null)
        {
            _cert = cert.Leaf;
            _caDer = cert.CaDer;
            SslCert(add: true, port, cert.Thumbprint);
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"https://+:{port}/");
                _listener.Start();   // TLS comes from the HTTP.sys sslcert binding
                _httpsActive = true;
            }
            catch
            {
                _httpsActive = false;
                try { _listener?.Close(); } catch { }
                _listener = null;
                SslCert(add: false, port);
            }
        }

        if (!_httpsActive)
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://+:{port}/");
                _listener.Start();
            }
            catch (Exception ex)
            {
                StatusText = "BIND FAILED";
                Url = ex.Message;
                _listener = null;
                return false;
            }
        }

        IsRunning = true;
        string scheme = _httpsActive ? "https" : "http";
        Url = scheme + "://" + ip + ":" + port + "/?k=" + _token;
        QrPng = BuildQr(Url);
        Firewall(add: true, port);
        StatusText = _httpsActive
            ? $"LIVE · HTTPS · {ip}:{port}" + (cert.Message.Length > 0 ? $" · {cert.Message}" : "")
            : $"LIVE · HTTP (no cert) · {ip}:{port}";

        _cts = new CancellationTokenSource();
        CancellationToken ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener!.GetContextAsync().ConfigureAwait(false); }
                catch { break; }   // listener closed
                _ = Task.Run(() => Handle(ctx), ct);
            }
        }, ct);
        return true;
    }

    public void Stop()
    {
        if (_cts is null && _listener is null) { IsRunning = false; return; }
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
        _listener = null;
        _cts = null;
        IsRunning = false;
        if (_httpsActive && _port > 0) SslCert(add: false, _port);
        _httpsActive = false;
        try { _cert?.Dispose(); } catch { }
        _cert = null;
        _caDer = null;
        StatusText = "OFF";
        Url = "";
        QrPng = null;
        if (_port > 0) Firewall(add: false, _port);
    }

    public void Dispose() => Stop();

    // ---------- request handling --------------------------------------------------

    private void Handle(HttpListenerContext ctx)
    {
        try
        {
            string path = ctx.Request.Url?.AbsolutePath ?? "/";
            string key = QueryKey(ctx.Request.Url?.Query ?? "");
            string remote = ctx.Request.RemoteEndPoint?.Address?.ToString() ?? "?";
            bool fromSelf = IsSelf(remote);
            // Evidence for gate debugging: source + path + key LENGTH + hex-ness.
            // A WRONG-LENGTH key can never be the real token, so its value is safe
            // to log (that is how the 3-char mystery keys got identified).
            bool hex = true;
            foreach (char c in key) if (!Uri.IsHexDigit(c)) { hex = false; break; }
            // Log-injection guard (audit 2026-12-16): path and key are
            // attacker-controlled - Uri hands back DECODED paths, so %0d%0a
            // arrives as real CR/LF and would forge log lines, and both are
            // unbounded. Strip control chars + quotes and truncate before they
            // reach web-dashboard.log.
            string pathLog = SanitizeLog(path);
            string keyNote = key.Length != _token.Length ? $" key='{SanitizeLog(key)}'" : "";
            DiagReq($"req {pathLog} from={remote} self={fromSelf} keyLen={key.Length} hex={hex}{keyNote}");
            // The token is the only gate for NON-LOCAL clients; requests from this
            // machine itself (loopback or one of the host's own IPs) skip it - a
            // local process is already trusted, and it removes the copy/paste-token
            // friction for desktop browsers. Wrong keys elsewhere get a bare 403.
            if (!fromSelf && (key.Length != _token.Length || !string.Equals(key, _token, StringComparison.Ordinal)))
            {
                Respond(ctx, 403, "text/plain", "forbidden");
                return;
            }

            switch (path)
            {
                case "/" or "/index.html":
                    Respond(ctx, 200, "text/html; charset=utf-8", PageHtml);
                    break;
                case "/snapshot":
                    Respond(ctx, 200, "application/json; charset=utf-8", _latestJson);
                    break;
                case "/ca" or "/ca.crt":
                    // The public CA certificate (never the key) - a phone that has
                    // not trusted it yet can still fetch it here during setup.
                    if (_caDer is { Length: > 0 })
                        RespondBytes(ctx, 200, "application/x-x509-ca-cert", _caDer, "rackster-ca.cer");
                    else
                        Respond(ctx, 404, "text/plain", "not found");
                    break;
                case "/favicon.ico":
                    Respond(ctx, 204, "image/x-icon", "");
                    break;
                default:
                    Respond(ctx, 404, "text/plain", "not found");
                    break;
            }
        }
        catch
        {
            try { ctx.Response.Abort(); } catch { }
        }
    }

    /// <summary>Pull the ?k= token out of a raw query string (no allocation-heavy
    /// parsing; the query is always tiny).</summary>
    private static string QueryKey(string query)
    {
        if (query.Length < 2) return "";
        foreach (string part in query.TrimStart('?').Split('&'))
        {
            string[] kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "k")
            {
                try { return Uri.UnescapeDataString(kv[1]); }
                catch { return kv[1]; }
            }
        }
        return "";
    }

    private static void Respond(HttpListenerContext ctx, int code, string contentType, string body)
    {
        try
        {
            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = Encoding.UTF8.GetByteCount(body);
            ctx.Response.Headers["Cache-Control"] = "no-store";
            if (body.Length > 0) ctx.Response.OutputStream.Write(Encoding.UTF8.GetBytes(body));
            ctx.Response.Close();
        }
        catch { /* client vanished */ }
    }

    private static void RespondBytes(HttpListenerContext ctx, int code, string contentType, byte[] body, string filename)
    {
        try
        {
            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = contentType;
            ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"{filename}\"";
            ctx.Response.ContentLength64 = body.Length;
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.OutputStream.Write(body);
            ctx.Response.Close();
        }
        catch { /* client vanished */ }
    }

    // ---------- data push (UI thread, 1 Hz throttled) ------------------------------

    /// <summary>Serialize the latest telemetry for /snapshot. Throttled to ~1 Hz;
    /// called from the same tick that feeds SessionLogger/MiniHud.</summary>
    public void Push(SystemSnapshot s, HardwareSnapshot? hw)
    {
        if (!IsRunning) return;
        DateTime now = DateTime.Now;
        if (now - _lastPush < Cadence) return;
        _lastPush = now;
        try
        {
            var gpuList = new List<object?>();
            if (hw?.Gpus is { Count: > 0 } gpus)
            {
                foreach (GpuInfo g in gpus)
                {
                    gpuList.Add(new
                    {
                        name = g.Name,
                        load = g.LoadPercent,
                        temp = g.TempC,
                        clock = g.CoreClockMHz,
                        vram_used_gb = g.VramUsedMB.HasValue ? Math.Round(g.VramUsedMB.Value / 1024.0, 2) : (double?)null,
                        vram_total_gb = g.VramTotalMB.HasValue ? Math.Round(g.VramTotalMB.Value / 1024.0, 1) : (double?)null,
                        power = g.PowerW,
                    });
                }
            }

            var sensorList = new List<object?>();
            if (hw is { Sensors.Count: > 0 })
            {
                foreach (SensorReading x in hw.Sensors)
                {
                    sensorList.Add(new
                    {
                        name = x.Name,
                        cat = x.Category,
                        src = x.Source,
                        v = x.Value,
                        unit = x.Unit,
                    });
                }
            }

            var payload = new Dictionary<string, object?>
            {
                ["t"] = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                ["cpu"] = new
                {
                    pct = Math.Round(s.Cpu.OverallPercent, 1),
                    kernel = Math.Round(s.Cpu.KernelPercent, 1),
                    user = Math.Round(s.Cpu.UserPercent, 1),
                    mhz = Math.Round(s.Cpu.CurrentMhz),
                    temp = hw?.CpuTemperature,
                    power = hw?.CpuPackagePower,
                },
                ["mem"] = new
                {
                    used_gb = Math.Round(s.Memory.UsedBytes / 1073741824.0, 2),
                    pct = Math.Round(s.Memory.UsedPercent, 1),
                    commit_gb = Math.Round(s.Memory.CommitBytes / 1073741824.0, 1),
                    total_gb = Math.Round(s.Memory.TotalBytes / 1073741824.0, 1),
                },
                ["gpus"] = gpuList,
                ["net"] = new
                {
                    sent = Math.Round(s.Network.TotalSentRate),
                    recv = Math.Round(s.Network.TotalReceivedRate),
                },
                ["disk"] = new
                {
                    read_mbps = Math.Round(s.Disk.ReadBytesPerSecond / 1048576.0, 1),
                    write_mbps = Math.Round(s.Disk.WriteBytesPerSecond / 1048576.0, 1),
                    available = s.Disk.CountersAvailable,
                },
                ["dram"] = new
                {
                    bps = Math.Round(s.Bandwidth.TotalBytesPerSecond),
                    live = s.Bandwidth.Live,
                },
                ["self"] = new
                {
                    cpu = Math.Round(s.Self.CpuPercent, 1),
                    ws_mb = Math.Round(s.Self.WorkingSetBytes / 1048576.0),
                    threads = s.Self.Threads,
                },
                ["sensors"] = sensorList,
            };
            _latestJson = JsonSerializer.Serialize(payload, JsonOpts);
        }
        catch
        {
            /* a bad tick never kills the dashboard - last good JSON stays served */
        }
    }

    // ---------- helpers -------------------------------------------------------------

    private static byte[]? BuildQr(string url)
    {
        try
        {
            using var qr = new QRCodeGenerator();
            using QRCodeData data = qr.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            // QRCoder 1.9: GetGraphic(pixelsPerModule, darkTheme) - false = dark
            // modules on transparent background (the settings pad is white).
            // PngByteQRCode is IDisposable in QRCoder 1.6+ (audit 2026-12-16).
            using PngByteQRCode png = new(data);
            return png.GetGraphic(6, false);
        }
        catch
        {
            return null;   // QR is a convenience; the URL text always works
        }
    }

    private static string LanIp()
    {
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
            }
        }
        catch { }
        return "127.0.0.1";
    }

    /// <summary>Is this remote address the host itself? Loopback always; the host's
    /// own unicast IPs are cached and REFRESHED periodically (desktop browsers often
    /// use the LAN IP even when on the same machine - those get the local bypass
    /// too). The refresh matters: a DHCP lease change mid-run would otherwise keep
    /// honoring the old ip for the whole session, and whatever device inherits it
    /// would pass the token-free self bypass (audit 2026-12-16 security).</summary>
    private static HashSet<string>? _selfAddresses;
    private static DateTime _selfCachedAt = DateTime.MinValue;
    private static readonly object _selfGate = new();
    private static void CacheSelfAddresses()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "::1" };
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    set.Add(ua.Address.ToString());
        }
        catch { /* fall back to loopback-only */ }
        lock (_selfGate) { _selfAddresses = set; _selfCachedAt = DateTime.UtcNow; }
    }

    private static bool IsSelf(string? ip)
    {
        if (string.IsNullOrEmpty(ip)) return false;
        if ((DateTime.UtcNow - _selfCachedAt).TotalSeconds >= 60) CacheSelfAddresses();
        lock (_selfGate) return _selfAddresses != null && _selfAddresses.Contains(ip);
    }

    /// <summary>Request-level evidence log (web-dashboard.log): what arrived and
    /// whether the token looked intact - never the token itself.</summary>
    private static string SanitizeLog(string s, int max = 64)
    {
        var buf = new char[Math.Min(s.Length, max)];
        int n = 0;
        for (int i = 0; i < buf.Length; i++)
        {
            char c = s[i];
            if (c >= ' ' && c != '\'') buf[n++] = c;   // drop control chars + quotes
        }
        return new string(buf, 0, n);
    }

    private static void DiagReq(string line)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "web-dashboard.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, DateTime.Now.ToString("O") + "  " + line + Environment.NewLine);
        }
        catch { /* diagnostics are best-effort */ }
    }

    private static string RunNetsh(string args)
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", args)
            { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using Process? p = Process.Start(psi);
            if (p is null) return "(no process)";
            string so = p.StandardOutput.ReadToEnd();
            string se = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } return "(timeout)"; }
            string s = (so + se).Trim();
            return s.Length == 0 ? "(no output)" : s;
        }
        catch (Exception ex) { return "(netsh failed: " + ex.Message + ")"; }
    }

    private static string FirstLine(string s)
    {
        int nl = s.IndexOf('\n');
        string first = (nl >= 0 ? s[..nl] : s).Trim();
        return first.Length == 0 ? s.Trim() : first;
    }

    /// <summary>HTTP.sys TLS binding for the https prefix. Always cleared first
    /// (idempotent across restarts), added only when binding HTTPS. Every step's
    /// netsh output is logged - a silent binding failure cost hours once already.</summary>
    private static void SslCert(bool add, int port, string thumbprint = "")
    {
        DiagReq("sslcert delete: " + FirstLine(RunNetsh($"http delete sslcert ipport=0.0.0.0:{port}")));
        if (add)
        {
            DiagReq("sslcert add: " + FirstLine(RunNetsh($"http add sslcert ipport=0.0.0.0:{port} certhash={thumbprint} appid={SslAppId}")));
            DiagReq("sslcert verify: " + FirstLine(RunNetsh($"http show sslcert ipport=0.0.0.0:{port}")));
        }
    }

    /// <summary>Best-effort inbound firewall rule while the dashboard is enabled
    /// (delete-then-add so an existing all-profiles rule gets re-scoped to
    /// domain+private). The app runs elevated, so this normally succeeds.</summary>
    private static void Firewall(bool add, int port)
    {
        RunNetsh($"advfirewall firewall delete rule name=\"{FirewallRule}\"");
        if (add)
            DiagReq("firewall add: " + FirstLine(RunNetsh($"advfirewall firewall add rule name=\"{FirewallRule}\" dir=in action=allow profile=domain,private protocol=TCP localport={port}")));
    }

    // ---------- the dashboard page (self-contained, no external assets) --------------

    private const string PageHtml = """
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<title>RACKSTER · LIVE</title>
<style>
:root{
--bg:#0a0d12;--card:#0f141b;--line:#1b242e;--hair:#151c25;
--fg:#e8eef4;--mut:#8b98a5;--faint:#5a6672;
--acc:#ff3b30;--ok:#3fb950;--warn:#d29922;--bad:#f85149;
--mono:'Cascadia Mono',Consolas,ui-monospace,monospace;
--sans:'Segoe UI',system-ui,-apple-system,sans-serif}
*{box-sizing:border-box;margin:0;padding:0}
html{-webkit-text-size-adjust:100%}
body{background:var(--bg);color:var(--fg);font:14px/1.5 var(--sans);
padding:20px 18px 28px;max-width:1280px;margin:0 auto}
header{display:flex;align-items:center;gap:12px;margin-bottom:22px}
.mark{font:700 14px/1 var(--sans);letter-spacing:.34em}
.live{display:inline-flex;align-items:center;gap:6px;font:600 9px/1 var(--mono);letter-spacing:.22em;color:var(--mut)}
.dot{width:7px;height:7px;border-radius:50%;background:var(--acc);animation:pulse 2s infinite}
@keyframes pulse{0%,100%{opacity:1}50%{opacity:.35}}
#clk{margin-left:auto;font:500 12px/1 var(--mono);color:var(--mut);font-variant-numeric:tabular-nums}
section{margin-bottom:22px}
.kick{display:flex;align-items:center;gap:12px;margin-bottom:10px}
.kick span{font:600 9.5px/1 var(--mono);letter-spacing:.26em;color:var(--faint);white-space:nowrap}
.kick::after{content:"";flex:1;height:1px;background:var(--line)}
.grid{display:grid;gap:10px}
#sys{grid-template-columns:repeat(auto-fit,minmax(200px,1fr))}
#io{grid-template-columns:repeat(auto-fit,minmax(190px,1fr))}
#sensors{grid-template-columns:repeat(auto-fit,minmax(300px,1fr))}
.card{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:14px;min-width:0}
.card h3,.panel h3{font:600 9.5px/1.3 var(--mono);letter-spacing:.2em;color:var(--mut);
margin-bottom:10px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.card h3 b,.panel h3 b{color:var(--fg);font-weight:600}
.ringwrap{display:flex;justify-content:center;padding:2px 0 10px}
.ring{width:96px;height:96px}
.ring .trk{stroke:var(--line)}
.ring .val{stroke:var(--acc);transition:stroke-dashoffset .6s ease}
.ring text{fill:var(--fg);font:700 20px var(--mono)}
.rows .row{display:flex;justify-content:space-between;align-items:baseline;gap:10px;
padding:5px 0;border-bottom:1px solid var(--hair)}
.rows .row:last-child{border-bottom:none}
.rows .k{color:var(--mut);font-size:10.5px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.rows .v{font:600 11.5px var(--mono);font-variant-numeric:tabular-nums;white-space:nowrap}
.ok{color:var(--ok)}.warn{color:var(--warn)}.bad{color:var(--bad)}.mut{color:var(--faint)}
.io-row{margin-bottom:10px}
.io-row:last-of-type{margin-bottom:0}
.io-val{display:flex;align-items:baseline;gap:7px;margin-bottom:5px}
.io-val .dir{font:600 10px var(--mono);color:var(--faint)}
.io-val .num{font:700 19px/1 var(--mono);font-variant-numeric:tabular-nums}
.bar{height:3px;background:var(--line);border-radius:2px;overflow:hidden}
.bar i{display:block;height:100%;background:var(--fg);opacity:.72;border-radius:2px;transition:width .6s ease}
.scale{font:500 8.5px var(--mono);color:var(--faint);margin-top:8px;letter-spacing:.06em}
.badge{display:inline-flex;align-items:center;gap:6px;font:600 9px var(--mono);letter-spacing:.18em;color:var(--ok)}
.badge .bdot{width:6px;height:6px;border-radius:50%;background:var(--ok)}
.badge.off{color:var(--faint)}.badge.off .bdot{background:var(--faint)}
.panel{background:var(--card);border:1px solid var(--line);border-radius:12px;padding:12px 14px;min-width:0}
.plist{max-height:252px;overflow-y:auto;scrollbar-width:thin;scrollbar-color:var(--line) transparent}
.plist::-webkit-scrollbar{width:5px}
.plist::-webkit-scrollbar-thumb{background:var(--line);border-radius:3px}
.srow{display:flex;justify-content:space-between;gap:10px;padding:4.5px 0;border-bottom:1px solid var(--hair)}
.srow:last-child{border-bottom:none}
.srow .k{color:var(--mut);font-size:11.5px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.srow .k b{color:var(--mut);font:600 9px var(--mono);letter-spacing:.1em;margin-right:7px}
.srow .v{font:600 11.5px var(--mono);font-variant-numeric:tabular-nums;white-space:nowrap}
footer{margin-top:26px;padding-top:12px;border-top:1px solid var(--line);
font:500 9.5px var(--mono);color:var(--faint);letter-spacing:.06em;
display:flex;gap:16px;flex-wrap:wrap}
#err{display:none;background:rgba(248,81,73,.07);border:1px solid rgba(248,81,73,.35);
color:var(--bad);font:600 10.5px var(--mono);letter-spacing:.1em;border-radius:8px;
padding:8px 12px;margin-bottom:14px}
@media (max-width:560px){
body{padding:14px 12px 20px}
#sys{grid-template-columns:repeat(auto-fit,minmax(148px,1fr))}
.ring{width:80px;height:80px}
.mark{letter-spacing:.24em}}
</style>
</head>
<body>
<header>
<span class="mark">RACKSTER</span>
<span class="live"><span class="dot"></span>LIVE</span>
<span id="clk">--:--:--</span>
</header>
<div id="err">CONNECTION LOST — RETRYING</div>
<section><div class="kick"><span>SYSTEM</span></div><div class="grid" id="sys"></div></section>
<section><div class="kick"><span>THROUGHPUT</span></div><div class="grid" id="io"></div></section>
<section><div class="kick"><span>SENSORS</span></div><div class="grid" id="sensors"></div></section>
<footer id="foot"></footer>
<script>
const K=(new URLSearchParams(location.search)).get('k')||'';
const C=2*Math.PI*42;
const $=id=>document.getElementById(id);
const esc=s=>String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const num=(v,d=0)=>v==null?'—':Number(v).toFixed(d);
const fmtB=b=>{if(b==null)return'—';const a=Math.abs(b);
if(a>=1e9)return(b/1e9).toFixed(2)+' GB/s';if(a>=1e6)return(b/1e6).toFixed(1)+' MB/s';
if(a>=1e3)return(b/1e3).toFixed(0)+' KB/s';return b.toFixed(0)+' B/s';};
const tcls=v=>v==null?'mut':v>=80?'bad':v>=65?'warn':'';
function ring(pct){
const p=Math.max(0,Math.min(100,pct||0));
return `<svg class="ring" viewBox="0 0 100 100">
<circle class="trk" cx="50" cy="50" r="42" fill="none" stroke-width="7"/>
<circle class="val" cx="50" cy="50" r="42" fill="none" stroke-width="7" stroke-linecap="round"
stroke-dasharray="${C.toFixed(1)}" stroke-dashoffset="${(C*(1-p/100)-(p===0?1.4:0)).toFixed(1)}" transform="rotate(-90 50 50)"/>
<text x="50" y="57" text-anchor="middle">${Math.round(p)}<tspan font-size="11" fill="#8b98a5">%</tspan></text></svg>`;}
const row=(k,v,cls)=>`<div class="row"><span class="k">${esc(k)}</span><span class="v ${cls||''}">${v}</span></div>`;
const ioRow=(dir,valText,frac)=>`<div class="io-row"><div class="io-val"><span class="dir">${dir}</span>
<span class="num">${valText}</span></div>
<div class="bar"><i style="width:${(Math.max(0,Math.min(1,frac))*100).toFixed(1)}%"></i></div></div>`;
function render(d){
// ---- SYSTEM ----
let h='';
h+=`<div class="card"><h3><b>CPU</b> · LOAD</h3><div class="ringwrap">${ring(d.cpu.pct)}</div>
<div class="rows">${row('CLOCK',num(d.cpu.mhz)+' MHz')}${row('TEMP',num(d.cpu.temp,1)+' °C',tcls(d.cpu.temp))}
${row('POWER',num(d.cpu.power,1)+' W')}${row('KERNEL · USER',num(d.cpu.kernel,1)+'% · '+num(d.cpu.user,1)+'%')}</div></div>`;
(d.gpus||[]).forEach((g,i)=>{
h+=`<div class="card"><h3><b>GPU ${i}</b> · ${esc((g.name||'').replace(/^NVIDIA GeForce /,'').slice(0,20))}</h3>
<div class="ringwrap">${ring(g.load)}</div>
<div class="rows">${row('TEMP',num(g.temp,0)+' °C',tcls(g.temp))}${row('CLOCK',num(g.clock)+' MHz')}
${row('VRAM',g.vram_used_gb!=null?num(g.vram_used_gb,1)+' / '+num(g.vram_total_gb,1)+' GB':'—')}
${row('POWER',num(g.power,0)+' W')}</div></div>`;});
h+=`<div class="card"><h3><b>MEMORY</b> · USED</h3><div class="ringwrap">${ring(d.mem.pct)}</div>
<div class="rows">${row('USED',num(d.mem.used_gb,1)+' GB')}${row('TOTAL',num(d.mem.total_gb,1)+' GB')}
${row('COMMIT',num(d.mem.commit_gb,1)+' GB')}</div></div>`;
$('sys').innerHTML=h;
// ---- THROUGHPUT ----
h='';
h+=`<div class="card"><h3><b>NETWORK</b></h3>
${ioRow('▼',fmtB(d.net.recv),d.net.recv/100e6)}
${ioRow('▲',fmtB(d.net.sent),d.net.sent/100e6)}
<div class="scale">BAR FULL = 100 MB/s</div></div>`;
h+=`<div class="card"><h3><b>DISK</b></h3>${d.disk.available?
ioRow('▼',num(d.disk.read_mbps,1)+' MB/s',d.disk.read_mbps/500)+
ioRow('▲',num(d.disk.write_mbps,1)+' MB/s',d.disk.write_mbps/500)+
'<div class="scale">BAR FULL = 500 MB/s</div>':'<div class="scale">COUNTERS UNAVAILABLE</div>'}</div>`;
h+=`<div class="card"><h3><b>DRAM BANDWIDTH</b></h3>
<div class="io-val"><span class="num" style="font-size:22px">${d.dram.live?fmtB(d.dram.bps):'—'}</span></div>
<div style="margin-top:10px"><span class="badge ${d.dram.live?'':'off'}"><span class="bdot"></span>${d.dram.live?'LIVE · ETW PMC':'UNAVAILABLE'}</span></div></div>`;
$('io').innerHTML=h;
// ---- SENSORS (grouped, hottest first, zero-RPM last) ----
const sensors=d.sensors||[];
const temps=sensors.filter(s=>s.cat==='Temperature'&&s.v!=null).sort((a,b)=>b.v-a.v);
const fans=sensors.filter(s=>s.cat==='Fan').sort((a,b)=>(b.v||0)-(a.v||0));
h='';
if(temps.length)h+=`<div class="panel"><h3><b>TEMPERATURES</b> · °C</h3><div class="plist">${temps.map(t=>
`<div class="srow"><span class="k"><b>${esc((t.src||'').slice(0,4).toUpperCase())}</b>${esc(t.name)}</span><span class="v ${tcls(t.v)}">${num(t.v,1)}</span></div>`).join('')}</div></div>`;
if(fans.length)h+=`<div class="panel"><h3><b>FANS</b> · RPM</h3><div class="plist">${fans.map(f=>
`<div class="srow"><span class="k"><b>${esc((f.src||'').slice(0,4).toUpperCase())}</b>${esc(f.name)}</span><span class="v ${f.v===0?'mut':''}">${num(f.v)}</span></div>`).join('')}</div></div>`;
$('sensors').innerHTML=h||'<div class="scale">NO SENSORS EXPOSED ON THIS MACHINE</div>';
// ---- FOOTER ----
$('foot').innerHTML=`<span>RACKSTER ${num(d.self.cpu,1)}%</span><span>${num(d.self.ws_mb)} MB</span><span>${d.self.threads} THREADS</span><span style="margin-left:auto">SESSION ${esc(d.t)}</span>`;
$('clk').textContent=d.t||'';
$('err').style.display='none';
}
async function tick(){
try{
const r=await fetch('snapshot?k='+encodeURIComponent(K),{cache:'no-store'});
if(!r.ok)throw new Error(r.status);
render(await r.json());
}catch(e){$('err').style.display='block';}
}
setInterval(tick,1000);tick();
</script>
</body>
</html>
""";
}