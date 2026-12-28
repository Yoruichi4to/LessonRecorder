using System;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Московское время — по нему работают перезвоны (09:00–21:00), слоты и часы в шапке.
    /// По умолчанию считается автоматически по часовому поясу Windows.
    /// Если пояс в Windows настроен неверно, в «Настройках» можно вручную задать,
    /// на сколько часов компьютер впереди Москвы (как MoscowTimeOffset в LessonForm).
    /// </summary>
    public static class MoscowTime
    {
        private static readonly TimeZoneInfo Zone = FindZone();

        private static TimeZoneInfo FindZone()
        {
            foreach (string id in new[] { "Russian Standard Time", "Europe/Moscow" })
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id);
                }
                catch
                {
                }
            }

            return TimeZoneInfo.CreateCustomTimeZone("MSK", TimeSpan.FromHours(3), "MSK", "MSK");
        }

        /// <summary>
        /// Ручная разница «компьютер минус Москва» в часах; null — автоматически по Windows.
        /// </summary>
        public static int? ManualOffsetHours { get; set; }

        /// <summary>Разница по часовому поясу Windows (компьютер минус Москва), в часах.</summary>
        public static double AutoOffsetHours =>
            Math.Round((DateTime.Now - AutoNow).TotalHours * 4) / 4;

        /// <summary>Действующая разница с учётом настройки.</summary>
        public static double EffectiveOffsetHours => ManualOffsetHours ?? AutoOffsetHours;

        private static DateTime AutoNow =>
            DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone), DateTimeKind.Unspecified);

        public static DateTime Now =>
            ManualOffsetHours.HasValue
                ? DateTime.SpecifyKind(DateTime.Now.AddHours(-ManualOffsetHours.Value), DateTimeKind.Unspecified)
                : AutoNow;

        public static DateTime Today => Now.Date;

        /// <summary>Перевод времени компьютера (DateTime.Now) в московское.</summary>
        public static DateTime FromLocal(DateTime local)
        {
            DateTime asLocal = local.Kind == DateTimeKind.Utc ? local.ToLocalTime() : DateTime.SpecifyKind(local, DateTimeKind.Local);

            if (ManualOffsetHours.HasValue)
            {
                return DateTime.SpecifyKind(asLocal.AddHours(-ManualOffsetHours.Value), DateTimeKind.Unspecified);
            }

            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(asLocal, TimeZoneInfo.Local, Zone), DateTimeKind.Unspecified);
        }

        public static string FormatOffset(double hours)
        {
            if (Math.Abs(hours) < 0.01) return "как в Москве";
            string sign = hours > 0 ? "+" : "−";
            return sign + Math.Abs(hours).ToString("0.##") + " ч от Москвы";
        }
    }
}
