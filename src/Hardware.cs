using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WriteWatch;

public record Device(int Index, Shot Info);
public record Counter(string Name, long Write, long Read);
public static class Hardware
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, int share, nint sa, int creation, int flags, nint template);
    [DllImport("kernel32", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[]? input, int len, [Out] byte[] output, int size, out int returned, nint overlapped);

    public static List<Counter> Counters()
    {
        using var q = new ManagementObjectSearcher("SELECT Name, DiskWriteBytesPersec, DiskReadBytesPersec FROM Win32_PerfRawData_PerfDisk_PhysicalDisk");
        using var set = q.Get();
        var items = new List<Counter>();
        foreach (ManagementObject d in set)
            using (d)
            {
                var name = d["Name"].ToString()!;
                if (int.TryParse(name.Split(' ')[0], out _) && d["DiskWriteBytesPersec"] != null && d["DiskReadBytesPersec"] != null)
                    items.Add(new(name, Convert.ToInt64(d["DiskWriteBytesPersec"]), Convert.ToInt64(d["DiskReadBytesPersec"])));
            }
        if (items.Count == 0) throw new IOException("Нет счётчиков PhysicalDisk");
        return items;
    }
    public static List<Device> Read()
    {
        var result = new List<Device>();
        using var query = new ManagementObjectSearcher("SELECT Model, Index, SerialNumber, Size FROM Win32_DiskDrive");
        using var set = query.Get();
        foreach (ManagementObject d in set)
            using (d)
            {
                int i = Convert.ToInt32(d["Index"]);
                if (d["Size"] == null) continue;
                var m = new Dictionary<string, double>();
                string path = @"\\.\PhysicalDrive" + i;
                using var h = CreateFile(path, 0, 3, 0, 3, 0, 0);
                var driver = new byte[1024];
                if (!h.IsInvalid && DeviceIoControl(h, 0x2D1400, new byte[12], 12, driver, driver.Length, out int n, 0) && n >= 32)
                {
                    var bus = BitConverter.ToInt32(driver, 28);
                    if (bus == 17) ReadNvme(h, m);
                    else if (bus is 3 or 11) ReadAta(path, i, m);
                }
                var now = DateTimeOffset.Now;
                var shot = Shot.Make(Environment.MachineName, "", d["Model"]?.ToString()?.Trim() ?? "", d["SerialNumber"]?.ToString()?.Trim() ?? "",
                    Convert.ToInt64(d["Size"]), now, m.Count == 0 ? "DISK" : "SMART", m, now.Ticks + "-" + i);
                result.Add(new(i, shot));
            }
        return result.OrderBy(d => d.Index).ToList();
    }

    // STORAGE_PROTOCOL_SPECIFIC_DATA. Query SMART / Health log page 02h only.
    static void ReadNvme(SafeFileHandle h, Dictionary<string, double> m)
    {
        foreach (int property in new[] { 50, 49 })
        {
            var input = new byte[560]; var output = new byte[560];
            int[] fields = [property, 0, 3, 2, 2, 0, 40, 512];
            Buffer.BlockCopy(fields, 0, input, 0, fields.Length * 4);
            if (!DeviceIoControl(h, 0x2D1400, input, input.Length, output, output.Length, out int n, 0) || n < 560 ||
                BitConverter.ToInt32(output, 24) != 40 || BitConverter.ToInt32(output, 28) < 512) continue;
            var b = output[48..];
            if (b.All(v => v == 0) || b.All(v => v == 255)) continue;
            m["critical"] = b[0];
            int temp = BitConverter.ToUInt16(b, 1) - 273;
            if (temp is > -80 and < 200) m["temp"] = temp;
            m["spare"] = b[3]; m["threshold"] = b[4]; m["wear"] = b[5];
            int off = 32;
            foreach (string key in new[] { "dur", "duw", "", "", "", "cycles", "hours", "unsafe", "media", "log" })
            {
                if (key != "") m[key] = (double)new System.Numerics.BigInteger(b.AsSpan(off, 16), true);
                off += 16;
            }
            return;
        }
    }
    static void ReadAta(string path, int i, Dictionary<string, double> m)
    {
        // SMART_RCV_DRIVE_DATA, READ DATA only. Never enable SMART or issue a write.
        using var h = CreateFile(path, 0xC0000000, 3, 0, 3, 0, 0);
        if (h.IsInvalid || i > 255) return;
        var req = new byte[32]; var outp = new byte[528];
        byte[] fields = [0, 2, 0, 0, 0xD0, 1, 1, 0x4F, 0xC2, (byte)(0xA0 | ((i & 1) << 4)), 0xB0, 0, (byte)i];
        fields.CopyTo(req, 0);
        if (!DeviceIoControl(h, 0x7C088, req, req.Length, outp, outp.Length, out var n, 0) || n < 528 || outp[4] != 0 || outp.Skip(16).Sum(x => (int)x) % 256 != 0) return;
        for (int offset = 18; offset < 378; offset += 12)
            History.Attribute(m, outp[offset], BitConverter.ToInt64(outp, offset + 5) & 0xffffffffffff);
    }
}
