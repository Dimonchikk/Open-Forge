// Open Forge — відкрити посилання або папку системною програмою (браузером, Провідником).
using System.Diagnostics;

namespace OpenForge.App;

public static class Launcher
{
    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Немає програми для цього типу посилань — нічого не робимо.
        }
    }
}
