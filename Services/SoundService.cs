using System;
using System.Media;
using System.Windows.Threading;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Короткая серия из 3 сигналов при наступлении перезвона.
    /// </summary>
    public class SoundService
    {
        private const int BeepCount = 3;

        private readonly Func<bool> _enabled;
        private DispatcherTimer _timer;
        private int _played;

        public SoundService(Func<bool> enabled)
        {
            _enabled = enabled;
        }

        public void PlayNotification()
        {
            if (_enabled == null || !_enabled())
            {
                return;
            }

            _timer?.Stop();
            _played = 0;
            Beep();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
            _timer.Tick += (s, e) =>
            {
                if (_played >= BeepCount)
                {
                    _timer.Stop();
                    return;
                }

                Beep();
            };
            _timer.Start();
        }

        private void Beep()
        {
            _played++;
            try
            {
                SystemSounds.Asterisk.Play();
            }
            catch
            {
                // Звук не должен ломать программу.
            }
        }
    }
}
