using LessonRecorder.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LessonRecorder.Services
{
    /// <summary>
    /// Хранение данных в JSON в %AppData%\LessonRecorder.
    /// Запись атомарная (временный файл → замена, предыдущая версия в .bak),
    /// повреждённые файлы не затираются, а сохраняются с пометкой .corrupt.
    /// </summary>
    public class JsonStorage
    {
        private readonly string _bookingsFile;
        private readonly string _historyFile;
        private readonly string _callbacksFile;
        private readonly string _settingsFile;

        /// <summary>Сообщения о проблемах при загрузке (показываются пользователю).</summary>
        public List<string> Warnings { get; } = new List<string>();

        public string DataFolder { get; }

        /// <summary>Папка по умолчанию (на Mac — ~/Library/Application Support/LessonRecorder).</summary>
        public static string DefaultFolderOverride { get; set; }

        public JsonStorage()
        {
            // Переменная окружения позволяет запустить программу на отдельных
            // (например, тестовых) данных.
            string overrideFolder = Environment.GetEnvironmentVariable("LESSONRECORDER_DATA");

            DataFolder = !string.IsNullOrWhiteSpace(overrideFolder)
                ? overrideFolder
                : DefaultFolderOverride
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LessonRecorder");

            Directory.CreateDirectory(DataFolder);

            _bookingsFile = Path.Combine(DataFolder, "bookings.json");
            _historyFile = Path.Combine(DataFolder, "history.json");
            _callbacksFile = Path.Combine(DataFolder, "callbacks.json");
            _settingsFile = Path.Combine(DataFolder, "settings.json");
        }

        public bool IsTestData => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LESSONRECORDER_DATA"));

        public List<Booking> LoadBookings() => Load<List<Booking>>(_bookingsFile) ?? new List<Booking>();

        public void SaveBookings(List<Booking> items) => Save(_bookingsFile, items);

        public List<Booking> LoadHistory() => Load<List<Booking>>(_historyFile) ?? new List<Booking>();

        public void SaveHistory(List<Booking> items) => Save(_historyFile, items);

        public List<Callback> LoadCallbacks()
        {
            List<Callback> list = Load<List<Callback>>(_callbacksFile) ?? new List<Callback>();
            foreach (Callback c in list)
            {
                if (c.FailedAttempts == null) c.FailedAttempts = new List<DateTime>();
                if (c.Events == null) c.Events = new List<CallbackEvent>();
            }

            return list;
        }

        public void SaveCallbacks(List<Callback> items) => Save(_callbacksFile, items);

        public AppSettings LoadSettings() => Load<AppSettings>(_settingsFile) ?? new AppSettings();

        public void SaveSettings(AppSettings settings)
        {
            try
            {
                Save(_settingsFile, settings);
            }
            catch
            {
                // Настройки не критичны.
            }
        }

        /// <summary>
        /// Ежедневная уборка: мусорные записи без номера и закрытые перезвоны старше 3 дней.
        /// Назначения не удаляются (как в LessonForm) — прошлые дни видны во вкладке «История».
        /// Возвращает true, если что-то изменилось.
        /// </summary>
        public static bool ProcessExpired(List<Booking> bookings, List<Callback> callbacks, DateTime today)
        {
            bool changed = bookings.RemoveAll(IsJunk) > 0;

            DateTime closedStart = today.AddDays(-CallbackLogic.DeleteAfterDays);
            changed |= callbacks.RemoveAll(x =>
                !x.IsActive && (x.CompletedAt ?? x.CallbackDateTime) < closedStart) > 0;

            return changed;
        }

        private static bool IsJunk(Booking b) => PhoneFormatter.Digits(b.Phone).Length < 5;

        private T Load<T>(string file) where T : class
        {
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                string json = File.ReadAllText(file);
                return string.IsNullOrWhiteSpace(json) ? null : JsonConvert.DeserializeObject<T>(json);
            }
            catch (Exception ex)
            {
                string backup = file + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try
                {
                    File.Copy(file, backup, true);
                }
                catch
                {
                }

                Warnings.Add("Файл " + Path.GetFileName(file) + " повреждён (" + ex.Message + "). Копия сохранена: " + backup);
                return null;
            }
        }

        private static void Save<T>(string file, T data)
        {
            string json = JsonConvert.SerializeObject(data, Formatting.Indented);
            string temp = file + ".tmp";

            File.WriteAllText(temp, json);

            if (File.Exists(file))
            {
                File.Replace(temp, file, file + ".bak", true);
            }
            else
            {
                File.Move(temp, file);
            }
        }
    }
}
