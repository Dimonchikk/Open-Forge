// Open Forge — що за ПК: оперативна пам'ять, потоки процесора, відеокарта та її відеопам'ять.
// Від цього залежать рекомендації моделей: що влазить у відеопам'ять — швидко, частково в RAM — повільніше.
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OpenForge.Core.Hardware;

public sealed record PcSpecs(string GpuName, double VramGb, double RamGb, int Threads);

public static class HardwareInfo
{
    [StructLayout(LayoutKind.Sequential)]
    internal sealed class MemoryStatusEx
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

    const double Gb = 1073741824.0;
    static readonly Lazy<PcSpecs> Cached = new(DetectNow, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Характеристики ПК (визначаються один раз; перший виклик — кілька сотень мс, краще з фонового потоку).</summary>
    public static PcSpecs Specs => Cached.Value;

    /// <summary>Характеристики, якщо їх уже визначено (без очікування), інакше null.</summary>
    public static PcSpecs? SpecsIfReady => Cached.IsValueCreated ? Cached.Value : null;

    static PcSpecs DetectNow()
    {
        double ram = 0;
        var m = new MemoryStatusEx();
        if (GlobalMemoryStatusEx(m)) ram = m.TotalPhys / Gb;
        var (gpu, vram) = DetectGpu();
        return new PcSpecs(gpu, vram, ram, Environment.ProcessorCount);
    }

    // Обсяг відеопам'яті: WMI (AdapterRAM) обрізаний до 4 ГБ, тому спершу беремо 64-бітне значення з реєстру драйвера.
    static (string Name, double Vram) DetectGpu()
    {
        string name = "";
        double vram = 0;
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null)
                foreach (string sub in cls.GetSubKeyNames().Where(s => s.Length == 4))
                {
                    using var k = cls.OpenSubKey(sub);
                    double gb = k?.GetValue("HardwareInformation.qwMemorySize") switch
                    {
                        long l => l / Gb,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0) / Gb,
                        _ => 0,
                    };
                    if (gb > vram)
                    {
                        vram = gb;
                        name = Convert.ToString(k?.GetValue("DriverDesc")) ?? "";
                    }
                }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Немає доступу до реєстру драйвера — спробуємо WMI.
        }
        if (vram > 0) return (name, vram);
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject o in s.Get())
                using (o)
                {
                    double gb = Convert.ToUInt64(o["AdapterRAM"] ?? 0UL) / Gb;
                    if (gb > vram)
                    {
                        vram = gb;
                        name = Convert.ToString(o["Name"]) ?? "";
                    }
                }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // WMI недоступний — лишаємо «невідома відеокарта».
        }
        return (name, vram);
    }
}
