using System.Runtime.InteropServices;
using Microsoft.Win32;
using Rackster.App.Models;
using Rackster.App.Native;

namespace Rackster.App.Services;

public sealed class SystemInfoService
{
    private const uint SmbiosSignature = 0x52534D42; // 'RSMB'

    public SystemFacts Read()
    {
        string cpuName = "";
        string vendor = "";
        uint mhz = 0;
        string identifier = "";

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpuName = key?.GetValue("ProcessorNameString") as string ?? "";
            vendor = key?.GetValue("VendorIdentifier") as string ?? "";
            object? mhzValue = key?.GetValue("~MHz");
            if (mhzValue is int i) mhz = (uint)i;
            identifier = key?.GetValue("Identifier") as string ?? "";
        }
        catch
        {
            // Registry access can fail under unusual policy; continue with defaults.
        }

        if (string.IsNullOrWhiteSpace(cpuName))
            cpuName = "Unknown CPU";

        int logical = Environment.ProcessorCount;
        int physical = ReadPhysicalCoreCount();

        var modules = ReadMemoryModules();
        ulong total = modules.Aggregate(0UL, (sum, m) => sum + (ulong)Math.Max(0, m.SizeBytes));

        return new SystemFacts
        {
            CpuName = cpuName.Trim(),
            CpuVendor = vendor.Trim(),
            PhysicalCores = physical,
            LogicalProcessors = logical,
            NominalMhz = mhz,
            OsDescription = RuntimeInformation.OSDescription,
            MachineName = Environment.MachineName,
            UserName = Environment.UserName,
            IsElevated = ElevationService.IsElevated,
            TotalMemoryBytes = total,
            MemoryModules = modules
        };
    }

    private static int ReadPhysicalCoreCount()
    {
        try
        {
            uint length = 0;
            NativeMethods.GetLogicalProcessorInformation(IntPtr.Zero, ref length);
            if (length == 0) return Environment.ProcessorCount;

            IntPtr buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!NativeMethods.GetLogicalProcessorInformation(buffer, ref length))
                    return Environment.ProcessorCount;

                int count = 0;
                for (int offset = 0; offset + 12 <= length; offset += 32)
                {
                    int relationship = Marshal.ReadInt32(IntPtr.Add(buffer, offset + 8));
                    if (relationship == 0) count++;
                }
                return Math.Max(1, count);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return Environment.ProcessorCount;
        }
    }

    public static IReadOnlyList<MemoryModuleInfo> ReadMemoryModules()
    {
        var result = new List<MemoryModuleInfo>();
        try
        {
            uint needed = NativeMethods.GetSystemFirmwareTable(SmbiosSignature, 0, null, 0);
            if (needed == 0) return result;

            var raw = new byte[needed];
            uint written = NativeMethods.GetSystemFirmwareTable(SmbiosSignature, 0, raw, needed);
            if (written == 0 || written < 8) return result;

            // SMBIOS Structure Table header: offset 4 = table length (WORD), offset 6 = structure count (WORD).
            // Reading 4 bytes here would fold the structure count into the length and corrupt the bound.
            int tableLength = BitConverter.ToUInt16(raw, 4);
            int start = 8;
            int end = Math.Min(raw.Length, start + tableLength);

            int offset = start;
            while (offset + 4 < end)
            {
                byte type = raw[offset];
                byte formattedLength = raw[offset + 1];
                if (formattedLength < 4) break;

                int structStart = offset;
                int formattedEnd = offset + formattedLength;

                if (type == 17)
                {
                    var strings = ReadStringTable(raw, formattedEnd, end);
                    var module = ParseMemoryDevice(raw, structStart, formattedLength, strings);
                    if (module != null && module.SizeBytes > 0)
                        result.Add(module);
                }

                offset = SkipStructure(raw, formattedEnd, end);
                if (offset <= 0) break;
            }
        }
        catch
        {
            // A malformed or unsupported SMBIOS table should degrade to an empty list.
        }
        return result;
    }

    private static MemoryModuleInfo? ParseMemoryDevice(byte[] raw, int start, int length, IReadOnlyList<string> strings)
    {
        if (length < 0x16) return null;

        int sizeMb = ReadU16(raw, start + 0x0C);
        ulong sizeBytes;
        if (sizeMb == 0xFFFF && length >= 0x20)
        {
            // SMBIOS Type 17 "Extended Size" (offset 1Ch) is expressed in KILOBYTES.
            uint ext = ReadU32(raw, start + 0x1C);
            sizeBytes = (ulong)ext * 1024UL;
        }
        else
        {
            if (sizeMb <= 0) return null;
            sizeBytes = (ulong)sizeMb * 1024UL * 1024UL;
        }

        int speed = ReadU16(raw, start + 0x15);
        int configured = length >= 0x22 ? ReadU16(raw, start + 0x20) : speed;
        int dataWidth = ReadU16(raw, start + 0x0A);
        int totalWidth = ReadU16(raw, start + 0x08);
        int typeCode = length > 0x12 ? raw[start + 0x12] : 0;

        return new MemoryModuleInfo
        {
            Locator = GetString(strings, length > 0x10 ? raw[start + 0x10] : 0),
            Bank = GetString(strings, length > 0x11 ? raw[start + 0x11] : 0),
            SizeBytes = (long)sizeBytes,
            SpeedMtps = speed,
            ConfiguredSpeedMtps = configured == 0 ? speed : configured,
            MemoryType = MemoryTypeName(typeCode),
            Manufacturer = GetString(strings, length > 0x17 ? raw[start + 0x17] : 0),
            PartNumber = GetString(strings, length > 0x1A ? raw[start + 0x1A] : 0),
            DataWidth = dataWidth,
            TotalWidth = totalWidth
        };
    }

    private static IReadOnlyList<string> ReadStringTable(byte[] raw, int pos, int end)
    {
        var strings = new List<string>();
        while (pos < end)
        {
            if (raw[pos] == 0 && pos + 1 < end && raw[pos + 1] == 0)
                break;
            int start = pos;
            while (pos < end && raw[pos] != 0) pos++;
            if (pos > start)
                strings.Add(System.Text.Encoding.ASCII.GetString(raw, start, pos - start));
            else
                strings.Add("");
            pos++;
        }
        return strings;
    }

    private static int SkipStructure(byte[] raw, int formattedEnd, int end)
    {
        int pos = formattedEnd;
        while (pos < end)
        {
            if (raw[pos] == 0 && pos + 1 < end && raw[pos + 1] == 0)
                return pos + 2;
            pos++;
        }
        return -1;
    }

    private static string GetString(IReadOnlyList<string> strings, int index)
    {
        if (index <= 0 || index > strings.Count) return "";
        return strings[index - 1];
    }

    private static int ReadU16(byte[] raw, int offset)
    {
        if (offset + 2 > raw.Length) return 0;
        return raw[offset] | (raw[offset + 1] << 8);
    }

    private static uint ReadU32(byte[] raw, int offset)
    {
        if (offset + 4 > raw.Length) return 0;
        return (uint)(raw[offset] | (raw[offset + 1] << 8) | (raw[offset + 2] << 16) | (raw[offset + 3] << 24));
    }

    private static string MemoryTypeName(int code) => code switch
    {
        0x01 => "Other",
        0x02 => "Unknown",
        0x03 => "DRAM",
        0x04 => "EDRAM",
        0x05 => "VRAM",
        0x06 => "SRAM",
        0x07 => "RAM",
        0x08 => "ROM",
        0x09 => "Flash",
        0x0A => "EEPROM",
        0x0B => "FEPROM",
        0x0C => "EPROM",
        0x0D => "CDRAM",
        0x0E => "3DRAM",
        0x0F => "SDRAM",
        0x10 => "SGRAM",
        0x11 => "RDRAM",
        0x12 => "DDR",
        0x13 => "DDR2",
        0x14 => "DDR2 FB-DIMM",
        0x18 => "DDR3",
        0x19 => "FBD2",
        0x1A => "DDR4",
        0x1B => "LPDDR",
        0x1C => "LPDDR2",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x1F => "Logical non-volatile device",
        0x20 => "HBM",
        0x21 => "HBM2",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        0x24 => "HBM3",
        _ => "Unknown"
    };

    public static double TheoreticalPeakBytesPerSecond(IReadOnlyList<MemoryModuleInfo> modules)
    {
        if (modules.Count == 0) return 0;
        var channels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in modules)
        {
            string key = ChannelKey(m);
            int speed = m.ConfiguredSpeedMtps > 0 ? m.ConfiguredSpeedMtps : m.SpeedMtps;
            if (!channels.TryGetValue(key, out int existing) || speed > existing)
                channels[key] = speed;
        }

        double total = 0;
        foreach (int speed in channels.Values)
            total += speed * 8.0 * 1_000_000.0; // MT/s * 8 bytes per 64-bit channel
        return total;
    }

    private static string ChannelKey(MemoryModuleInfo m)
    {
        string bank = m.Bank.Trim();
        if (bank.Length > 0)
        {
            int idx = bank.IndexOf("channel", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string tail = bank[(idx + 7)..].Trim();
                if (tail.Length > 0) return "ch:" + tail[0];
            }
            if (bank.StartsWith("BANK", StringComparison.OrdinalIgnoreCase) ||
                bank.StartsWith("Bank", StringComparison.OrdinalIgnoreCase))
                return bank;
            return bank;
        }
        string loc = m.Locator.Trim();
        int dash = loc.IndexOf('-');
        return dash > 0 ? loc[..dash] : loc;
    }
}
