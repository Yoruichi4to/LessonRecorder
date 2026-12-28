using LessonRecorder.Services;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LessonRecorder.Models
{
    /// <summary>
    /// Статусы перезвона (числовые значения совместимы с LessonForm v2).
    /// </summary>
    public enum CallbackStatus
    {
        /// <summary>В работе: ждёт, наступил или просрочен.</summary>
        Active = 0,

        /// <summary>Дозвонились, разговор завершён без записи.</summary>
        Completed = 1,

        /// <summary>Перезвонил → Запись: создано назначение.</summary>
        ConvertedToBooking = 2,

        /// <summary>Перезвонил → Отказ.</summary>
        Rejected = 3,

        /// <summary>Три недозвона подряд — «не дозвонились совсем».</summary>
        NoAnswerFinal = 4
    }

    /// <summary>
    /// Перезвон клиенту. Формат совместим с callbacks.json из LessonForm v2.
    /// Все времена — московские.
    /// </summary>
    public class Callback
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>Цепочка клиента (вычисляется из номера).</summary>
        public Guid ClientId { get; set; }

        public string Phone { get; set; } = "";

        /// <summary>Когда перезвонить.</summary>
        public DateTime CallbackDateTime { get; set; }

        public string Comment { get; set; } = "";

        public string BitrixUrl { get; set; } = "";

        public DateTime CreatedAt { get; set; } = MoscowTime.Now;

        /// <summary>Момент закрытия (от него считается удаление через 3 дня).</summary>
        public DateTime? CompletedAt { get; set; }

        public CallbackStatus Status { get; set; } = CallbackStatus.Active;

        /// <summary>Недозвонов подряд в текущей серии (максимум 3).</summary>
        public int AttemptCount { get; set; }

        /// <summary>Когда показывалось уведомление — чтобы не повторять.</summary>
        public DateTime? LastNotificationAt { get; set; }

        /// <summary>«Напомнить позже»: повторное уведомление в это время.</summary>
        public DateTime? RemindAt { get; set; }

        public Guid? BookingId { get; set; }

        /// <summary>Все моменты недозвонов (для выбора времени следующего звонка).</summary>
        public List<DateTime> FailedAttempts { get; set; } = new List<DateTime>();

        /// <summary>История действий (показывается в карточке).</summary>
        public List<CallbackEvent> Events { get; set; } = new List<CallbackEvent>();

        public static Guid ComputeClientId(string phone)
        {
            string digits = PhoneFormatter.Digits(phone);
            if (digits.Length == 0)
            {
                return Guid.NewGuid();
            }

            using (MD5 md5 = MD5.Create())
            {
                return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes("client:" + digits)));
            }
        }

        public void AddEvent(CallbackEventType type, string comment = "")
        {
            Events.Add(new CallbackEvent { EventType = type, Comment = comment ?? "", CreatedAt = MoscowTime.Now });
        }

        // ---------------- Отображение (не сохраняется) ----------------

        [JsonIgnore] public bool IsOverdue { get; set; }

        [JsonIgnore] public bool IsHighlighted { get; set; }

        [JsonIgnore] public bool ShowHistory { get; set; }

        [JsonIgnore] public bool IsActive => Status == CallbackStatus.Active;

        [JsonIgnore] public string TimeText => CallbackDateTime.ToString("HH:mm");

        [JsonIgnore] public string DueText => CallbackDateTime.ToString("dd.MM HH:mm");

        [JsonIgnore] public bool HasComment => !string.IsNullOrWhiteSpace(Comment);

        [JsonIgnore] public bool HasBitrix => !string.IsNullOrWhiteSpace(BitrixUrl);

        [JsonIgnore] public bool HasEvents => Events != null && Events.Count > 0;

        [JsonIgnore] public string NoAnswerButtonText => "Не дозвонился  " + (AttemptCount + 1) + "/" + CallbackLogic.MaxAttempts;

        [JsonIgnore]
        public string AttemptsText
        {
            get
            {
                if (!IsActive || AttemptCount == 0)
                {
                    return "";
                }

                IEnumerable<DateTime> recent = (FailedAttempts ?? new List<DateTime>())
                    .OrderBy(x => x)
                    .Skip(Math.Max(0, (FailedAttempts?.Count ?? 0) - AttemptCount));

                return "Не дозвонились: " + AttemptCount + " из " + CallbackLogic.MaxAttempts
                    + (recent.Any() ? "  (" + string.Join(", ", recent.Select(x => x.ToString("dd.MM HH:mm"))) + ")" : "");
            }
        }

        [JsonIgnore]
        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case CallbackStatus.Completed: return "Дозвонились ✓";
                    case CallbackStatus.ConvertedToBooking: return "Записан на урок ✓";
                    case CallbackStatus.Rejected: return "Отказ";
                    case CallbackStatus.NoAnswerFinal: return "Не дозвонились совсем";
                    default: return "";
                }
            }
        }

        /// <summary>success | danger | muted</summary>
        [JsonIgnore]
        public string StatusKind
        {
            get
            {
                switch (Status)
                {
                    case CallbackStatus.Completed:
                    case CallbackStatus.ConvertedToBooking:
                        return "success";
                    case CallbackStatus.Rejected:
                        return "danger";
                    default:
                        return "muted";
                }
            }
        }

        [JsonIgnore] public bool IsSuccessStatus => StatusKind == "success";

        [JsonIgnore] public bool IsRejectedStatus => StatusKind == "danger";

        [JsonIgnore]
        public List<CallbackEvent> EventsNewestFirst =>
            (Events ?? new List<CallbackEvent>()).OrderByDescending(e => e.CreatedAt).ToList();
    }
}
