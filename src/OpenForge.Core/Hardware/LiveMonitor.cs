// Open Forge — навантаження ПК наживо: процесор, оперативна пам'ять, відеокарта, відеопам'ять.
// Без сторонніх програм: процесор — GetSystemTimes, пам'ять — GlobalMemoryStatusEx,
// відеокарта NVIDIA — nvml.dll (ставиться з драйвером); інші відеокарти — лічильники Windows «GPU Engine».
// Sample() викликати з фонового потоку раз на 1–2 секунди.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenForge.Core.Hardware;

/// <summary>Знімок навантаження. Відсотки: -1 — невідомо.</summary>
public readonly record struct LoadSample(
    double Cpu, double Ram, double RamUsedGb, double RamTotalGb, double Gpu, double Vram, double VramUsedGb, double VramTotalGb);

public sealed class LiveMonitor : IDisposable
{
    const double Gb = 1073741824.0;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct NvMem { public ulong Total, Free, Used; }
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvUtil util);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvMem mem);

    long lastIdle, lastTotal;
    int nvState;          // 0 — не пробували, 1 — працює, -1 — немає
    IntPtr nvDevice;
    int counterState;     // 0 — не пробували, 1 — працює, -1 — недоступні
    DateTime nextScan;
    PerformanceCounter[] engines = Array.Empty<PerformanceCounter>();
    PerformanceCounter[] memory = Array.Empty<PerformanceCounter>();

    double cpu = -1, gpu = -1, vram = -1, vramUsed, vramTotal;

    /// <summary>Зняти нові показники.</summary>
    public LoadSample Sample()
    {
        SampleCpu();
        var (ram, ramUsed, ramTotal) = SampleRam();
        if (!SampleNvidia()) SampleCounters();
        return new LoadSample(cpu, ram, ramUsed, ramTotal, gpu, vram, vramUsed, vramTotal);
    }

    void SampleCpu()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) return;
        long total = kernel + user;   // kernel уже містить idle
        long dTotal = total - lastTotal, dIdle = idle - lastIdle;
        if (lastTotal != 0 && dTotal > 0) cpu = Math.Clamp(100.0 * (dTotal - dIdle) / dTotal, 0, 100);
        lastIdle = idle;
        lastTotal = total;
    }

    static (double Percent, double Used, double Total) SampleRam()
    {
        var m = new HardwareInfo.MemoryStatusEx();
        if (!HardwareInfo.GlobalMemoryStatusEx(m) || m.TotalPhys == 0) return (-1, 0, 0);
        double total = m.TotalPhys / Gb, used = (m.TotalPhys - m.AvailPhys) / Gb;
        return (100 * used / total, used, total);
    }

    bool SampleNvidia()
    {
        if (nvState < 0) return false;
        try
        {
            if (nvState == 0)
            {
                if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out nvDevice) != 0)
                {
                    nvState = -1;
                    return false;
                }
                nvState = 1;
            }
            if (nvmlDeviceGetUtilizationRates(nvDevice, out var u) == 0) gpu = Math.Min(100, u.Gpu);
            if (nvmlDeviceGetMemoryInfo(nvDevice, out var m) == 0 && m.Total > 0)
            {
                vramTotal = m.Total / Gb;
                vramUsed = m.Used / Gb;
                vram = 100 * vramUsed / vramTotal;
            }
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            nvState = -1;   // не NVIDIA або старий драйвер
            return false;
        }
    }

    void SampleCounters()
    {
        if (counterState < 0) return;
        try
        {
            if (DateTime.UtcNow >= nextScan)   // процеси на відеокарті змінюються — перечитуємо список раз на 10 с
            {
                nextScan = DateTime.UtcNow.AddSeconds(10);
                DisposeCounters();
                engines = new PerformanceCounterCategory("GPU Engine").GetInstanceNames()
                    .Where(n => n.EndsWith("engtype_3D", StringComparison.Ordinal))
                    .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, true)).ToArray();
                memory = new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames()
                    .Select(n => new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", n, true)).ToArray();
                foreach (var c in engines) Read(c);   // перше значення лічильника завжди 0
                counterState = 1;
                return;
            }
            gpu = Math.Min(100, engines.Sum(Read));
            double used = memory.Select(Read).DefaultIfEmpty(0).Max();
            vramTotal = HardwareInfo.Specs.VramGb;
            vramUsed = used / Gb;
            vram = vramTotal > 0 ? Math.Min(100, 100 * vramUsed / vramTotal) : -1;
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            counterState = -1;   // лічильники вимкнені в системі
        }
    }

    // Процес міг завершитися між оновленнями списку — такий лічильник просто дає 0.
    static double Read(PerformanceCounter c)
    {
        try { return c.NextValue(); }
        catch (InvalidOperationException) { return 0; }
    }

    void DisposeCounters()
    {
        foreach (var c in engines) c.Dispose();
        foreach (var c in memory) c.Dispose();
    }

    public void Dispose() => DisposeCounters();
}
