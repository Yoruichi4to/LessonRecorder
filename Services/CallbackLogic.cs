using LessonRecorder.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Бизнес-логика перезвонов (перенесена из LessonForm v2 и доработана):
    /// недозвоны с автопереносом и лимитом 3 попытки, завершение, запись, отказ,
    /// возврат в работу, ручной перенос, напоминания.
    /// </summary>
    public static class CallbackLogic
    {
        public const int MaxAttempts = 3;
        public const int DeleteAfterDays = 3;

        private static string Fmt(DateTime d) => d.ToString("dd.MM HH:mm");

        /// <summary>
        /// «Не дозвонился». Время следующего звонка считается от момента звонка
        /// (см. CallbackScheduler.NextAfterFail). Третий недозвон подряд — финал.
        /// Возвращает true, если перезвон закрыт как «не дозвонились совсем».
        /// </summary>
        public static bool MarkNoAnswer(Callback c, DateTime now)
        {
            DateTime next = CallbackScheduler.NextAfterFail(now, c.FailedAttempts);

            c.FailedAttempts.Add(now);
            c.AttemptCount++;
            ResetNotification(c);

            if (c.AttemptCount >= MaxAttempts)
            {
                c.Status = CallbackStatus.NoAnswerFinal;
                c.CompletedAt = now;
                c.AddEvent(CallbackEventType.NoAnswer, "попытка " + c.AttemptCount + " из " + MaxAttempts + ", не дозвонились совсем");
                return true;
            }

            c.CallbackDateTime = next;
            c.AddEvent(CallbackEventType.NoAnswer, "попытка " + c.AttemptCount + " из " + MaxAttempts + ", перенесено на " + Fmt(next));
            return false;
        }

        public static void MarkCompleted(Callback c, DateTime now)
        {
            Close(c, CallbackStatus.Completed, now);
            c.AddEvent(CallbackEventType.Called);
        }

        public static void MarkRejected(Callback c, DateTime now)
        {
            Close(c, CallbackStatus.Rejected, now);
            c.AddEvent(CallbackEventType.Rejected);
        }

        public static void MarkConverted(Callback c, Booking booking, DateTime now)
        {
            Close(c, CallbackStatus.ConvertedToBooking, now);
            c.BookingId = booking.Id;
            c.AddEvent(CallbackEventType.ConvertedToBooking, "урок " + booking.LessonDateTime.ToString("dd.MM HH:mm"));
        }

        private static void Close(Callback c, CallbackStatus status, DateTime now)
        {
            c.Status = status;
            c.CompletedAt = now;
            ResetNotification(c);
        }

        /// <summary>Вернуть в работу на ближайшее рабочее время.</summary>
        public static void Restore(Callback c, DateTime now)
        {
            DateTime when = NearestWorkingSlot(now.AddMinutes(15));

            c.Status = CallbackStatus.Active;
            c.CompletedAt = null;
            c.AttemptCount = 0;
            c.BookingId = null;
            c.CallbackDateTime = when;
            ResetNotification(c);
            c.AddEvent(CallbackEventType.Restored, "перезвон на " + Fmt(when));
        }

        public static void Reschedule(Callback c, DateTime when)
        {
            if (c.CallbackDateTime == when)
            {
                return;
            }

            c.AddEvent(CallbackEventType.Rescheduled, Fmt(c.CallbackDateTime) + " → " + Fmt(when));
            c.CallbackDateTime = when;
            ResetNotification(c);
        }

        /// <summary>Отложить уведомление, не меняя запланированное время.</summary>
        public static void Snooze(Callback c, DateTime now, int minutes)
        {
            c.RemindAt = now.AddMinutes(minutes);
            c.AddEvent(CallbackEventType.Snoozed, "через " + minutes + " мин");
        }

        public static void ResetNotification(Callback c)
        {
            c.LastNotificationAt = null;
            c.RemindAt = null;
        }

        /// <summary>
        /// Перезвоны, о которых пора уведомить: время наступило и уведомления
        /// ещё не было, либо подошло время «напомнить позже».
        /// Отмечает их как показанные.
        /// </summary>
        public static List<Callback> TakeDue(IEnumerable<Callback> all, DateTime now)
        {
            List<Callback> due = all
                .Where(c => c.IsActive && c.CallbackDateTime <= now)
                .Where(c => c.LastNotificationAt == null || (c.RemindAt.HasValue && c.RemindAt.Value <= now))
                .OrderBy(c => c.CallbackDateTime)
                .ToList();

            foreach (Callback c in due)
            {
                c.LastNotificationAt = now;
                c.RemindAt = null;
            }

            return due;
        }

        /// <summary>Ближайший слот 09:00–21:00 МСК не раньше указанного момента.</summary>
        public static DateTime NearestWorkingSlot(DateTime from)
        {
            DateTime t = CallbackScheduler.RoundUp(from);
            if (t.TimeOfDay < CallbackScheduler.DayStart)
            {
                return t.Date + CallbackScheduler.DayStart;
            }

            if (t.TimeOfDay > CallbackScheduler.DayEnd)
            {
                return t.Date.AddDays(1) + CallbackScheduler.DayStart;
            }

            return t;
        }

        /// <summary>Порядок групп: активные → дозвонились/запись → отказ → не дозвонились совсем.</summary>
        public static int ClosedOrder(Callback c)
        {
            switch (c.Status)
            {
                case CallbackStatus.Completed:
                case CallbackStatus.ConvertedToBooking:
                    return 0;
                case CallbackStatus.Rejected:
                    return 1;
                default:
                    return 2;
            }
        }
    }
}
