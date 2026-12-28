using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Короткая серия из 3 сигналов. На Mac — системный звук «Glass» через afplay.
    /// </summary>
    public class SoundService
    {
        private const string MacSound = "/System/Library/Sounds/Glass.aiff";
        private readonly Func<bool> _enabled;
        private bool _playing;

        public SoundService(Func<bool> enabled)
        {
            _enabled = enabled;
        }

        public async void PlayNotification()
        {
            if (_enabled == null || !_enabled() || _playing)
            {
                return;
            }

            _playing = true;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    Beep();
                    await Task.Delay(450);
                }
            }
            finally
            {
                _playing = false;
            }
        }

        private static void Beep()
        {
            try
            {
                if (OperatingSystem.IsMacOS() && File.Exists(MacSound))
                {
                    Process.Start(new ProcessStartInfo("afplay", "\"" + MacSound + "\"")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
                else if (OperatingSystem.IsWindows())
                {
                    Console.Beep(880, 120);
                }
            }
            catch
            {
                // Звук не должен ломать программу.
            }
        }
    }
}
