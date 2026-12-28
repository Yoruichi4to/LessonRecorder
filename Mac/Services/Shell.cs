using System;
using System.Diagnostics;

namespace LessonRecorder.Services
{
    /// <summary>Открыть ссылку или папку системными средствами (Finder / браузер).</summary>
    public static class Shell
    {
        public static void Open(string target)
        {
            if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo("open", "\"" + target + "\"") { UseShellExecute = false });
            }
            else
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
        }
    }
}
