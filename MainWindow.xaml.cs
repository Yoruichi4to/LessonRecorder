using LessonRecorder.Models;
using LessonRecorder.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LessonRecorder
{
    public partial class MainWindow : Window
    {
        private enum Tab { Bookings, Callbacks, History, Settings }

        private enum CallbackFilter { All, Overdue, Today, Tomorrow, Closed }

        private static readonly CultureInfo Ru = new CultureInfo("ru-RU");

        /// <summary>Часы уроков: 09:00 … 21:00.</summary>
        private static readonly int[] LessonHours = Enumerable.Range(9, 13).ToArray();

        private readonly JsonStorage _storage = new JsonStorage();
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

        /// <summary>Перезвон, из которого сейчас оформляется запись (Перезвонил → Запись).</summary>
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

        public MainWindow()
        {
            InitializeComponent();

            _settings = _storage.LoadSettings();
            MoscowTime.ManualOffsetHours = _settings.MoscowTimeOffset;
            ThemeManager.Apply(_settings.Theme);
            _sound = new SoundService(() => _settings.SoundEnabled);

            DateTime today = MoscowTime.Today;
            _lastDate = DateTime.Today;
            BookingDatePicker.SelectedDate = today;
            CallbackDatePicker.SelectedDate = today;

            string importMessage = LoadData();

            _ready = true;

            TestDataBadge.Visibility = _storage.IsTestData ? Visibility.Visible : Visibility.Collapsed;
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

            Loaded += async (s, e) =>
            {
                if (_storage.Warnings.Count > 0)
                {
                    MessageBox.Show(this, string.Join("\n\n", _storage.Warnings),
                        "Проблема с данными", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                // Пропущенные перезвоны (пока программа была закрыта) — сразу.
                CheckNotifications();

                if (importMessage != null)
                {
                    await ShowToast(importMessage, 6000);
                }
            };
        }

        // ============================================================
        // DATA
        // ============================================================

        /// <summary>Загружает данные; при первом запуске импортирует из LessonForm.</summary>
        private string LoadData()
        {
            _bookings = _storage.LoadBookings();
            _callbacks = _storage.LoadCallbacks();

            string message = null;
            bool changed = false;

            // Раньше прошедшие записи лежали отдельно в history.json — теперь всё в одном списке.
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

            bool importAllowed = !_storage.IsTestData || LessonFormImporter.SourceOverridden;

            // Прошлая версия брала из LessonForm только свежие назначения — догружаем остальные (один раз).
            if (_settings.ImportedFromLessonForm && !_settings.ImportedAllBookings && importAllowed)
            {
                LessonFormImporter.Result again = LessonFormImporter.Import(_bookings, _callbacks, importCallbacks: false);
                if (again.Error == null)
                {
                    _settings.ImportedAllBookings = true;
                    _storage.SaveSettings(_settings);
                    changed |= again.Bookings > 0;
                }
            }

            if (!_settings.ImportedFromLessonForm && importAllowed)
            {
                LessonFormImporter.Result result = LessonFormImporter.Import(_bookings, _callbacks);

                if (result.Error != null)
                {
                    _storage.Warnings.Add("Не удалось импортировать данные из LessonForm: " + result.Error);
                }
                else
                {
                    _settings.ImportedFromLessonForm = true;
                    _settings.ImportedAllBookings = true;
                    if (result.SoundEnabled.HasValue)
                    {
                        _settings.SoundEnabled = result.SoundEnabled.Value;
                    }

                    if (result.MoscowTimeOffset.HasValue && !_settings.MoscowTimeOffset.HasValue
                        && Math.Abs(result.MoscowTimeOffset.Value - MoscowTime.AutoOffsetHours) > 0.01)
                    {
                        // В LessonForm разница была задана вручную и отличается от Windows — сохраняем её.
                        _settings.MoscowTimeOffset = result.MoscowTimeOffset;
                    }

                    MoscowTime.ManualOffsetHours = _settings.MoscowTimeOffset;

                    if (!string.IsNullOrEmpty(result.Theme))
                    {
                        _settings.Theme = result.Theme;
                        ThemeManager.Apply(_settings.Theme);
                    }

                    _storage.SaveSettings(_settings);

                    if (result.Bookings + result.Callbacks > 0)
                    {
                        message = "Импортировано из LessonForm: назначений " + result.Bookings + ", перезвонов " + result.Callbacks;
                        changed = true;
                    }
                }
            }

            changed |= JsonStorage.ProcessExpired(_bookings, _callbacks, MoscowTime.Today);

            if (changed)
            {
                SaveAll();
            }

            return message;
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
                MessageBox.Show(this, "Не удалось сохранить данные:\n" + ex.Message,
                    "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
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
        // TIMER: часы, смена дня, просроченные, уведомления, слоты
        // ============================================================

        private void Timer_Tick(object sender, EventArgs e)
        {
            UpdateClock();

            DateTime now = MoscowTime.Now;

            // Новый рабочий день: список «Назначения сегодня» начинается с нуля,
            // вчерашние записи уходят в «Историю».
            if (DateTime.Today != _lastDate)
            {
                _lastDate = DateTime.Today;

                if (JsonStorage.ProcessExpired(_bookings, _callbacks, now.Date))
                {
                    SaveAll();
                }

                RefreshAll();
            }

            string overdueKey = string.Join(",", _callbacks
                .Where(c => c.IsActive && c.CallbackDateTime <= now)
                .Select(c => c.Id));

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
            ClockZoneText.Text = _settings.MoscowTimeOffset.HasValue ? " МСК*" : " МСК";
            ClockZoneText.ToolTip = _settings.MoscowTimeOffset.HasValue
                ? "Московское время по ручной настройке: компьютер " + MoscowTime.FormatOffset(_settings.MoscowTimeOffset.Value)
                : "Московское время (по часовому поясу Windows)";
            if (_tab == Tab.Settings)
            {
                UpdateSettingsView();
            }
            CurrentDateText.Text = now.ToString("dddd, d MMMM", Ru);
        }

        // ============================================================
        // УВЕДОМЛЕНИЯ О ПЕРЕЗВОНАХ
        // ============================================================

        /// <summary>
        /// Наступившие перезвоны (и «напомнить позже») попадают в одно окно
        /// поверх всех программ. Каждый показывается один раз; после переноса,
        /// возврата в работу или «+10 мин» — снова в нужное время.
        /// </summary>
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
            FlashTaskbar();
        }

        /// <summary>Убирает из окна уведомлений уже обработанные перезвоны.</summary>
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
                WindowState = WindowState.Maximized;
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
                await Dispatcher.InvokeAsync(() =>
                {
                    var container = CallbacksList.ItemContainerGenerator.ContainerFromItem(target) as FrameworkElement;
                    container?.BringIntoView();
                }, DispatcherPriority.Loaded);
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
            ThemeButton.ToolTip = light ? "Тёмная тема" : "Светлая тема";
            UpdateSettingsView();
        }

        private void UpdateSoundButton()
        {
            SoundButton.Content = _settings.SoundEnabled ? "🔊" : "🔕";
            SoundButton.ToolTip = _settings.SoundEnabled
                ? "Звук уведомлений включён (нажмите, чтобы выключить)"
                : "Звук выключен (нажмите, чтобы включить)";
            UpdateSettingsView();
        }

        // ============================================================
        // НАСТРОЙКИ
        // ============================================================

        private void SettingsTab_Click(object sender, RoutedEventArgs e) => SwitchTab(Tab.Settings);

        /// <summary>Кнопки разницы с Москвой: «Авто», затем −1 … +9 часов.</summary>
        private void BuildOffsetChips()
        {
            OffsetChips.Children.Clear();

            var auto = new Button
            {
                Style = (Style)FindResource("TabButton"),
                Content = "Авто (Windows: " + MoscowTime.FormatOffset(MoscowTime.AutoOffsetHours) + ")",
                DataContext = null,
                Margin = new Thickness(0, 0, 6, 6)
            };
            auto.Click += OffsetChip_Click;
            OffsetChips.Children.Add(auto);

            for (int h = -1; h <= 9; h++)
            {
                var chip = new Button
                {
                    Style = (Style)FindResource("TabButton"),
                    Content = h == 0 ? "МСК" : (h > 0 ? "МСК+" : "МСК−") + Math.Abs(h),
                    DataContext = h,
                    ToolTip = h == 0 ? "Компьютер живёт по Москве" : "Компьютер на " + Math.Abs(h) + " ч " + (h > 0 ? "впереди" : "позади") + " Москвы",
                    Margin = new Thickness(0, 0, 6, 6),
                    MinWidth = 64
                };
                chip.Click += OffsetChip_Click;
                OffsetChips.Children.Add(chip);
            }
        }

        private void OffsetChip_Click(object sender, RoutedEventArgs e)
        {
            int? offset = (sender as FrameworkElement)?.DataContext as int?;

            _settings.MoscowTimeOffset = offset;
            MoscowTime.ManualOffsetHours = offset;
            _storage.SaveSettings(_settings);

            // Пересчитываем всё, что зависит от московского времени.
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
                int? value = chip.DataContext as int?;
                chip.Tag = value == _settings.MoscowTimeOffset ? "active" : null;
            }

            DateTime local = DateTime.Now;
            DateTime moscow = MoscowTime.Now;
            OffsetPreviewText.Text = "На компьютере сейчас " + local.ToString("HH:mm") + ",  в Москве " + moscow.ToString("HH:mm")
                + "  (" + MoscowTime.FormatOffset(MoscowTime.EffectiveOffsetHours)
                + (_settings.MoscowTimeOffset.HasValue ? ", задано вручную" : ", автоматически") + ")";

            bool light = ThemeManager.Current == ThemeManager.Light;
            ThemeLightChip.Tag = light ? "active" : null;
            ThemeDarkChip.Tag = light ? null : "active";
            SoundOnChip.Tag = _settings.SoundEnabled ? "active" : null;
            SoundOffChip.Tag = _settings.SoundEnabled ? null : "active";

            DataFolderText.Text = "Папка с данными: " + _storage.DataFolder;
            ImportStatusText.Text = _settings.ImportedFromLessonForm
                ? "Данные из LessonForm импортированы (" + LessonFormImporter.SourceFolder + ")."
                : "Импорт из LessonForm не выполнялся.";

            AboutText.Text = "Запись на вводный урок, версия "
                + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3)
                + "  ·  Иван Доронин, t.me/give_pls";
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

        private void TestSound_Click(object sender, RoutedEventArgs e)
        {
            new SoundService(() => true).PlayNotification();
        }

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(_storage.DataFolder) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _ = ShowToast("Не удалось открыть папку: " + ex.Message);
            }
        }

        private void ReimportLessonForm_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult answer = MessageBox.Show(this,
                "Добавить из LessonForm назначения и перезвоны, которых здесь нет?\n\n"
                + "Дублей не будет, но записи, которые вы удалили здесь, вернутся.",
                "Импорт из LessonForm", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            LessonFormImporter.Result result = LessonFormImporter.Import(_bookings, _callbacks);
            if (result.Error != null)
            {
                MessageBox.Show(this, "Не удалось импортировать: " + result.Error, "Импорт из LessonForm",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings.ImportedFromLessonForm = true;
            _settings.ImportedAllBookings = true;
            _storage.SaveSettings(_settings);
            SaveAll();
            RefreshAll();
            UpdateSettingsView();
            _ = ShowToast("Добавлено: назначений " + result.Bookings + ", перезвонов " + result.Callbacks, 5000);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        [DllImport("user32.dll")]
        private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        private void FlashTaskbar()
        {
            if (IsActive)
            {
                return;
            }

            try
            {
                var info = new FLASHWINFO
                {
                    hwnd = new WindowInteropHelper(this).Handle,
                    dwFlags = 3 | 12, // FLASHW_ALL | FLASHW_TIMERNOFG
                    uCount = uint.MaxValue,
                    dwTimeout = 0
                };
                info.cbSize = (uint)Marshal.SizeOf(info);
                FlashWindowEx(ref info);
            }
            catch
            {
            }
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

            BookingsTabButton.Tag = tab == Tab.Bookings ? "active" : null;
            CallbacksTabButton.Tag = tab == Tab.Callbacks ? "active" : null;
            HistoryTabButton.Tag = tab == Tab.History ? "active" : null;
            SettingsTabButton.Tag = tab == Tab.Settings ? "active" : null;

            BookingsView.Visibility = tab == Tab.Bookings ? Visibility.Visible : Visibility.Collapsed;
            CallbacksView.Visibility = tab == Tab.Callbacks ? Visibility.Visible : Visibility.Collapsed;
            HistoryView.Visibility = tab == Tab.History ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = tab == Tab.Settings ? Visibility.Visible : Visibility.Collapsed;
            RightPanel.Visibility = tab == Tab.Settings ? Visibility.Collapsed : Visibility.Visible;

            BookingForm.Visibility = BookingsView.Visibility;
            CallbackForm.Visibility = CallbacksView.Visibility;
            HistoryFilters.Visibility = HistoryView.Visibility;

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

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.D1 || e.Key == Key.NumPad1) { SwitchTab(Tab.Bookings); e.Handled = true; }
                if (e.Key == Key.D2 || e.Key == Key.NumPad2) { SwitchTab(Tab.Callbacks); e.Handled = true; }
                if (e.Key == Key.D3 || e.Key == Key.NumPad3) { SwitchTab(Tab.History); e.Handled = true; }
                if (e.Key == Key.D4 || e.Key == Key.NumPad4) { SwitchTab(Tab.Settings); e.Handled = true; }
                if (e.Key == Key.F)
                {
                    TextBox box = _tab == Tab.Bookings ? BookingSearchBox : _tab == Tab.Callbacks ? CallbackSearchBox : HistorySearchBox;
                    if (_tab == Tab.Settings) { SwitchTab(Tab.History); }
                    box.Focus();
                    box.SelectAll();
                    e.Handled = true;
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
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;

            if (_tab == Tab.Bookings)
            {
                SubmitBooking();
            }
            else if (_tab == Tab.Callbacks)
            {
                SubmitCallback();
            }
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

        /// <summary>
        /// Как в LessonForm: на вкладке только назначения, СОЗДАННЫЕ сегодня
        /// (по часам компьютера), без разбивки по дням урока.
        /// Сначала «Нужно записать», затем «Записаны» — каждая стопка по времени урока.
        /// При поиске — совпадения среди всех записей, включая прошлые дни.
        /// </summary>
        private void RefreshBookings()
        {
            if (!_ready)
            {
                return;
            }

            DateTime workDay = DateTime.Today;
            string query = BookingSearchBox.Text.Trim();
            var items = new List<object>();

            List<Booking> today = _bookings.Where(b => b.CreatedAt.Date == workDay).ToList();
            BookingsTabCount.Text = today.Count > 0 ? today.Count.ToString() : "";

            if (query.Length > 0)
            {
                List<Booking> foundToday = today.Where(b => PhoneFormatter.Matches(b.Phone, b.Comment, query))
                    .OrderBy(b => b.LessonDateTime).ToList();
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
                BookingsEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                BookingsList.ItemsSource = items;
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

            BookingsList.ItemsSource = items;
            BookingsEmptyText.Text = "Сегодня назначений ещё нет";
            BookingsEmptyText.Visibility = today.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            ListTitleText.Text = "Назначения сегодня — " + today.Count;
            BookingsCountText.Text = workDay.ToString("d MMMM, dddd", Ru) + "   ·   записать: " + todo.Count + "   ·   записаны: " + done.Count;
        }

        private static string DayTitle(DateTime date, DateTime today)
        {
            if (date == today) return "Сегодня";
            if (date == today.AddDays(1)) return "Завтра";
            if (date == today.AddDays(2)) return "Послезавтра";
            if (date == today.AddDays(-1)) return "Вчера";
            return date.ToString("d MMMM, dddd", Ru);
        }

        /// <summary>
        /// Перезвоны: просроченные ВСЕГДА сверху (самые старые первыми),
        /// дальше по дням и времени; закрытые — внизу:
        /// дозвонились/запись → отказ → не дозвонились совсем.
        /// </summary>
        private void RefreshCallbacks()
        {
            if (!_ready)
            {
                return;
            }

            DateTime now = MoscowTime.Now;
            DateTime today = now.Date;
            string query = CallbackSearchBox.Text.Trim();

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

            // Пересоздаём источник — шаблоны перечитают состояние карточек.
            CallbacksList.ItemsSource = null;
            CallbacksList.ItemsSource = items;
            CallbacksEmptyText.Text = query.Length > 0 || _callbackFilter != CallbackFilter.All ? "Ничего не найдено" : "Перезвонов нет";
            CallbacksEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            int todayLeft = active.Count(c => !c.IsOverdue && c.CallbackDateTime.Date == today);
            CallbacksCountText.Text = "Просрочено: " + overdueAll.Count + "   ·   ещё сегодня: " + todayLeft + "   ·   в работе: " + active.Count;

            CallbacksTabCount.Text = active.Count > 0 ? active.Count.ToString() : "";
            OverdueBadge.Visibility = overdueAll.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            OverdueBadgeText.Text = overdueAll.Count.ToString();

            _lastOverdueKey = string.Join(",", overdueAll.Select(c => c.Id));

            SyncNotificationWindow();
        }

        /// <summary>История: назначения, созданные в прошлые дни (новые сверху).</summary>
        private void RefreshHistory()
        {
            if (!_ready)
            {
                return;
            }

            DateTime workDay = DateTime.Today;
            IEnumerable<Booking> result = _bookings.Where(b => b.CreatedAt.Date != workDay);

            if (HistoryDatePicker.SelectedDate.HasValue)
            {
                DateTime date = HistoryDatePicker.SelectedDate.Value.Date;
                result = result.Where(x => x.CreatedAt.Date == date);
            }

            string search = HistorySearchBox.Text.Trim();
            result = result.Where(x => PhoneFormatter.Matches(x.Phone, x.Comment, search));

            List<Booking> list = result.OrderByDescending(x => x.CreatedAt).ToList();
            HistoryList.ItemsSource = list;
            HistoryCountText.Text = "Записей: " + list.Count;
            HistoryEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ============================================================
        // СПИСОК НАЗНАЧЕНИЙ: день и поиск
        // ============================================================

        private void BookingSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshBookings();

        private void CallbackSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshCallbacks();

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
            FilterAll.Tag = _callbackFilter == CallbackFilter.All ? "active" : null;
            FilterOverdue.Tag = _callbackFilter == CallbackFilter.Overdue ? "active" : null;
            FilterToday.Tag = _callbackFilter == CallbackFilter.Today ? "active" : null;
            FilterTomorrow.Tag = _callbackFilter == CallbackFilter.Tomorrow ? "active" : null;
            FilterClosed.Tag = _callbackFilter == CallbackFilter.Closed ? "active" : null;
        }

        // ============================================================
        // ФОРМА НАЗНАЧЕНИЯ
        // ============================================================

        private void BookingDateQuick_Click(object sender, RoutedEventArgs e)
        {
            int days = int.Parse((string)((Button)sender).Tag);
            BookingDatePicker.SelectedDate = MoscowTime.Today.AddDays(days);
        }

        private void BookingDatePicker_SelectedDateChanged(object sender, RoutedEventArgs e)
        {
            RebuildBookingSlots();
        }

        /// <summary>
        /// Кнопки часов 09:00–21:00. Время заранее не выбирается —
        /// сотрудник выбирает его сам, чтобы не записать на «случайное» время.
        /// </summary>
        private void RebuildBookingSlots()
        {
            if (!_ready)
            {
                return;
            }

            DateTime now = MoscowTime.Now;
            DateTime date = (BookingDatePicker.SelectedDate ?? now.Date).Date;

            BookingSlotsGrid.Children.Clear();

            TimeSpan? keep = _bookingTime;
            _bookingTime = null;

            foreach (int hour in LessonHours)
            {
                TimeSpan time = TimeSpan.FromHours(hour);
                DateTime slot = date + time;

                // На один час можно записать сколько угодно учеников (преподавателей много):
                // уже записанные только показываются счётчиком, время не блокируется.
                List<Booking> already = _bookings.Where(b => b.LessonDateTime == slot && b != _editingBooking).ToList();
                bool isPast = slot < now && !(_editingBooking != null && _editingBooking.LessonDateTime == slot);

                var rb = new RadioButton
                {
                    Style = (Style)FindResource("SlotButton"),
                    Content = hour.ToString("00") + ":00" + (already.Count > 0 ? "  •" + already.Count : ""),
                    GroupName = "BookingSlots",
                    DataContext = time,
                    IsEnabled = !isPast,
                    Tag = already.Count > 0 ? "busy" : null,
                    Height = 32
                };

                if (already.Count > 0)
                {
                    rb.ToolTip = "Уже записано на " + hour.ToString("00") + ":00 — " + already.Count + ": "
                        + string.Join(", ", already.Select(b => b.Phone));
                }

                rb.Checked += (s, e) =>
                {
                    _bookingTime = (TimeSpan)((RadioButton)s).DataContext;
                    UpdateWhenText(BookingWhenText, BookingDatePicker.SelectedDate, _bookingTime);
                };

                if (rb.IsEnabled && keep.HasValue && keep.Value == time)
                {
                    rb.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                }

                BookingSlotsGrid.Children.Add(rb);
            }

            UpdateWhenText(BookingWhenText, BookingDatePicker.SelectedDate, _bookingTime);
        }

        /// <summary>
        /// Строка под выбором времени: полная дата и время в том виде, в каком они
        /// будут скопированы («19.11.2026 15:00:00»), плюс день недели.
        /// </summary>
        private void UpdateWhenText(TextBlock target, DateTime? date, TimeSpan? time)
        {
            if (!date.HasValue || !time.HasValue)
            {
                target.Text = "Выберите время";
                target.FontWeight = FontWeights.Normal;
                target.SetResourceReference(TextBlock.ForegroundProperty, "HintTextBrush");
                return;
            }

            DateTime when = date.Value.Date + time.Value;
            target.Text = when.ToString("dd.MM.yyyy HH:mm:ss") + "   ·   " + when.ToString("dddd, d MMMM", Ru);
            target.FontWeight = FontWeights.SemiBold;
            target.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        }

        private void BookingSubmit_Click(object sender, RoutedEventArgs e) => SubmitBooking();

        private async void SubmitBooking()
        {
            string phoneInput = BookingPhoneBox.Text.Trim();
            string comment = BookingCommentBox.Text.Trim();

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


            // Повтор номера: предупреждаем, второе нажатие подтверждает.
            Booking duplicate = _bookings.FirstOrDefault(b => b != _editingBooking && PhoneFormatter.IsSame(b.Phone, phone));
            string confirmKey = "b|" + phone + "|" + when.Ticks;
            if (duplicate != null && _duplicateConfirmKey != confirmKey)
            {
                _duplicateConfirmKey = confirmKey;
                ShowFormError(BookingErrorText, "У этого номера уже есть запись на " + duplicate.DateTimeText
                    + ". Нажмите «Добавить» ещё раз, чтобы всё равно сохранить.");
                return;
            }

            _duplicateConfirmKey = null;
            string message;
            DateTime now = MoscowTime.Now;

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
                var booking = new Booking
                {
                    Phone = phone,
                    Comment = comment,
                    LessonDateTime = when,
                    CreatedAt = DateTime.Now,
                    CallbackId = _pendingCallback?.Id
                };
                _bookings.Add(booking);
                message = "Запись добавлена: " + when.ToString("dd.MM HH:mm");

                if (_pendingCallback != null)
                {
                    CallbackLogic.MarkConverted(_pendingCallback, booking, now);
                    message += "  ·  перезвон закрыт";
                    _pendingCallback = null;
                    FromCallbackBanner.Visibility = Visibility.Collapsed;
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
            BookingPhoneBox.Clear();
            BookingCommentBox.Clear();
            _bookingTime = null;
            HideFormError(BookingErrorText);
            RebuildBookingSlots();
            BookingPhoneBox.Focus();
        }

        private void EditBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Booking b))
            {
                return;
            }

            _editingBooking = b;
            BookingFormTitle.Text = "Редактирование записи";
            BookingSubmitButton.Content = "Сохранить   (Enter)";
            BookingCancelEditButton.Visibility = Visibility.Visible;
            HideFormError(BookingErrorText);

            BookingPhoneBox.Text = b.Phone;
            BookingCommentBox.Text = b.Comment;
            _bookingTime = b.LessonDateTime.TimeOfDay;
            BookingDatePicker.SelectedDate = b.LessonDateTime.Date;
            _bookingTime = b.LessonDateTime.TimeOfDay;
            RebuildBookingSlots();

            BookingPhoneBox.Focus();
            BookingPhoneBox.SelectAll();
        }

        private void ExitBookingEdit()
        {
            _editingBooking = null;
            BookingFormTitle.Text = _pendingCallback != null ? "Запись из перезвона" : "Новая запись";
            BookingSubmitButton.Content = "Добавить запись   (Enter)";
            BookingCancelEditButton.Visibility = Visibility.Collapsed;
        }

        private async void DeleteBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Booking b))
            {
                return;
            }

            if (_editingBooking == b)
            {
                CancelEdit();
            }

            List<Booking> source = _bookings;
            int index = source.IndexOf(b);
            source.Remove(b);

            SaveAll();
            RefreshBookings();
            RefreshHistory();
            RebuildBookingSlots();

            await ShowToast("Запись " + b.Phone + " удалена", 6000, "Отменить", () =>
            {
                if (!source.Contains(b))
                {
                    source.Insert(Math.Min(index, source.Count), b);
                    SaveAll();
                    RefreshBookings();
                    RefreshHistory();
                    RebuildBookingSlots();
                }
            });
        }

        // ---- галочки в карточке ----

        private void BookingRecorded_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Booking b))
            {
                return;
            }

            b.IsBooked = !b.IsBooked;
            SaveAll();
            RefreshBookings();
        }

        private void BookingSlots_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is Booking b))
            {
                return;
            }

            b.IsSlots = !b.IsSlots;
            SaveAll();
            RefreshBookings();
        }

        // ---- копирование в карточке ----

        private async void CopyBookingDateTime_Click(object sender, MouseButtonEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Booking b) || !CopyToClipboard(b.DateTimeText))
            {
                return;
            }

            b.CopiedDateTime = true;
            await AfterBookingCopy(b, "дата и время");
        }

        private async void CopyBookingComment_Click(object sender, MouseButtonEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Booking b) || !b.HasComment || !CopyToClipboard(b.Comment))
            {
                return;
            }

            b.CopiedComment = true;
            await AfterBookingCopy(b, "комментарий");
        }

        private async void CopyBookingPhone_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Booking b && CopyToClipboard(b.Phone))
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

            await ShowToast(!wasBooked && b.IsBooked
                ? "Скопировано: " + what + "  ·  отмечено «Записать» ✓"
                : "Скопировано: " + what);
        }

        // ---- Перезвонил → Запись ----

        private void CallbackToBooking_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

            if (_editingBooking != null)
            {
                ExitBookingEdit();
            }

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
            FromCallbackBanner.Visibility = Visibility.Visible;

            _ = ShowToast("Выберите дату и время урока и нажмите «Добавить»");
        }

        private void CancelFromCallback_Click(object sender, RoutedEventArgs e) => CancelFromCallback();

        private void CancelFromCallback()
        {
            _pendingCallback = null;
            FromCallbackBanner.Visibility = Visibility.Collapsed;
            BookingFormTitle.Text = _editingBooking != null ? "Редактирование записи" : "Новая запись";
            BookingPhoneBox.Clear();
            BookingCommentBox.Clear();
        }

        // ============================================================
        // ФОРМА ПЕРЕЗВОНА
        // ============================================================

        private void CallbackDateQuick_Click(object sender, RoutedEventArgs e)
        {
            int days = int.Parse((string)((Button)sender).Tag);
            CallbackDatePicker.SelectedDate = MoscowTime.Today.AddDays(days);
        }

        private void CallbackDatePicker_SelectedDateChanged(object sender, RoutedEventArgs e) => RebuildCallbackSlots();

        /// <summary>Быстрые кнопки: +15/30/60/120 минут от текущего времени или «завтра 9:00».</summary>
        private void CallbackQuick_Click(object sender, RoutedEventArgs e)
        {
            string tag = (string)((Button)sender).Tag;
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

        /// <summary>
        /// Сетка времени 09:00–21:00 МСК с шагом 15 минут:
        /// строка = час, 4 колонки = :00 :15 :30 :45. Всё видно без прокрутки.
        /// </summary>
        private void RebuildCallbackSlots()
        {
            if (!_ready)
            {
                return;
            }

            DateTime now = MoscowTime.Now;
            DateTime date = (CallbackDatePicker.SelectedDate ?? now.Date).Date;

            Grid grid = CallbackSlotsGrid;
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            for (int i = 0; i < 4; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }

            Dictionary<DateTime, List<Callback>> busy = _callbacks
                .Where(c => c.IsActive && c != _editingCallback && c.CallbackDateTime.Date == date)
                .GroupBy(c => c.CallbackDateTime)
                .ToDictionary(g => g.Key, g => g.ToList());

            TimeSpan? keep = _callbackTime;
            _callbackTime = null;

            int row = 0;
            for (int hour = 9; hour <= 21; hour++, row++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = hour.ToString("00"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
                Grid.SetRow(label, row);
                grid.Children.Add(label);

                for (int q = 0; q < 4; q++)
                {
                    TimeSpan time = new TimeSpan(hour, q * 15, 0);
                    if (time > CallbackScheduler.DayEnd)
                    {
                        break;
                    }

                    DateTime slot = date + time;
                    bool isPast = slot < now.AddMinutes(-14)
                        && !(_editingCallback != null && _editingCallback.CallbackDateTime == slot);

                    var rb = new RadioButton
                    {
                        Style = (Style)FindResource("SlotButton"),
                        Content = ":" + (q * 15).ToString("00"),
                        GroupName = "CallbackSlots",
                        DataContext = time,
                        IsEnabled = !isPast,
                        ToolTip = time.ToString(@"hh\:mm")
                    };

                    if (busy.TryGetValue(slot, out List<Callback> here))
                    {
                        rb.Tag = "busy";
                        rb.Content = ":" + (q * 15).ToString("00") + " •" + here.Count;
                        rb.ToolTip = time.ToString(@"hh\:mm") + " — уже есть: " + string.Join(", ", here.Select(c => c.Phone));
                    }

                    rb.Checked += (s, e) =>
                    {
                        _callbackTime = (TimeSpan)((RadioButton)s).DataContext;
                        UpdateWhenText(CallbackWhenText, CallbackDatePicker.SelectedDate, _callbackTime);
                    };

                    if (rb.IsEnabled && keep.HasValue && keep.Value == time)
                    {
                        rb.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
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
            string phoneInput = CallbackPhoneBox.Text.Trim();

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

            string bitrix = CallbackBitrixBox.Text.Trim();
            if (bitrix.Length > 0 && !IsWebLink(bitrix))
            {
                ShowFormError(CallbackErrorText, "Ссылка Bitrix должна начинаться с http:// или https://");
                return;
            }

            string phone = PhoneFormatter.Normalize(phoneInput);
            string comment = CallbackCommentBox.Text.Trim();
            DateTime when = CallbackDatePicker.SelectedDate.Value.Date + _callbackTime.Value;
            string message;

            if (_editingCallback != null)
            {
                Callback c = _editingCallback;
                bool phoneChanged = !PhoneFormatter.IsSame(c.Phone, phone);
                bool commentChanged = c.Comment != comment;
                string oldBitrix = c.BitrixUrl ?? "";

                CallbackLogic.Reschedule(c, when);

                if (phoneChanged)
                {
                    c.ClientId = Callback.ComputeClientId(phone);
                }

                if (phoneChanged || commentChanged)
                {
                    c.AddEvent(CallbackEventType.Edited, phoneChanged ? "номер" : "комментарий");
                }

                if (oldBitrix != bitrix)
                {
                    c.AddEvent(oldBitrix.Length == 0 ? CallbackEventType.BitrixLinkAdded : CallbackEventType.BitrixLinkChanged);
                }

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
                    ShowFormError(CallbackErrorText, "Для этого номера уже есть перезвон на " + existing.DueText
                        + ". Нажмите «Добавить» ещё раз, чтобы создать второй.");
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
                if (bitrix.Length > 0)
                {
                    callback.AddEvent(CallbackEventType.BitrixLinkAdded);
                }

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
            CallbackPhoneBox.Clear();
            CallbackCommentBox.Clear();
            CallbackBitrixBox.Clear();
            _callbackTime = null;
            HideFormError(CallbackErrorText);
            RebuildCallbackSlots();
            CallbackPhoneBox.Focus();
        }

        private void EditCallback_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

            _editingCallback = c;
            CallbackFormTitle.Text = "Изменить / перенести";
            CallbackSubmitButton.Content = "Сохранить   (Enter)";
            CallbackCancelEditButton.Visibility = Visibility.Visible;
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
            CallbackCancelEditButton.Visibility = Visibility.Collapsed;
        }

        private async void DeleteCallback_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

            if (_editingCallback == c)
            {
                CancelEdit();
            }

            if (_pendingCallback == c)
            {
                CancelFromCallback();
            }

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

        /// <summary>
        /// «Не дозвонился»: через час от ТЕКУЩЕГО времени; второй недозвон за день —
        /// на завтра, во время, когда ещё не звонили; третий подряд — «не дозвонились совсем».
        /// </summary>
        private async void CallbackFailed_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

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
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

            CallbackLogic.MarkCompleted(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            await ShowToast("Дозвонились ✓", 5000, "Вернуть", () => RestoreCallback(c));
        }

        private async void CallbackRejected_Click(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.Tag is Callback c))
            {
                return;
            }

            CallbackLogic.MarkRejected(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            await ShowToast("Отказ: " + c.Phone, 5000, "Вернуть", () => RestoreCallback(c));
        }

        private void CallbackRestore_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Callback c)
            {
                RestoreCallback(c);
            }
        }

        private void RestoreCallback(Callback c)
        {
            if (!_callbacks.Contains(c))
            {
                return;
            }

            CallbackLogic.Restore(c, MoscowTime.Now);
            SaveAll();
            RefreshCallbacks();
            RebuildCallbackSlots();
            _ = ShowToast("Возвращён в работу: перезвон на " + c.DueText + " (можно изменить ✎)");
        }

        private void ToggleHistory_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Callback c)
            {
                c.ShowHistory = !c.ShowHistory;
                RefreshCallbacks();
            }
        }

        private void OpenBitrix_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Callback c && IsWebLink(c.BitrixUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(c.BitrixUrl.Trim()) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    _ = ShowToast("Не удалось открыть ссылку: " + ex.Message);
                }
            }
        }

        private static bool IsWebLink(string url) =>
            Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out Uri uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        private async void CopyCallbackPhone_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Callback c && CopyToClipboard(c.Phone))
            {
                await ShowToast("Скопировано: номер");
            }
        }

        private async void CopyCallbackComment_Click(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Callback c && c.HasComment && CopyToClipboard(c.Comment))
            {
                await ShowToast("Скопировано: комментарий");
            }
        }

        // ============================================================
        // ИСТОРИЯ
        // ============================================================

        private void HistoryFilter_Changed(object sender, RoutedEventArgs e) => RefreshHistory();

        private void ResetHistory_Click(object sender, RoutedEventArgs e)
        {
            HistoryDatePicker.SelectedDate = null;
            HistorySearchBox.Clear();
            RefreshHistory();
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

        private readonly Dictionary<TextBlock, int> _errorVersions = new Dictionary<TextBlock, int>();

        /// <summary>Ошибка прямо в форме (вместо всплывающих окон), скрывается сама.</summary>
        private async void ShowFormError(TextBlock target, string text)
        {
            int version = (_errorVersions.TryGetValue(target, out int v) ? v : 0) + 1;
            _errorVersions[target] = version;

            target.Text = text;
            target.Visibility = Visibility.Visible;

            await Task.Delay(6000);
            if (_errorVersions[target] == version)
            {
                HideFormError(target);
            }
        }

        private void HideFormError(TextBlock target)
        {
            target.Visibility = Visibility.Collapsed;
            _errorVersions[target] = (_errorVersions.TryGetValue(target, out int v) ? v : 0) + 1;
        }

        private async void CopyText_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text) && CopyToClipboard(tb.Text))
            {
                await ShowToast("Скопировано");
            }
        }

        /// <summary>Буфер обмена иногда занят другой программой — пробуем несколько раз.</summary>
        private bool CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            for (int i = 0; i < 6; i++)
            {
                try
                {
                    Clipboard.SetDataObject(text, true);
                    return true;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(40);
                }
            }

            _ = ShowToast("Не удалось скопировать — буфер обмена занят");
            return false;
        }

        private void Copyable_MouseEnter(object sender, MouseEventArgs e)
        {
            if (sender is TextBlock tb) tb.TextDecorations = TextDecorations.Underline;
        }

        private void Copyable_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is TextBlock tb) tb.TextDecorations = null;
        }

        /// <summary>Короткое сообщение внизу; при необходимости — с кнопкой («Отменить», «Вернуть»).</summary>
        private async Task ShowToast(string message, int durationMs = 1800, string actionText = null, Action action = null)
        {
            int version = ++_toastVersion;
            ToastText.Text = message;
            _toastAction = action;

            ToastActionButton.Content = actionText;
            ToastActionButton.Visibility = action != null ? Visibility.Visible : Visibility.Collapsed;
            Toast.Padding = action != null ? new Thickness(18, 6, 6, 6) : new Thickness(18, 9, 18, 9);
            Toast.Visibility = Visibility.Visible;

            await Task.Delay(durationMs);

            if (version == _toastVersion)
            {
                Toast.Visibility = Visibility.Collapsed;
                _toastAction = null;
            }
        }

        private void ToastAction_Click(object sender, RoutedEventArgs e)
        {
            Action action = _toastAction;
            _toastAction = null;
            _toastVersion++;
            Toast.Visibility = Visibility.Collapsed;
            action?.Invoke();
        }
    }
}
