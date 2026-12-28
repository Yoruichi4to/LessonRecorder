using LessonRecorder.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Одноразовый импорт данных из прежней программы LessonForm
    /// (%LocalAppData%\LessonForm\Data). Исходные файлы только читаются.
    /// </summary>
    public static class LessonFormImporter
    {
        /// <summary>Папка с данными LessonForm (для проверки импорта её можно подменить переменной окружения).</summary>
        /// <summary>Папка, выбранная вручную (на Mac — скопированная с Windows папка Data).</summary>
        public static string SourceFolderOverride { get; set; }

        public static string SourceFolder =>
            Environment.GetEnvironmentVariable("LESSONRECORDER_IMPORT_FROM")
            ?? SourceFolderOverride
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LessonForm", "Data");

        public static bool SourceOverridden =>
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LESSONRECORDER_IMPORT_FROM"));

        public class Result
        {
            public int Bookings;
            public int Callbacks;
            public bool? SoundEnabled;
            public string Theme;
            public int? MoscowTimeOffset;
            public string Error;
        }

        public static Result Import(List<Booking> bookings, List<Callback> callbacks, bool importCallbacks = true)
        {
            var result = new Result();
            string folder = SourceFolder;

            if (!Directory.Exists(folder))
            {
                return result;
            }

            try
            {
                string settingsFile = Path.Combine(folder, "settings.json");
                if (File.Exists(settingsFile))
                {
                    var s = JsonConvert.DeserializeObject<Dictionary<string, object>>(File.ReadAllText(settingsFile));
                    if (s != null && s.TryGetValue("SoundEnabled", out object sound) && sound is bool soundBool)
                    {
                        result.SoundEnabled = soundBool;
                    }

                    if (s != null && s.TryGetValue("Theme", out object theme) && theme is string themeText
                        && (themeText == "Light" || themeText == "Dark"))
                    {
                        result.Theme = themeText;
                    }

                    if (s != null && s.TryGetValue("MoscowTimeOffset", out object offset) && offset != null
                        && int.TryParse(offset.ToString(), out int offsetHours) && offsetHours >= -12 && offsetHours <= 12)
                    {
                        result.MoscowTimeOffset = offsetHours;

                        // Переводим времена из LessonForm по той же разнице, что была настроена там.
                        if (!MoscowTime.ManualOffsetHours.HasValue)
                        {
                            MoscowTime.ManualOffsetHours = offsetHours;
                        }
                    }
                }

                string dataFile = Path.Combine(folder, "data.json");
                if (File.Exists(dataFile))
                {
                    List<Booking> source = JsonConvert.DeserializeObject<List<Booking>>(File.ReadAllText(dataFile)) ?? new List<Booking>();
                    foreach (Booking b in source)
                    {
                        if (bookings.Any(x => x.Id == b.Id))
                        {
                            continue;
                        }

                        // Время урока — это «надпись» слота, которую копируют в Bitrix: оставляем как есть.
                        b.LessonDateTime = DateTime.SpecifyKind(b.LessonDateTime, DateTimeKind.Unspecified);
                        b.Phone = PhoneFormatter.Normalize(b.Phone);
                        b.Comment = b.Comment ?? "";
                        bookings.Add(b);
                        result.Bookings++;
                    }
                }

                string callbacksFile = Path.Combine(folder, "callbacks.json");
                if (importCallbacks && File.Exists(callbacksFile))
                {
                    List<Callback> source = JsonConvert.DeserializeObject<List<Callback>>(File.ReadAllText(callbacksFile)) ?? new List<Callback>();
                    foreach (Callback c in source)
                    {
                        if (callbacks.Any(x => x.Id == c.Id))
                        {
                            continue;
                        }

                        // Время перезвона — это время, названное клиенту (слот 09:00–18:00): переносим как есть.
                        // Моменты действий (создание, уведомления, история) были по часам компьютера — переводим в МСК.
                        c.CallbackDateTime = DateTime.SpecifyKind(c.CallbackDateTime, DateTimeKind.Unspecified);
                        c.CreatedAt = MoscowTime.FromLocal(c.CreatedAt);
                        c.CompletedAt = c.CompletedAt.HasValue ? MoscowTime.FromLocal(c.CompletedAt.Value) : (DateTime?)null;
                        c.LastNotificationAt = c.LastNotificationAt.HasValue ? MoscowTime.FromLocal(c.LastNotificationAt.Value) : (DateTime?)null;
                        c.Phone = PhoneFormatter.Normalize(c.Phone);
                        c.Comment = c.Comment ?? "";
                        c.BitrixUrl = c.BitrixUrl ?? "";
                        c.Events = c.Events ?? new List<CallbackEvent>();

                        foreach (CallbackEvent e in c.Events)
                        {
                            e.CreatedAt = MoscowTime.FromLocal(e.CreatedAt);
                        }

                        c.FailedAttempts = c.Events
                            .Where(e => e.EventType == CallbackEventType.NoAnswer)
                            .Select(e => e.CreatedAt)
                            .OrderBy(x => x)
                            .ToList();

                        if (c.ClientId == Guid.Empty)
                        {
                            c.ClientId = Callback.ComputeClientId(c.Phone);
                        }

                        callbacks.Add(c);
                        result.Callbacks++;
                    }
                }
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }

            return result;
        }
    }
}
