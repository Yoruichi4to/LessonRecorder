namespace LessonRecorder.Models
{
    public class AppSettings
    {
        /// <summary>Звук уведомлений о перезвонах (окно уведомления показывается всегда).</summary>
        public bool SoundEnabled { get; set; } = true;

        /// <summary>
        /// На сколько часов компьютер впереди Москвы (как MoscowTimeOffset в LessonForm).
        /// null — определять автоматически по часовому поясу Windows.
        /// </summary>
        public int? MoscowTimeOffset { get; set; }

        /// <summary>Light | Dark</summary>
        public string Theme { get; set; } = "Dark";

        /// <summary>Bookings | Callbacks | History</summary>
        public string LastTab { get; set; } = "Bookings";

        /// <summary>Данные из LessonForm уже импортированы (импорт выполняется один раз).</summary>
        public bool ImportedFromLessonForm { get; set; }

        /// <summary>Догружены все назначения из LessonForm (ранние версии брали только свежие).</summary>
        public bool ImportedAllBookings { get; set; }
    }
}
