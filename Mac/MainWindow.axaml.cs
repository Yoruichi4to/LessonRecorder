using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LessonRecorder.Models;
using LessonRecorder.Services;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace LessonRecorder
{
    /// <summary>
    /// Главное окно Mac-версии. Логика повторяет Windows-версию (общие модели и сервисы).
    /// </summary>
    public partial class MainWindow : Window
    {
        private enum Tab { Bookings, Callbacks, History, Settings }

        private enum CallbackFilter { All, Overdue, Today, Tomorrow, Closed }

        private static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        private static readonly int[] LessonHours = Enumerable.Range(9, 13).ToArray();

        private readonly JsonStorage _storage;
        private readonly AppSettings _settings;
        private readonly SoundService _sound;
        private readonly DispatcherTimer _timer;

        private List<Booking> _bookings = new List<Booking>();
        private List<Callback> _callbacks = new List<Callback>();

        private Tab _tab = Tab.Bookings;
        private CallbackFilter _callbackFilter = CallbackFilter.All;
        private bool _ready;

        private Booking _editingBooking;
        private Callback _editingCallback;
        private Callback _pendingCallback;

        private TimeSpan? _bookingTime;
        private TimeSpan? _callbackTime;

        private DateTime _lastDate;
        private DateTime _lastSlotKey;
        private string _lastOverdueKey = "";
        private string _duplicateConfirmKey;
        private Guid? _highlightId;

        private NotificationWindow _notificationWindow;
        private int _toastVersion;
        private Action _toastAction;
        private readonly Dictionary<TextBlock, int> _errorVersions = new Dictionary<TextBlock, int>();

        public MainWindow()
        {
            InitializeComponent();

            _storage = new JsonStorage();
            _settings = _storage.LoadSettings();
            MoscowTime.ManualOffsetHours = _settings.MoscowTimeOffset;
            ThemeManager.Apply(_settings.Theme);
            _sound = new SoundService(() => _settings.SoundEnabled);

            DateTime today = MoscowTime.Today;
            _lastDate = DateTime.Today;
            BookingDatePicker.SelectedDate = today;
            CallbackDatePicker.SelectedDate = today;

            LoadData();
            _ready = true;

            WireEvents();

            TestDataBadge.IsVisible = _storage.IsTestData;
            UpdateSoundButton();
            UpdateThemeButton();
            UpdateClock();
            RebuildBookingSlots();
            RebuildCallbackSlots();

            Tab startTab;
            if (!Enum.TryParse(_settings.LastTab, out startTab))
            {
                startTab = Tab.Bookings;
            }

            SwitchTab(startTab);
            RefreshAll();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timer.Tick += Timer_Tick;
            _timer.Start();

            Opened += async (s, e) =>
            {
                if (_storage.Warnings.Count > 0)
                {
                    await MessageDialog.ShowInfo(this, "Проблема с данными", string.Join("\n\n", _storage.Warnings));
                }

                CheckNotifications();
            };
        }

        private void WireEvents()
        {
            AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);

            foreach (TextBox box in new[] { BookingPhoneBox, BookingCommentBox, CallbackPhoneBox, CallbackCommentBox, CallbackBitrixBox })
            {
                box.AddHandler(KeyDownEvent, FormBox_KeyDown, RoutingStrategies.Tunnel);
            }

            BookingSearchBox.TextChanged += (s, e) => RefreshBookings();
            CallbackSearchBox.TextChanged += (s, e) => RefreshCallbacks();
            HistorySearchBox.TextChanged += (s, e) => RefreshHistory();

            BookingDatePicker.SelectedDateChanged += (s, e) => RebuildBookingSlots();
            CallbackDatePicker.SelectedDateChanged += (s, e) => RebuildCallbackSlots();
            HistoryDatePicker.SelectedDateChanged += (s, e) => RefreshHistory();
        }

        // ============================================================
        // DATA
        // ============================================================

        private void LoadData()
        {
            _bookings = _storage.LoadBookings();
            _callbacks = _storage.LoadCallbacks();

            bool changed = false;
            List<Booking> legacyHistory = _storage.LoadHistory();
            if (legacyHistory.Count > 0)
            {
                foreach (Booking b in legacyHistory.Where(h => !_bookings.Any(x => x.Id == h.Id)))
                {
                    _bookings.Add(b);
                }

                _storage.SaveHistory(new List<Booking>());
                changed = true;
            }

            changed |= JsonStorage.ProcessExpired(_bookings, _callbacks, MoscowTime.Today);
            if (changed)
            {
                SaveAll();
            }
        }

        private void SaveAll()
        {
            try
            {
                _storage.SaveBookings(_bookings);
                _storage.SaveCallbacks(_callbacks);
            }
            catch (Exception ex)
            {
                _ = MessageDialog.ShowInfo(this, "Ошибка сохранения", "Не удалось сохранить данные:\n" + ex.Message);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _timer?.Stop();
            _notificationWindow?.Close();
            SaveAll();
            _settings.LastTab = _tab.ToString();
            _storage.SaveSettings(_settings);
            base.OnClosed(e);
        }

        // ============================================================
        // TIMER
        // ============================================================

        private void Timer_Tick(object sender, EventArgs e)
        {
            UpdateClock();
            DateTime now = MoscowTime.Now;

            if (DateTime.Today != _lastDate)
            {
                _lastDate = DateTime.Today;
                if (JsonStorage.ProcessExpired(_bookings, _callbacks, now.Date))
                {
                    SaveAll();
                }

                RefreshAll();
            }

            string overdueKey = string.Join(",", _callbacks.Where(c => c.IsActive && c.CallbackDateTime <= now).Select(c => c.Id));
            if (overdueKey != _lastOverdueKey)
            {
                RefreshCallbacks();
            }

            CheckNotifications();

            DateTime slotKey = now.Date.AddMinutes(Math.Floor(now.TimeOfDay.TotalMinutes / 15) * 15);
            if (slotKey != _lastSlotKey)
            {
                _lastSlotKey = slotKey;
                RebuildBookingSlots();
                RebuildCallbackSlots();
            }
        }

        private void UpdateClock()
        {
            DateTime now = MoscowTime.Now;
            ClockText.Text = now.ToString("HH:mm");
            CurrentDateText.Text = now.ToString("dddd, d MMMM", Ru);
            ClockZoneText.Text = _settings.MoscowTimeOffset.HasValue ? " МСК*" : " МСК";
            ToolTip.SetTip(ClockZoneText, _settings.MoscowTimeOffset.HasValue
                ? "Московское время по ручной настройке: компьютер " + MoscowTime.FormatOffset(_settings.MoscowTimeOffset.Value)
                : "Московское время (по часовому поясу системы)");

            if (_tab == Tab.Settings)
            {
                UpdateSettingsView();
            }
        }

        // ============================================================
        // УВЕДОМЛЕНИЯ
        // ============================================================

        private void CheckNotifications()
        {
            DateTime now = MoscowTime.Now;
            List<Callback> due = CallbackLogic.TakeDue(_callbacks, now);
            if (due.Count == 0)
            {
                return;
            }

            SaveAll();

            if (_notificationWindow == null)
            {
                _notificationWindow = new NotificationWindow();
                _notificationWindow.OpenRequested += OpenCallbackFromNotification;
                _notificationWindow.SnoozeRequested += SnoozeFromNotification;
                _notificationWindow.Closed += (s, e) => _notificationWindow = null;
                _notificationWindow.AddOrUpdate(due, now);
                _notificationWindow.Show();
            }
            else
            {
                _notificationWindow.AddOrUpdate(due, now);
            }

            _sound.PlayNotification();
        }

        private void SyncNotificationWindow()
        {
            if (_notificationWindow == null)
            {
                return;
            }

            DateTime now = MoscowTime.Now;
            _notificationWindow.RemoveWhere(id =>
            {
                Callback c = _callbacks.FirstOrDefault(x => x.Id == id);
                return c == null || !c.IsActive || c.CallbackDateTime > now;
            });
        }

        private void OpenCallbackFromNotification(Guid id)
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Show();
            Activate();

            _callbackFilter = CallbackFilter.All;
            UpdateFilterButtons();
            CallbackSearchBox.Text = "";
            SwitchTab(Tab.Callbacks);
            Highlight(id);
        }

        private void SnoozeFromNotification(IList<Guid> ids, int minutes)
        {
            DateTime now = MoscowTime.Now;
            foreach (Callback c in _callbacks.Where(x => ids.Contains(x.Id)))
            {
                CallbackLogic.Snooze(c, now, minutes);
            }

            SaveAll();
            RefreshCallbacks();
        }

        private async void Highlight(Guid id)
        {
            _highlightId = id;
            RefreshCallbacks();

            Callback target = _callbacks.FirstOrDefault(c => c.Id == id);
            if (target != null)
            {
                await Dispatcher.UIThread.InvokeAsync(() => CallbacksList.ContainerFromItem(target)?.BringIntoView(), DispatcherPriority.Background);
            }

            await Task.Delay(4000);
            if (_highlightId == id)
            {
                _highlightId = null;
                RefreshCallbacks();
            }
        }

        private void SoundToggle_Click(object sender, RoutedEventArgs e)
        {
            _settings.SoundEnabled = !_settings.SoundEnabled;
            _storage.SaveSettings(_settings);
            UpdateSoundButton();
            _ = ShowToast(_settings.SoundEnabled ? "Звук уведомлений включён" : "Звук выключен — окно уведомления останется");
        }

        private void ThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            _settings.Theme = ThemeManager.Current == ThemeManager.Light ? ThemeManager.Dark : ThemeManager.Light;
            ThemeManager.Apply(_settings.Theme);
            _storage.SaveSettings(_settings);
            UpdateThemeButton();
        }

        private void UpdateThemeButton()
        {
            bool light = ThemeManager.Current == ThemeManager.Light;
            ThemeButton.Content = light ? "🌙" : "☀";
            ToolTip.SetTip(ThemeButton, light ? "Тёмная тема" : "Светлая тема");
            UpdateSettingsView();
        }

        private void UpdateSoundButton()
        {
            SoundButton.Content = _settings.SoundEnabled ? "🔊" : "🔕";
            ToolTip.SetTip(SoundButton, _settings.SoundEnabled ? "Звук уведомлений включён" : "Звук выключен");
            UpdateSettingsView();
        }

        // ============================================================
        // НАСТРОЙКИ
        // ============================================================

        private void SettingsTab_Click(object sender, RoutedEventArgs e) => SwitchTab(Tab.Settings);

        private void BuildOffsetChips()
        {
            OffsetChips.Children.Clear();

            var auto = new Button { Content = "Авто (система: " + MoscowTime.FormatOffset(MoscowTime.AutoOffsetHours) + ")", Tag = null, Margin = new Thickness(0, 0, 6, 6) };
            auto.Classes.Add("tab");
            auto.Click += OffsetChip_Click;
            OffsetChips.Children.Add(auto);

            for (int h = -1; h <= 9; h++)
            {
                var chip = new Button
                {
                    Content = h == 0 ? "МСК" : (h > 0 ? "МСК+" : "МСК−") + Math.Abs(h),
                    Tag = h,
                    Margin = new Thickness(0, 0, 6, 6),
                    MinWidth = 64
                };
                chip.Classes.Add("tab");
                ToolTip.SetTip(chip, h == 0 ? "Компьютер живёт по Москве" : "Компьютер на " + Math.Abs(h) + " ч " + (h > 0 ? "впереди" : "позади") + " Москвы");
                chip.Click += OffsetChip_Click;
                OffsetChips.Children.Add(chip);
            }
        }

        private void OffsetChip_Click(object sender, RoutedEventArgs e)
        {
            int? offset = (sender as Control)?.Tag as int?;
            _settings.MoscowTimeOffset = offset;
            MoscowTime.ManualOffsetHours = offset;
            _storage.SaveSettings(_settings);

            _lastSlotKey = default(DateTime);
            UpdateClock();
            RefreshAll();
            RebuildBookingSlots();
            RebuildCallbackSlots();
            CheckNotifications();
            UpdateSettingsView();
            _ = ShowToast("Москва сейчас: " + MoscowTime.Now.ToString("HH:mm"));
        }

        private void UpdateSettingsView()
        {
            if (!_ready || OffsetChips == null)
            {
                return;
            }

            if (OffsetChips.Children.Count == 0)
            {
                BuildOffsetChips();
            }

            foreach (Button chip in OffsetChips.Children.OfType<Button>())
            {
                chip.Classes.Set("active", (chip.Tag as int?) == _settings.MoscowTimeOffset);
            }

            OffsetPreviewText.Text = "На компьютере сейчас " + DateTime.Now.ToString("HH:mm") + ",  в Москве " + MoscowTime.Now.ToString("HH:mm")
                + "  (" + MoscowTime.FormatOffset(MoscowTime.EffectiveOffsetHours)
                + (_settings.MoscowTimeOffset.HasValue ? ", задано вручную" : ", автоматически") + ")";

            bool light = ThemeManager.Current == ThemeManager.Light;
            ThemeLightChip.Classes.Set("active", light);
            ThemeDarkChip.Classes.Set("active", !light);
            SoundOnChip.Classes.Set("active", _settings.SoundEnabled);
            SoundOffChip.Classes.Set("active", !_settings.SoundEnabled);

            DataFolderText.Text = "Папка с данными: " + _storage.DataFolder;
            AboutText.Text = "Запись на вводный урок для macOS, версия "
                + Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + "  ·  Иван Доронин, t.me/give_pls";
        }

        private void ThemeChip_Click(object sender, RoutedEventArgs e)
        {
            _settings.Theme = sender == ThemeLightChip ? ThemeManager.Light : ThemeManager.Dark;
            ThemeManager.Apply(_settings.Theme);
            _storage.SaveSettings(_settings);
            UpdateThemeButton();
        }

        private void SoundChip_Click(object sender, RoutedEventArgs e)
        {
            _settings.SoundEnabled = sender == SoundOnChip;
            _storage.SaveSettings(_settings);
            UpdateSoundButton();
        }

        private void TestSound_Click(object sender, RoutedEventArgs e) => new SoundService(() => true).PlayNotification();

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Shell.Open(_storage.DataFolder);
            }
            catch (Exception ex)
            {
                _ = ShowToast("Не удалось открыть папку: " + ex.Message);
            }
        }

        /// <summary>
        /// Перенос с Windows: папка Data из LessonForm (data.json) или папка LessonRecorder (bookings.json).
        /// </summary>
        private async void ImportFromFolder_Click(object sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Папка с данными с Windows (LessonForm\\Data или LessonRecorder)",
                AllowMultiple = false
            });

            string path = folders?.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            int bookingsAdded = 0, callbacksAdded = 0;
            try
            {
                if (File.Exists(Path.Combine(path, "data.json")))
                {
                    LessonFormImporter.SourceFolderOverride = path;
                    LessonFormImporter.Result result = LessonFormImporter.Import(_bookings, _callbacks);
                    LessonFormImporter.SourceFolderOverride = null;
                    if (result.Error != null)
                    {
                        throw new InvalidOperationException(result.Error);
                    }

                    bookingsAdded = result.Bookings;
                    callbacksAdded = result.Callbacks;
                }
                else if (File.Exists(Path.Combine(path, "bookings.json")) || File.Exists(Path.Combine(path, "callbacks.json")))
                {
                    foreach (string file in new[] { "bookings.json", "history.json" })
                    {
                        string full = Path.Combine(path, file);
                        if (!File.Exists(full)) continue;
                        foreach (Booking b in JsonConvert.DeserializeObject<List<Booking>>(File.ReadAllText(full)) ?? new List<Booking>())
                        {
                            if (_bookings.Any(x => x.Id == b.Id)) continue;
                            _bookings.Add(b);
                            bookingsAdded++;
                        }
                    }

                    string cbFile = Path.Combine(path, "callbacks.json");
                    if (File.Exists(cbFile))
                    {
                        foreach (Callback c in JsonConvert.DeserializeObject<List<Callback>>(File.ReadAllText(cbFile)) ?? new List<Callback>())
                        {
                            if (_callbacks.Any(x => x.Id == c.Id)) continue;
                            c.FailedAttempts = c.FailedAttempts ?? new List<DateTime>();
                            c.Events = c.Events ?? new List<CallbackEvent>();
                            _callbacks.Add(c);
                            callbacksAdded++;
                        }
                    }
                }
                else
                {
                    await MessageDialog.ShowInfo(this, "Импорт", "В этой папке нет data.json (LessonForm) или bookings.json (LessonRecorder).");
                    return;
                }
            }
            catch (Exception ex)
            {
                await MessageDialog.ShowInfo(this, "Импорт", "Не удалось импортировать: " + ex.Message);
                return;
            }

            JsonStorage.ProcessExpired(_bookings, _callbacks, MoscowTime.Today);
            SaveAll();
            RefreshAll();
            RebuildBookingSlots();
            RebuildCallbackSlots();
            _ = ShowToast("Импортировано: назначений " + bookingsAdded + ", перезвонов " + callbacksAdded, 6000);
        }

        // ============================================================
        // TABS
        // ============================================================

        private void BookingsTab_Click(object sender, RoutedEventArgs e) => SwitchTab(Tab.Bookings);

        private void CallbacksTab_Click(object sender, RoutedEventArgs e) => SwitchTab(Tab.Callbacks);

        private void HistoryTab_Click(object sender, RoutedEventArgs e) => SwitchTab(Tab.History);

        private void SwitchTab(Tab tab)
        {
            _tab = tab;

            BookingsTabButton.Classes.Set("active", tab == Tab.Bookings);
            CallbacksTabButton.Classes.Set("active", tab == Tab.Callbacks);
            HistoryTabButton.Classes.Set("active", tab == Tab.History);
            SettingsTabButton.Classes.Set("active", tab == Tab.Settings);

            BookingsView.IsVisible = tab == Tab.Bookings;
            CallbacksView.IsVisible = tab == Tab.Callbacks;
            HistoryView.IsVisible = tab == Tab.History;
            SettingsView.IsVisible = tab == Tab.Settings;
            RightPanel.IsVisible = tab != Tab.Settings;

            BookingForm.IsVisible = tab == Tab.Bookings;
            CallbackForm.IsVisible = tab == Tab.Callbacks;
            HistoryFilters.IsVisible = tab == Tab.History;

            switch (tab)
            {
                case Tab.Bookings:
                    RefreshBookings();
                    BookingPhoneBox.Focus();
                    break;
                case Tab.Callbacks:
                    RefreshCallbacks();
                    CallbackPhoneBox.Focus();
                    break;
                case Tab.History:
                    RefreshHistory();
                    HistorySearchBox.Focus();
                    break;
                case Tab.Settings:
                    UpdateSettingsView();
                    break;
            }

            _settings.LastTab = tab.ToString();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            bool cmd = e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control);

            if (cmd)
            {
                switch (e.Key)
                {
                    case Key.D1: case Key.NumPad1: SwitchTab(Tab.Bookings); e.Handled = true; break;
                    case Key.D2: case Key.NumPad2: SwitchTab(Tab.Callbacks); e.Handled = true; break;
                    case Key.D3: case Key.NumPad3: SwitchTab(Tab.History); e.Handled = true; break;
                    case Key.D4: case Key.NumPad4: SwitchTab(Tab.Settings); e.Handled = true; break;
                    case Key.F:
                        if (_tab == Tab.Settings) SwitchTab(Tab.History);
                        TextBox box = _tab == Tab.Bookings ? BookingSearchBox : _tab == Tab.Callbacks ? CallbackSearchBox : HistorySearchBox;
                        box.Focus();
                        box.SelectAll();
                        e.Handled = true;
                        break;
                }
            }
            else if (e.Key == Key.Escape)
            {
                if (_editingBooking != null || _editingCallback != null)
                {
                    CancelEdit();
                    e.Handled = true;
                }
                else if (_pendingCallback != null && _tab == Tab.Bookings)
                {
                    CancelFromCallback();
                    e.Handled = true;
                }
            }
        }

        private void FormBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Return)
            {
                return;
            }

            e.Handled = true;
            if (_tab == Tab.Bookings) SubmitBooking();
            else if (_tab == Tab.Callbacks) SubmitCallback();
        }

        // ============================================================
        // REFRESH
        // ============================================================

        private void RefreshAll()
        {
            RefreshBookings();
            RefreshCallbacks();
            RefreshHistory();
        }

        /// <summary>Как в LessonForm: только назначения, внесённые сегодня.</summary>
        private void RefreshBookings()
        {
            if (!_ready) return;

            DateTime workDay = DateTime.Today;
            string query = (BookingSearchBox.Text ?? "").Trim();
            var items = new List<object>();

            List<Booking> today = _bookings.Where(b => b.CreatedAt.Date == workDay).ToList();
            BookingsTabCount.Text = today.Count > 0 ? today.Count.ToString() : "";

            if (query.Length > 0)
            {
                List<Booking> foundToday = today.Where(b => PhoneFormatter.Matches(b.Phone, b.Comment, query)).OrderBy(b => b.LessonDateTime).ToList();
                List<Booking> foundOld = _bookings.Where(b => b.CreatedAt.Date != workDay && PhoneFormatter.Matches(b.Phone, b.Comment, query))
                    .OrderByDescending(b => b.CreatedAt).ToList();

                if (foundToday.Count > 0)
                {
                    items.Add(new ListHeader { Title = "Сегодня", Count = foundToday.Count, Kind = "accent" });
                    items.AddRange(foundToday);
                }

                if (foundOld.Count > 0)
                {
                    items.Add(new ListHeader { Title = "Прошлые дни", Count = foundOld.Count });
                    items.AddRange(foundOld);
                }

                ListTitleText.Text = "Поиск: «" + query + "»";
                BookingsCountText.Text = "Найдено: " + (foundToday.Count + foundOld.Count);
                BookingsEmptyText.Text = "Ничего не найдено";
                BookingsEmptyText.IsVisible = items.Count == 0;
                SetItems(BookingsList, items);
                return;
            }

            List<Booking> todo = today.Where(b => !b.IsBooked).OrderBy(b => b.LessonDateTime).ThenBy(b => b.CreatedAt).ToList();
            List<Booking> done = today.Where(b => b.IsBooked).OrderBy(b => b.LessonDateTime).ThenBy(b => b.CreatedAt).ToList();

            if (todo.Count > 0)
            {
                items.Add(new ListHeader { Title = "Нужно записать", Count = todo.Count, Kind = "accent" });
                items.AddRange(todo);
            }

            if (done.Count > 0)
            {
                items.Add(new ListHeader { Title = "Записаны", Count = done.Count, Kind = "success" });
                items.AddRange(done);
            }

            SetItems(BookingsList, items);
            BookingsEmptyText.Text = "Сегодня назначений ещё нет";
            BookingsEmptyText.IsVisible = today.Count == 0;
            ListTitleText.Text = "Назначения сегодня — " + today.Count;
            BookingsCountText.Text = workDay.ToString("d MMMM, dddd", Ru) + "   ·   записать: " + todo.Count + "   ·   записаны: " + done.Count;
        }

        private static void SetItems(ItemsControl control, System.Collections.IEnumerable items)
        {
            control.ItemsSource = null;
            control.ItemsSource = items;
        }

        private static string DayTitle(DateTime date, DateTime today)
        {
            if (date == today) return "Сегодня";
            if (date == today.AddDays(1)) return "Завтра";
            if (date == today.AddDays(2)) return "Послезавтра";
            if (date == today.AddDays(-1)) return "Вчера";
            return date.ToString("d MMMM, dddd", Ru);
        }

        /// <summary>Просроченные всегда сверху, затем по дням; закрытые внизу.</summary>
        private void RefreshCallbacks()
        {
            if (!_ready) return;

            DateTime now = MoscowTime.Now;
            DateTime today = now.Date;
            string query = (CallbackSearchBox.Text ?? "").Trim();

            foreach (Callback c in _callbacks)
            {
                c.IsOverdue = c.IsActive && c.CallbackDateTime <= now;
                c.IsHighlighted = _highlightId == c.Id;
            }

            List<Callback> active = _callbacks.Where(c => c.IsActive).ToList();
            List<Callback> overdueAll = active.Where(c => c.IsOverdue).ToList();

            IEnumerable<Callback> visible = _callbacks.Where(c => PhoneFormatter.Matches(c.Phone, c.Comment, query));
            switch (_callbackFilter)
            {
                case CallbackFilter.Overdue: visible = visible.Where(c => c.IsOverdue); break;
                case CallbackFilter.Today: visible = visible.Where(c => c.IsActive && c.CallbackDateTime.Date == today); break;
                case CallbackFilter.Tomorrow: visible = visible.Where(c => c.IsActive && c.CallbackDateTime.Date == today.AddDays(1)); break;
                case CallbackFilter.Closed: visible = visible.Where(c => !c.IsActive); break;
            }

            List<Callback> list = visible.ToList();
            List<Callback> overdue = list.Where(c => c.IsOverdue).OrderBy(c => c.CallbackDateTime).ToList();
            List<Callback> upcoming = list.Where(c => c.IsActive && !c.IsOverdue).OrderBy(c => c.CallbackDateTime).ThenBy(c => c.CreatedAt).ToList();
            List<Callback> closed = list.Where(c => !c.IsActive).ToList();

            var items = new List<object>();
            if (overdue.Count > 0)
            {
                items.Add(new ListHeader { Title = "Просрочено — звонить сейчас", Count = overdue.Count, Kind = "danger" });
                items.AddRange(overdue);
            }

            foreach (IGrouping<DateTime, Callback> group in upcoming.GroupBy(c => c.CallbackDateTime.Date))
            {
                items.Add(new ListHeader { Title = DayTitle(group.Key, today), Count = group.Count(), Kind = group.Key == today ? "accent" : "normal" });
                items.AddRange(group);
            }

            foreach (IGrouping<int, Callback> group in closed.GroupBy(CallbackLogic.ClosedOrder).OrderBy(g => g.Key))
            {
                string title = group.Key == 0 ? "Дозвонились" : group.Key == 1 ? "Отказ" : "Не дозвонились совсем";
                string kind = group.Key == 0 ? "success" : group.Key == 1 ? "danger" : "normal";
                items.Add(new ListHeader { Title = title, Count = group.Count(), Kind = kind });
                items.AddRange(group.OrderByDescending(c => c.CompletedAt ?? c.CreatedAt));
            }

            SetItems(CallbacksList, items);
            CallbacksEmptyText.Text = query.Length > 0 || _callbackFilter != CallbackFilter.All ? "Ничего не найдено" : "Перезвонов нет";
            CallbacksEmptyText.IsVisible = items.Count == 0;

            int todayLeft = active.Count(c => !c.IsOverdue && c.CallbackDateTime.Date == today);
            CallbacksCountText.Text = "Просрочено: " + overdueAll.Count + "   ·   ещё сегодня: " + todayLeft + "   ·   в работе: " + active.Count;
            CallbacksTabCount.Text = active.Count > 0 ? active.Count.ToString() : "";
            OverdueBadge.IsVisible = overdueAll.Count > 0;
            OverdueBadgeText.Text = overdueAll.Count.ToString();

            _lastOverdueKey = string.Join(",", overdueAll.Select(c => c.Id));
            SyncNotificationWindow();
        }

        private void RefreshHistory()
        {
            if (!_ready) return;

            DateTime workDay = DateTime.Today;
            IEnumerable<Booking> result = _bookings.Where(b => b.CreatedAt.Date != workDay);

            if (HistoryDatePicker.SelectedDate.HasValue)
            {
                DateTime date = HistoryDatePicker.SelectedDate.Value.Date;
                result = result.Where(x => x.CreatedAt.Date == date);
            }

            string search = (HistorySearchBox.Text ?? "").Trim();
            result = result.Where(x => PhoneFormatter.Matches(x.Phone, x.Comment, search));

            List<Booking> list = result.OrderByDescending(x => x.CreatedAt).ToList();
            SetItems(HistoryList, list);
            HistoryCountText.Text = "Записей: " + list.Count;
            HistoryEmptyText.IsVisible = list.Count == 0;
        }

        private void CallbackFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender == FilterOverdue) _callbackFilter = CallbackFilter.Overdue;
            else if (sender == FilterToday) _callbackFilter = CallbackFilter.Today;
            else if (sender == FilterTomorrow) _callbackFilter = CallbackFilter.Tomorrow;
            else if (sender == FilterClosed) _callbackFilter = CallbackFilter.Closed;
            else _callbackFilter = CallbackFilter.All;

            UpdateFilterButtons();
            RefreshCallbacks();
        }

        private void UpdateFilterButtons()
        {
            FilterAll.Classes.Set("active", _callbackFilter == CallbackFilter.All);
            FilterOverdue.Classes.Set("active", _callbackFilter == CallbackFilter.Overdue);
            FilterToday.Classes.Set("active", _callbackFilter == CallbackFilter.Today);
            FilterTomorrow.Classes.Set("active", _callbackFilter == CallbackFilter.Tomorrow);
            FilterClosed.Classes.Set("active", _callbackFilter == CallbackFilter.Closed);
        }

        // ============================================================
        // ФОРМА НАЗНАЧЕНИЯ
        // ============================================================

        private void BookingDateQuick_Click(object sender, RoutedEventArgs e)
        {
            BookingDatePicker.SelectedDate = MoscowTime.Today.AddDays(int.Parse((string)((Control)sender).Tag));
        }

        /// <summary>Часы 09:00–21:00. На один час можно записать сколько угодно учеников.</summary>
        private void RebuildBookingSlots()
        {
            if (!_ready) return;

            DateTime now = MoscowTime.Now;
            DateTime date = (BookingDatePicker.SelectedDate ?? now.Date).Date;
            BookingSlotsGrid.Children.Clear();

            TimeSpan? keep = _bookingTime;
            _bookingTime = null;

            foreach (int hour in LessonHours)
            {
                TimeSpan time = TimeSpan.FromHours(hour);
                DateTime slot = date + time;
                List<Booking> already = _bookings.Where(b => b.LessonDateTime == slot && b != _editingBooking).ToList();
                bool isPast = slot < now && !(_editingBooking != null && _editingBooking.LessonDateTime == slot);

                var rb = new RadioButton
                {
                    Content = hour.ToString("00") + ":00" + (already.Count > 0 ? "  •" + already.Count : ""),
                    GroupName = "BookingSlots",
                    Tag = time,
                    IsEnabled = !isPast,
                    Height = 32
                };
                rb.Classes.Add("slot");
                rb.Classes.Set("busy", already.Count > 0);

                if (already.Count > 0)
                {
                    ToolTip.SetTip(rb, "Уже записано на " + hour.ToString("00") + ":00 — " + already.Count + ": " + string.Join(", ", already.Select(b => b.Phone)));
                }

                rb.IsCheckedChanged += (s, e) =>
                {
                    var r = (RadioButton)s;
                    if (r.IsChecked == true)
                    {
                        _bookingTime = (TimeSpan)r.Tag;
                        UpdateWhenText(BookingWhenText, BookingDatePicker.SelectedDate, _bookingTime);
                    }
                };

                if (rb.IsEnabled && keep.HasValue && keep.Value == time)
                {
                    rb.IsChecked = true;
                    _bookingTime = time;
                }

                BookingSlotsGrid.Children.Add(rb);
            }

            UpdateWhenText(BookingWhenText, BookingDatePicker.SelectedDate, _bookingTime);
        }

        /// <summary>Полная дата и время, как будут скопированы: «19.11.2026 15:00:00».</summary>
        private void UpdateWhenText(TextBlock target, DateTime? date, TimeSpan? time)
        {
            if (!date.HasValue || !time.HasValue)
            {
                target.Text = "Выберите время";
                target.FontWeight = FontWeight.Normal;
                target.Classes.Set("hint", true);
                return;
            }

            DateTime when = date.Value.Date + time.Value;
            target.Text = when.ToString("dd.MM.yyyy HH:mm:ss") + "   ·   " + when.ToString("dddd, d MMMM", Ru);
            target.FontWeight = FontWeight.SemiBold;
            target.Classes.Set("hint", false);
        }

        private void BookingSubmit_Click(object sender, RoutedEventArgs e) => SubmitBooking();

        private async void SubmitBooking()
        {
            string phoneInput = (BookingPhoneBox.Text ?? "").Trim();
            string comment = (BookingCommentBox.Text ?? "").Trim();

            if (!PhoneFormatter.LooksValid(phoneInput))
            {
                ShowFormError(BookingErrorText, "Введите номер телефона (минимум 10 цифр).");
                BookingPhoneBox.Focus();
                return;
            }

            if (!BookingDatePicker.SelectedDate.HasValue)
            {
                ShowFormError(BookingErrorText, "Выберите дату.");
                return;
            }

            if (!_bookingTime.HasValue)
            {
                ShowFormError(BookingErrorText, "Выберите время урока.");
                return;
            }

            string phone = PhoneFormatter.Normalize(phoneInput);
            DateTime when = BookingDatePicker.SelectedDate.Value.Date + _bookingTime.Value;

            Booking duplicate = _bookings.FirstOrDefault(b => b != _editingBooking && PhoneFormatter.IsSame(b.Phone, phone));
            string confirmKey = "b|" + phone + "|" + when.Ticks;
            if (duplicate != null && _duplicateConfirmKey != confirmKey)
            {
                _duplicateConfirmKey = confirmKey;
                ShowFormError(BookingErrorText, "У этого номера уже есть запись на " + duplicate.DateTimeText + ". Нажмите «Добавить» ещё раз, чтобы всё равно сохранить.");
                return;
            }

            _duplicateConfirmKey = null;
            string message;

            if (_editingBooking != null)
            {
                Booking b = _editingBooking;
                if (b.LessonDateTime != when) b.CopiedDateTime = false;
                if (b.Comment != comment) b.CopiedComment = false;
                b.Phone = phone;
                b.Comment = comment;
                b.LessonDateTime = when;
                message = "Изменения сохранены";
            }
            else
            {
                var booking = new Booking { Phone = phone, Comment = comment, LessonDateTime = when, CreatedAt = DateTime.Now, CallbackId = _pendingCallback?.Id };
                _bookings.Add(booking);
                message = "Запись добавлена: " + when.ToString("dd.MM HH:mm");

                if (_pendingCallback != null)
                {
                    CallbackLogic.MarkConverted(_pendingCallback, booking, MoscowTime.Now);
                    message += "  ·  перезвон закрыт";
                    _pendingCallback = null;
                    FromCallbackBanner.IsVisible = false;
                }
            }

            SaveAll();
            ExitBookingEdit();
            ClearBookingForm();
            BookingSearchBox.Text = "";
            RefreshBookings();
            RefreshCallbacks();
            RebuildBookingSlots();
            await ShowToast(message);
        }

        private void ClearBookingForm()
        {
            BookingPhoneBox.Text = "";
            BookingCommentBox.Text = "";
            _bookingTime = null;
            HideFormError(BookingErrorText);
            RebuildBookingSlots();
            BookingPhoneBox.Focus();
        }

        private void EditBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Booking b)) return;

            _editingBooking = b;
            BookingFormTitle.Text = "Редактирование записи";
            BookingSubmitButton.Content = "Сохранить   (Enter)";
            BookingCancelEditButton.IsVisible = true;
            HideFormError(BookingErrorText);

            BookingPhoneBox.Text = b.Phone;
            BookingCommentBox.Text = b.Comment;
            _bookingTime = b.LessonDateTime.TimeOfDay;
            BookingDatePicker.SelectedDate = b.LessonDateTime.Date;
            _bookingTime = b.LessonDateTime.TimeOfDay;
            RebuildBookingSlots();
            BookingPhoneBox.Focus();
        }

        private void ExitBookingEdit()
        {
            _editingBooking = null;
            BookingFormTitle.Text = _pendingCallback != null ? "Запись из перезвона" : "Новая запись";
            BookingSubmitButton.Content = "Добавить запись   (Enter)";
            BookingCancelEditButton.IsVisible = false;
        }

        private async void DeleteBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Booking b)) return;
            if (_editingBooking == b) CancelEdit();

            int index = _bookings.IndexOf(b);
            _bookings.Remove(b);
            SaveAll();
            RefreshBookings();
            RefreshHistory();
            RebuildBookingSlots();

            await ShowToast("Запись " + b.Phone + " удалена", 6000, "Отменить", () =>
            {
                if (!_bookings.Contains(b))
                {
                    _bookings.Insert(Math.Min(index, _bookings.Count), b);
                    SaveAll();
                    RefreshBookings();
                    RefreshHistory();
                    RebuildBookingSlots();
                }
            });
        }

        private void BookingRecorded_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.DataContext is Booking b)) return;
            b.IsBooked = !b.IsBooked;
            SaveAll();
            RefreshBookings();
        }

        private void BookingSlots_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.DataContext is Booking b)) return;
            b.IsSlots = !b.IsSlots;
            SaveAll();
            RefreshBookings();
        }

        private static bool IsLeftClick(PointerReleasedEventArgs e) => e.InitialPressMouseButton == MouseButton.Left;

        private async void CopyBookingDateTime_Click(object sender, PointerReleasedEventArgs e)
        {
            if (!IsLeftClick(e) || !((sender as Control)?.Tag is Booking b) || !await CopyToClipboard(b.DateTimeText)) return;
            b.CopiedDateTime = true;
            await AfterBookingCopy(b, "дата и время");
        }

        private async void CopyBookingComment_Click(object sender, PointerReleasedEventArgs e)
        {
            if (!IsLeftClick(e) || !((sender as Control)?.Tag is Booking b) || !b.HasComment || !await CopyToClipboard(b.Comment)) return;
            b.CopiedComment = true;
            await AfterBookingCopy(b, "комментарий");
        }

        private async void CopyBookingPhone_Click(object sender, PointerReleasedEventArgs e)
        {
            if (IsLeftClick(e) && (sender as Control)?.Tag is Booking b && await CopyToClipboard(b.Phone))
            {
                await ShowToast("Скопировано: номер");
            }
        }

        private async Task AfterBookingCopy(Booking b, string what)
        {
            bool wasBooked = b.IsBooked;
            b.ApplyCopyAutomation();
            SaveAll();
            RefreshBookings();
            await ShowToast(!wasBooked && b.IsBooked ? "Скопировано: " + what + "  ·  отмечено «Записать» ✓" : "Скопировано: " + what);
        }

        // ---- Перезвонил → Запись ----

        private void CallbackToBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;
            if (_editingBooking != null) ExitBookingEdit();

            _pendingCallback = c;
            _duplicateConfirmKey = null;
            SwitchTab(Tab.Bookings);
            BookingSearchBox.Text = "";

            BookingPhoneBox.Text = c.Phone;
            BookingCommentBox.Text = c.Comment;
            _bookingTime = null;
            BookingDatePicker.SelectedDate = MoscowTime.Today;
            RebuildBookingSlots();
            HideFormError(BookingErrorText);

            BookingFormTitle.Text = "Запись из перезвона";
            FromCallbackText.Text = "Перезвон " + c.Phone + " закроется как «Записан», когда вы добавите запись.";
            FromCallbackBanner.IsVisible = true;
            _ = ShowToast("Выберите дату и время урока и нажмите «Добавить»");
        }

        private void CancelFromCallback_Click(object sender, RoutedEventArgs e) => CancelFromCallback();

        private void CancelFromCallback()
        {
            _pendingCallback = null;
            FromCallbackBanner.IsVisible = false;
            BookingFormTitle.Text = _editingBooking != null ? "Редактирование записи" : "Новая запись";
            BookingPhoneBox.Text = "";
            BookingCommentBox.Text = "";
        }

        // ============================================================
        // ФОРМА ПЕРЕЗВОНА
        // ============================================================

        private void CallbackDateQuick_Click(object sender, RoutedEventArgs e)
        {
            CallbackDatePicker.SelectedDate = MoscowTime.Today.AddDays(int.Parse((string)((Control)sender).Tag));
        }

        private void CallbackQuick_Click(object sender, RoutedEventArgs e)
        {
            string tag = (string)((Control)sender).Tag;
            DateTime now = MoscowTime.Now;
            DateTime target = tag == "tomorrow"
                ? now.Date.AddDays(1) + CallbackScheduler.DayStart
                : CallbackLogic.NearestWorkingSlot(now.AddMinutes(int.Parse(tag)));

            _callbackTime = target.TimeOfDay;
            CallbackDatePicker.SelectedDate = target.Date;
            _callbackTime = target.TimeOfDay;
            RebuildCallbackSlots();
            HideFormError(CallbackErrorText);
        }

        /// <summary>Сетка 09:00–21:00 МСК с шагом 15 минут: строка = час, 4 колонки.</summary>
        private void RebuildCallbackSlots()
        {
            if (!_ready) return;

            DateTime now = MoscowTime.Now;
            DateTime date = (CallbackDatePicker.SelectedDate ?? now.Date).Date;

            Grid grid = CallbackSlotsGrid;
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();
            grid.ColumnDefinitions.Add(new ColumnDefinition(34, GridUnitType.Pixel));
            for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

            Dictionary<DateTime, List<Callback>> busy = _callbacks
                .Where(c => c.IsActive && c != _editingCallback && c.CallbackDateTime.Date == date)
                .GroupBy(c => c.CallbackDateTime)
                .ToDictionary(g => g.Key, g => g.ToList());

            TimeSpan? keep = _callbackTime;
            _callbackTime = null;

            int row = 0;
            for (int hour = 9; hour <= 21; hour++, row++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var label = new TextBlock { Text = hour.ToString("00"), FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                label.Classes.Add("secondary");
                Grid.SetRow(label, row);
                grid.Children.Add(label);

                for (int q = 0; q < 4; q++)
                {
                    TimeSpan time = new TimeSpan(hour, q * 15, 0);
                    if (time > CallbackScheduler.DayEnd) break;

                    DateTime slot = date + time;
                    bool isPast = slot < now.AddMinutes(-14) && !(_editingCallback != null && _editingCallback.CallbackDateTime == slot);

                    var rb = new RadioButton
                    {
                        Content = ":" + (q * 15).ToString("00"),
                        GroupName = "CallbackSlots",
                        Tag = time,
                        IsEnabled = !isPast
                    };
                    rb.Classes.Add("slot");
                    ToolTip.SetTip(rb, time.ToString(@"hh\:mm"));

                    if (busy.TryGetValue(slot, out List<Callback> here))
                    {
                        rb.Classes.Add("busy");
                        rb.Content = ":" + (q * 15).ToString("00") + " •" + here.Count;
                        ToolTip.SetTip(rb, time.ToString(@"hh\:mm") + " — уже есть: " + string.Join(", ", here.Select(c => c.Phone)));
                    }

                    rb.IsCheckedChanged += (s, e) =>
                    {
                        var r = (RadioButton)s;
                        if (r.IsChecked == true)
                        {
                            _callbackTime = (TimeSpan)r.Tag;
                            UpdateWhenText(CallbackWhenText, CallbackDatePicker.SelectedDate, _callbackTime);
                        }
                    };

                    if (rb.IsEnabled && keep.HasValue && keep.Value == time)
                    {
                        rb.IsChecked = true;
                        _callbackTime = time;
                    }

                    Grid.SetRow(rb, row);
                    Grid.SetColumn(rb, q + 1);
                    grid.Children.Add(rb);
                }
            }

            UpdateWhenText(CallbackWhenText, CallbackDatePicker.SelectedDate, _callbackTime);
        }

        private void CallbackSubmit_Click(object sender, RoutedEventArgs e) => SubmitCallback();

        private async void SubmitCallback()
        {
            string phoneInput = (CallbackPhoneBox.Text ?? "").Trim();
            if (!PhoneFormatter.LooksValid(phoneInput))
            {
                ShowFormError(CallbackErrorText, "Введите номер телефона (минимум 10 цифр).");
                CallbackPhoneBox.Focus();
                return;
            }

            if (!CallbackDatePicker.SelectedDate.HasValue || !_callbackTime.HasValue)
            {
                ShowFormError(CallbackErrorText, "Выберите время перезвона (или быструю кнопку «+1 час» и т.п.).");
                return;
            }

            string bitrix = (CallbackBitrixBox.Text ?? "").Trim();
            if (bitrix.Length > 0 && !IsWebLink(bitrix))
            {
                ShowFormError(CallbackErrorText, "Ссылка Bitrix должна начинаться с http:// или https://");
                return;
            }

            string phone = PhoneFormatter.Normalize(phoneInput);
            string comment = (CallbackCommentBox.Text ?? "").Trim();
            DateTime when = CallbackDatePicker.SelectedDate.Value.Date + _callbackTime.Value;
            string message;

            if (_editingCallback != null)
            {
                Callback c = _editingCallback;
                bool phoneChanged = !PhoneFormatter.IsSame(c.Phone, phone);
                bool commentChanged = c.Comment != comment;
                string oldBitrix = c.BitrixUrl ?? "";

                CallbackLogic.Reschedule(c, when);
                if (phoneChanged) c.ClientId = Callback.ComputeClientId(phone);
                if (phoneChanged || commentChanged) c.AddEvent(CallbackEventType.Edited, phoneChanged ? "номер" : "комментарий");
                if (oldBitrix != bitrix) c.AddEvent(oldBitrix.Length == 0 ? CallbackEventType.BitrixLinkAdded : CallbackEventType.BitrixLinkChanged);

                c.Phone = phone;
                c.Comment = comment;
                c.BitrixUrl = bitrix;
                message = "Перезвон сохранён: " + when.ToString("dd.MM HH:mm");
            }
            else
            {
                Callback existing = _callbacks.FirstOrDefault(c => c.IsActive && PhoneFormatter.IsSame(c.Phone, phone));
                string confirmKey = "c|" + phone + "|" + when.Ticks;
                if (existing != null && _duplicateConfirmKey != confirmKey)
                {
                    _duplicateConfirmKey = confirmKey;
                    ShowFormError(CallbackErrorText, "Для этого номера уже есть перезвон на " + existing.DueText + ". Нажмите «Добавить» ещё раз, чтобы создать второй.");
                    return;
                }

                var callback = new Callback
                {
                    Phone = phone,
                    ClientId = Callback.ComputeClientId(phone),
                    Comment = comment,
                    BitrixUrl = bitrix,
                    CallbackDateTime = when,
                    CreatedAt = MoscowTime.Now
                };
                callback.AddEvent(CallbackEventType.Created, "на " + when.ToString("dd.MM HH:mm"));
                if (bitrix.Length > 0) callback.AddEvent(CallbackEventType.BitrixLinkAdded);

                _callbacks.Add(callback);
                message = "Перезвон добавлен: " + when.ToString("dd.MM HH:mm");
            }

            _duplicateConfirmKey = null;
            SaveAll();
            ExitCallbackEdit();
            ClearCallbackForm();
            RefreshCallbacks();
            RebuildCallbackSlots();
            await ShowToast(message);
        }

        private void ClearCallbackForm()
        {
            CallbackPhoneBox.Text = "";
            CallbackCommentBox.Text = "";
            CallbackBitrixBox.Text = "";
            _callbackTime = null;
            HideFormError(CallbackErrorText);
            RebuildCallbackSlots();
            CallbackPhoneBox.Focus();
        }

        private void EditCallback_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;

            _editingCallback = c;
            CallbackFormTitle.Text = "Изменить / перенести";
            CallbackSubmitButton.Content = "Сохранить   (Enter)";
            CallbackCancelEditButton.IsVisible = true;
            HideFormError(CallbackErrorText);

            CallbackPhoneBox.Text = c.Phone;
            CallbackCommentBox.Text = c.Comment;
            CallbackBitrixBox.Text = c.BitrixUrl;
            _callbackTime = c.CallbackDateTime.TimeOfDay;
            CallbackDatePicker.SelectedDate = c.CallbackDateTime.Date;
            _callbackTime = c.CallbackDateTime.TimeOfDay;
            RebuildCallbackSlots();
            CallbackPhoneBox.Focus();
        }

        private void ExitCallbackEdit()
        {
            _editingCallback = null;
            CallbackFormTitle.Text = "Новый перезвон";
            CallbackSubmitButton.Content = "Добавить перезвон   (Enter)";
            CallbackCancelEditButton.IsVisible = false;
        }

        private async void DeleteCallback_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;
            if (_editingCallback == c) CancelEdit();
            if (_pendingCallback == c) CancelFromCallback();

            int index = _callbacks.IndexOf(c);
            _callbacks.Remove(c);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();

            await ShowToast("Перезвон " + c.Phone + " удалён", 6000, "Отменить", () =>
            {
                if (!_callbacks.Contains(c))
                {
                    _callbacks.Insert(Math.Min(index, _callbacks.Count), c);
                    SaveAll();
                    RefreshCallbacks();
                    RebuildCallbackSlots();
                }
            });
        }

        private async void CallbackFailed_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;

            DateTime now = MoscowTime.Now;
            bool final = CallbackLogic.MarkNoAnswer(c, now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();

            if (final)
            {
                await ShowToast("3 недозвона подряд — «Не дозвонились совсем»", 6000, "Вернуть", () => RestoreCallback(c));
                return;
            }

            string day = c.CallbackDateTime.Date == now.Date ? "сегодня" : c.CallbackDateTime.Date == now.Date.AddDays(1) ? "завтра" : c.CallbackDateTime.ToString("dd.MM");
            await ShowToast("Перенесено на " + day + " " + c.CallbackDateTime.ToString("HH:mm"));
        }

        private async void CallbackDone_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;
            CallbackLogic.MarkCompleted(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            await ShowToast("Дозвонились ✓", 5000, "Вернуть", () => RestoreCallback(c));
        }

        private async void CallbackRejected_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as Control)?.Tag is Callback c)) return;
            CallbackLogic.MarkRejected(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            await ShowToast("Отказ: " + c.Phone, 5000, "Вернуть", () => RestoreCallback(c));
        }

        private void CallbackRestore_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.Tag is Callback c) RestoreCallback(c);
        }

        private void RestoreCallback(Callback c)
        {
            if (!_callbacks.Contains(c)) return;
            CallbackLogic.Restore(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            _ = ShowToast("Возвращён в работу: перезвон на " + c.DueText + " (можно изменить ✎)");
        }

        private void ToggleHistory_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.Tag is Callback c)
            {
                c.ShowHistory = !c.ShowHistory;
                RefreshCallbacks();
            }
        }

        private void OpenBitrix_Click(object sender, PointerReleasedEventArgs e)
        {
            if (IsLeftClick(e) && (sender as Control)?.Tag is Callback c && IsWebLink(c.BitrixUrl))
            {
                try
                {
                    Shell.Open(c.BitrixUrl.Trim());
                }
                catch (Exception ex)
                {
                    _ = ShowToast("Не удалось открыть ссылку: " + ex.Message);
                }
            }
        }

        private static bool IsWebLink(string url) =>
            Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out Uri uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        private async void CopyCallbackPhone_Click(object sender, PointerReleasedEventArgs e)
        {
            if (IsLeftClick(e) && (sender as Control)?.Tag is Callback c && await CopyToClipboard(c.Phone))
            {
                await ShowToast("Скопировано: номер");
            }
        }

        private async void CopyCallbackComment_Click(object sender, PointerReleasedEventArgs e)
        {
            if (IsLeftClick(e) && (sender as Control)?.Tag is Callback c && c.HasComment && await CopyToClipboard(c.Comment))
            {
                await ShowToast("Скопировано: комментарий");
            }
        }

        // ============================================================
        // ИСТОРИЯ
        // ============================================================

        private void ResetHistory_Click(object sender, RoutedEventArgs e)
        {
            HistoryDatePicker.SelectedDate = null;
            HistorySearchBox.Text = "";
            RefreshHistory();
        }

        private async void CopyText_Click(object sender, PointerReleasedEventArgs e)
        {
            if (IsLeftClick(e) && (sender as Control)?.Tag is string text && !string.IsNullOrWhiteSpace(text) && await CopyToClipboard(text))
            {
                await ShowToast("Скопировано");
            }
        }

        // ============================================================
        // ОБЩЕЕ
        // ============================================================

        private void CancelEdit_Click(object sender, RoutedEventArgs e) => CancelEdit();

        private void CancelEdit()
        {
            if (_editingBooking != null)
            {
                ExitBookingEdit();
                ClearBookingForm();
            }

            if (_editingCallback != null)
            {
                ExitCallbackEdit();
                ClearCallbackForm();
            }
        }

        private async void ShowFormError(TextBlock target, string text)
        {
            int version = (_errorVersions.TryGetValue(target, out int v) ? v : 0) + 1;
            _errorVersions[target] = version;
            target.Text = text;
            target.IsVisible = true;

            await Task.Delay(6000);
            if (_errorVersions[target] == version)
            {
                HideFormError(target);
            }
        }

        private void HideFormError(TextBlock target)
        {
            target.IsVisible = false;
            _errorVersions[target] = (_errorVersions.TryGetValue(target, out int v) ? v : 0) + 1;
        }

        private async Task<bool> CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            try
            {
                var clipboard = GetTopLevel(this)?.Clipboard;
                if (clipboard == null) return false;
                await clipboard.SetTextAsync(text);
                return true;
            }
            catch
            {
                _ = ShowToast("Не удалось скопировать");
                return false;
            }
        }

        private async Task ShowToast(string message, int durationMs = 1800, string actionText = null, Action action = null)
        {
            int version = ++_toastVersion;
            ToastText.Text = message;
            _toastAction = action;
            ToastActionButton.Content = actionText;
            ToastActionButton.IsVisible = action != null;
            Toast.IsVisible = true;

            await Task.Delay(durationMs);
            if (version == _toastVersion)
            {
                Toast.IsVisible = false;
                _toastAction = null;
            }
        }

        private void ToastAction_Click(object sender, RoutedEventArgs e)
        {
            Action action = _toastAction;
            _toastAction = null;
            _toastVersion++;
            Toast.IsVisible = false;
            action?.Invoke();
        }
    }
}
