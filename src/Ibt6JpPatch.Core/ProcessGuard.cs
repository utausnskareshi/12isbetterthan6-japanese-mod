using System.Diagnostics;

namespace Ibt6JpPatch.Core;

public static class ProcessGuard
{
    /// <summary>True when the game (12ibt6.exe) is running; files must not be replaced while it holds them.</summary>
    public static bool IsGameRunning()
    {
        var processes = Process.GetProcessesByName(GameInfo.ProcessName);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }
}
