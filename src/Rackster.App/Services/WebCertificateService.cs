using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Rackster.App.Services;

/// <summary>
/// Local CA + leaf certificate management for the HTTPS web dashboard
/// (Phase 6b - phone pairing through iOS 18.2+'s HTTPS-Only gate).
///
/// Everything is generated on this machine under %LocalAppData%\Rackster\webcert:
///   rackster-ca.pfx / rackster-ca.cer - the CA (10-year; the .cer DER file is
///       what a phone installs once: profile -> Certificate Trust -> full trust)
///   rackster-leaf.pfx / san.txt       - the server cert (365-day; SAN covers
///       the current LAN IP + 127.0.0.1 + localhost)
///
/// The CA is added to this PC's Trusted Root store so desktop browsers connect
/// without warnings (the app runs elevated; reversible via certmgr.msc).
/// The leaf regenerates automatically when it expires within 30 days OR the
/// current LAN IP is missing from its SAN list (DHCP changes) - the CA, and any
/// phone that already trusts it, survives every regeneration.
/// Purely managed .NET APIs - no external tools, nothing machine-specific.
/// </summary>
public static class WebCertificateService
{
    public sealed class CertResult
    {
        public bool Ok;
        public string Message = "";
        public X509Certificate2? Leaf;      // includes the private key (HttpListener needs it)
        public string Thumbprint = "";
        public string CaCerPath = "";
        public byte[]? CaDer;
    }

    private const string Pwd = "rackster";

    /// <summary>HTTP.sys (SYSTEM) must be able to read the server key: load the leaf
    /// PFX with MACHINE key-storage flags. The .NET default is user-context keys,
    /// which the TLS stack cannot see (Schannel 36870 + binding 0xC000005F, proven
    /// 2026-12-10 via the System event log).</summary>
    private static X509Certificate2 LoadLeafPfx(string path) =>
        X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(path), Pwd,
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.Exportable);

    private static void Diag(string line)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "web-dashboard.log");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, DateTime.Now.ToString("O") + "  cert: " + line + Environment.NewLine);
        }
        catch { /* diagnostics are best-effort */ }
    }

    public static CertResult Ensure(string lanIp)
    {
        var result = new CertResult();
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Rackster", "webcert");
            Directory.CreateDirectory(dir);
            string caPfx = Path.Combine(dir, "rackster-ca.pfx");
            string caCer = Path.Combine(dir, "rackster-ca.cer");
            string leafPfx = Path.Combine(dir, "rackster-leaf.pfx");
            string sanFile = Path.Combine(dir, "san.txt");

            // --- CA: load (or create when missing / near expiry) ---------------
            X509Certificate2? ca = null;
            if (File.Exists(caPfx))
            {
                try
                {
                    ca = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(caPfx), Pwd);
                    if (ca.NotAfter < DateTime.Now.AddMonths(6))
                    {
                        ca.Dispose();
                        ca = null;
                    }
                }
                catch { ca = null; }
            }
            if (ca is null)
            {
                using RSA caRsa = RSA.Create(2048);
                var req = new CertificateRequest(
                    "CN=Rackster Local CA, O=Rabster Lab", caRsa,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(
                    X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                using X509Certificate2 selfSigned = req.CreateSelfSigned(
                    DateTime.Now.AddDays(-1), DateTime.Now.AddYears(10));
                // CreateSelfSigned returns the cert WITH the key already associated -
                // CopyWithPrivateKey throws "already has an associated private key" on
                // it. Load the public-only bytes, then attach the key for export.
                // (Proven step-by-step during development.)
                using (var caPub = new X509Certificate2(selfSigned.RawData))
                    File.WriteAllBytes(caPfx, caPub.CopyWithPrivateKey(caRsa)
                        .Export(X509ContentType.Pfx, Pwd));
                File.WriteAllBytes(caCer, selfSigned.RawData);   // DER - this is the phone file
                ca = X509CertificateLoader.LoadPkcs12(File.ReadAllBytes(caPfx), Pwd);
            }

            // --- Leaf: load, or recreate when stale / SAN missing the IP -------
            bool needLeaf = true;
            X509Certificate2? leaf = null;
            if (File.Exists(leafPfx))
            {
                try
                {
                    leaf = LoadLeafPfx(leafPfx);
                    // Exact token match: plain Contains() let "192.168.1.1"
                    // match inside "192.168.1.10,..." and reuse a leaf whose
                    // SAN never carried the new IP (audit 2026-12-16). An
                    // empty lanIp must never "match" everything either.
                    string sans = File.Exists(sanFile) ? File.ReadAllText(sanFile) : "";
                    bool sanHasIp = lanIp.Length > 0 && sans
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Contains(lanIp, StringComparer.Ordinal);
                    needLeaf = leaf.NotAfter < DateTime.Now.AddDays(30) || !sanHasIp;
                    if (needLeaf) { leaf.Dispose(); leaf = null; }
                }
                catch { leaf = null; needLeaf = true; }
            }
            if (leaf is null)
            {
                using RSA leafRsa = RSA.Create(2048);
                var req = new CertificateRequest(
                    $"CN={lanIp}", leafRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var san = new SubjectAlternativeNameBuilder();
                if (IPAddress.TryParse(lanIp, out IPAddress? ip)) san.AddIpAddress(ip);
                san.AddIpAddress(IPAddress.Loopback);
                san.AddDnsName("localhost");
                req.CertificateExtensions.Add(san.Build());
                req.CertificateExtensions.Add(new X509KeyUsageExtension(
                    X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                    new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));   // serverAuth
                // Create() rejects a null serial on this runtime - generate a random
                // positive one (convention: high bit clear).
                byte[] serial = RandomNumberGenerator.GetBytes(8);
                serial[0] &= 0x7F;
                using X509Certificate2 issued = req.Create(
                    ca, DateTime.Now.AddDays(-1), DateTime.Now.AddDays(365), serial);
                using (var leafPub = new X509Certificate2(issued.RawData))
                    File.WriteAllBytes(leafPfx, leafPub.CopyWithPrivateKey(leafRsa)
                        .Export(X509ContentType.Pfx, Pwd));
                File.WriteAllText(sanFile, $"{lanIp},127.0.0.1,localhost");
                leaf = LoadLeafPfx(leafPfx);
            }

            // --- HTTP.sys needs the leaf (with a SYSTEM-readable key) in the machine My store --
            try
            {
                using var myStore = new X509Store(StoreName.My, StoreLocation.LocalMachine);
                myStore.Open(OpenFlags.ReadWrite);
                // Purge stale copies of this server cert first: an older entry whose
                // key lives in user context would fail the TLS binding all over again
                // even after the MachineKeySet fix.
                // Narrow purge: subject alone could match an unrelated server
                // cert that happens to share CN={lanIp}; require our own CA as
                // issuer so only Rackster-issued leaves for this IP are removed
                // (audit 2026-12-16).
                var stale = myStore.Certificates.Where(c =>
                    c.Subject == $"CN={lanIp}" &&
                    c.Issuer.Contains("Rackster Local CA", StringComparison.Ordinal)).ToList();
                foreach (X509Certificate2 old in stale)
                {
                    try { myStore.Remove(old); } catch { }
                }
                myStore.Add(leaf);
                myStore.Close();
                Diag($"leaf store install: ok (stale removed={stale.Count})");
            }
            catch (Exception ex)
            {
                Diag("leaf store install FAILED: " + ex.Message);
            }

            // --- Desktop trust: install the CA into LocalMachine Root ----------
            string installMsg = "";
            try
            {
                using var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
                store.Open(OpenFlags.ReadWrite);
                bool present = store.Certificates.Any(c =>
                    string.Equals(c.Thumbprint, ca.Thumbprint, StringComparison.OrdinalIgnoreCase));
                if (!present)
                {
                    store.Add(ca);
                    installMsg = "CA added to this PC's Trusted Root";
                }
                store.Close();
            }
            catch (Exception ex)
            {
                installMsg = "root-store install failed: " + ex.Message;
            }

            result.Ok = true;
            result.Leaf = leaf;
            result.Thumbprint = leaf.Thumbprint;
            result.CaCerPath = caCer;
            result.CaDer = File.Exists(caCer) ? File.ReadAllBytes(caCer) : ca.RawData;
            result.Message = installMsg;
        }
        catch (Exception ex)
        {
            result.Message = ex.Message;
        }
        return result;
    }
}