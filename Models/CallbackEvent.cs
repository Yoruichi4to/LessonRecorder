using Newtonsoft.Json;
using System;

namespace LessonRecorder.Models
{
    /// <summary>Тип события в истории клиента (совместим с LessonForm v2).</summary>
    public enum CallbackEventType
    {
        Created,
        Rescheduled,
        Called,
        NoAnswer,
        ConvertedToBooking,
        Rejected,
        Restored,
        BitrixLinkAdded,
        BitrixLinkChanged,
        Edited,
        Snoozed
    }

    public class CallbackEvent
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        public CallbackEventType EventType { get; set; }

        public DateTime CreatedAt { get; set; }

        public string Comment { get; set; } = "";

        [JsonIgnore]
        public string TimeText => CreatedAt.ToString("dd.MM HH:mm");

        [JsonIgnore]
        public string DisplayText
        {
            get
            {
                string tail = string.IsNullOrEmpty(Comment) ? "" : " — " + Comment;
                switch (EventType)
                {
                    case CallbackEventType.Created: return "Создан перезвон" + tail;
                    case CallbackEventType.Rescheduled: return "Перенесён" + tail;
                    case CallbackEventType.Called: return "Дозвонились" + tail;
                    case CallbackEventType.NoAnswer: return "Не дозвонился" + tail;
                    case CallbackEventType.ConvertedToBooking: return "Записан на урок" + tail;
                    case CallbackEventType.Rejected: return "Отказ" + tail;
                    case CallbackEventType.Restored: return "Возвращён в работу" + tail;
                    case CallbackEventType.BitrixLinkAdded: return "Добавлена ссылка Bitrix";
                    case CallbackEventType.BitrixLinkChanged: return "Изменена ссылка Bitrix";
                    case CallbackEventType.Edited: return "Изменены данные" + tail;
                    case CallbackEventType.Snoozed: return "Напомнить позже" + tail;
                    default: return EventType.ToString();
                }
            }
        }
    }
}
