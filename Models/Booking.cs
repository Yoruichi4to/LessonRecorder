using Newtonsoft.Json;
using System;

namespace LessonRecorder.Models
{
    /// <summary>
    /// Назначение на вводный урок.
    /// </summary>
    public class Booking
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public string Phone { get; set; } = "";

        /// <summary>Дата и время урока (московское время).</summary>
        public DateTime LessonDateTime { get; set; }

        public string Comment { get; set; } = "";

        /// <summary>
        /// Галочка «Записать». Ставится вручную или автоматически,
        /// когда скопированы и комментарий, и дата/время.
        /// (Имя поля сохранено для совместимости со старыми JSON.)
        /// </summary>
        public bool IsBooked { get; set; }

        /// <summary>Галочка «Слоты». Ставится только вручную.</summary>
        public bool IsSlots { get; set; }

        public bool CopiedComment { get; set; }

        public bool CopiedDateTime { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        /// <summary>Если запись создана из перезвона (Перезвонил → Запись) — его Id.</summary>
        public Guid? CallbackId { get; set; }

        [JsonIgnore]
        public bool FromCallback => CallbackId.HasValue;

        [JsonIgnore]
        public string TimeText => LessonDateTime.ToString("HH:mm");

        [JsonIgnore]
        public string DateTimeText => LessonDateTime.ToString("dd.MM.yyyy HH:mm:ss");

        [JsonIgnore]
        public string CreatedText => "внесено " + CreatedAt.ToString("dd.MM HH:mm");

        [JsonIgnore]
        public bool HasComment => !string.IsNullOrWhiteSpace(Comment);

        /// <summary>
        /// Если оба нужных поля скопированы — отмечаем «Записать».
        /// Пустой комментарий копировать не нужно.
        /// </summary>
        public void ApplyCopyAutomation()
        {
            if (CopiedDateTime && (CopiedComment || !HasComment))
            {
                IsBooked = true;
            }
        }
    }
}
