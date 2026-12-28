using System;
using System.Collections.Generic;
using System.Linq;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Правила времени перезвонов: рабочее окно 09:00–21:00 МСК, шаг 15 минут.
    /// </summary>
    public static class CallbackScheduler
    {
        public static readonly TimeSpan DayStart = TimeSpan.FromHours(9);
        public static readonly TimeSpan DayEnd = TimeSpan.FromHours(21);
        public const int StepMinutes = 15;

        /// <summary>Все слоты дня: 09:00, 09:15 … 21:00.</summary>
        public static IEnumerable<TimeSpan> Slots()
        {
            for (TimeSpan t = DayStart; t <= DayEnd; t = t.Add(TimeSpan.FromMinutes(StepMinutes)))
            {
                yield return t;
            }
        }

        /// <summary>Округление вверх до ближайших 15 минут.</summary>
        public static DateTime RoundUp(DateTime value)
        {
            DateTime trimmed = new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0);
            if (trimmed < value)
            {
                trimmed = trimmed.AddMinutes(1);
            }

            int rest = trimmed.Minute % StepMinutes;
            return rest == 0 ? trimmed : trimmed.AddMinutes(StepMinutes - rest);
        }

        /// <summary>
        /// Время следующего звонка после «Не дозвонился».
        ///
        /// 1-й недозвон за день  → через час от момента звонка (now).
        /// 2-й недозвон за день, или «через час» уже позже 21:00
        ///                        → следующий день, в такое время,
        ///                          в которое клиенту ещё не звонили.
        /// </summary>
        /// <param name="now">Момент звонка (МСК).</param>
        /// <param name="previousAttempts">Предыдущие недозвоны (без текущего).</param>
        public static DateTime NextAfterFail(DateTime now, IEnumerable<DateTime> previousAttempts)
        {
            List<DateTime> attempts = (previousAttempts ?? Enumerable.Empty<DateTime>()).ToList();
            attempts.Add(now);

            int failsToday = attempts.Count(x => x.Date == now.Date);

            if (failsToday < 2)
            {
                DateTime candidate = RoundUp(now.AddHours(1));

                if (candidate.TimeOfDay < DayStart)
                {
                    candidate = candidate.Date + DayStart;
                }

                if (candidate.Date == now.Date && candidate.TimeOfDay <= DayEnd)
                {
                    return candidate;
                }
            }

            return FreshTimeOnDay(now.Date.AddDays(1), attempts);
        }

        /// <summary>
        /// Самый ранний слот дня, который отстоит минимум на час
        /// (по времени суток) от всех прошлых звонков.
        /// </summary>
        private static DateTime FreshTimeOnDay(DateTime day, List<DateTime> attempts)
        {
            List<TimeSpan> tried = attempts.Select(x => x.TimeOfDay).ToList();

            foreach (TimeSpan slot in Slots())
            {
                bool farFromAll = tried.All(t => Math.Abs((t - slot).TotalMinutes) >= 60);
                if (farFromAll)
                {
                    return day + slot;
                }
            }

            // Перепробовали весь день — берём самое «давнее» по времени окно.
            TimeSpan best = Slots()
                .OrderByDescending(s => tried.Min(t => Math.Abs((t - s).TotalMinutes)))
                .First();

            return day + best;
        }
    }
}
