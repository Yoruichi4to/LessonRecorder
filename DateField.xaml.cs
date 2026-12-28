using LessonRecorder.Services;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LessonRecorder
{
    /// <summary>
    /// Поле выбора даты в стиле приложения (вместо стандартного DatePicker):
    /// кнопка с датой и всплывающий календарь, понедельник — первый день,
    /// сегодня обведено, выбранный день — акцентом, колесо мыши листает месяцы.
    /// </summary>
    public partial class DateField : UserControl
    {
        private static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        private static readonly string[] WeekDays = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

        public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
            nameof(SelectedDate), typeof(DateTime?), typeof(DateField),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedDateChanged));

        public static readonly RoutedEvent SelectedDateChangedEvent = EventManager.RegisterRoutedEvent(
            nameof(SelectedDateChanged), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(DateField));

        /// <summary>Разрешить пустую дату («Любая дата») — для фильтров.</summary>
        public static readonly DependencyProperty AllowEmptyProperty = DependencyProperty.Register(
            nameof(AllowEmpty), typeof(bool), typeof(DateField), new PropertyMetadata(false, (d, e) => ((DateField)d).UpdateText()));

        public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
            nameof(EmptyText), typeof(string), typeof(DateField), new PropertyMetadata("Любая дата", (d, e) => ((DateField)d).UpdateText()));

        /// <summary>Показывать полную дату с днём недели («чт, 19 ноября»); иначе — «19.11.2026».</summary>
        public static readonly DependencyProperty LongFormatProperty = DependencyProperty.Register(
            nameof(LongFormat), typeof(bool), typeof(DateField), new PropertyMetadata(true, (d, e) => ((DateField)d).UpdateText()));

        private DateTime _month;

        public DateField()
        {
            InitializeComponent();

            foreach (string day in WeekDays)
            {
                var t = new TextBlock
                {
                    Text = day,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                t.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
                WeekHeader.Children.Add(t);
            }

            UpdateText();
        }

        public DateTime? SelectedDate
        {
            get => (DateTime?)GetValue(SelectedDateProperty);
            set => SetValue(SelectedDateProperty, value);
        }

        public bool AllowEmpty
        {
            get => (bool)GetValue(AllowEmptyProperty);
            set => SetValue(AllowEmptyProperty, value);
        }

        public string EmptyText
        {
            get => (string)GetValue(EmptyTextProperty);
            set => SetValue(EmptyTextProperty, value);
        }

        public bool LongFormat
        {
            get => (bool)GetValue(LongFormatProperty);
            set => SetValue(LongFormatProperty, value);
        }

        public event RoutedEventHandler SelectedDateChanged
        {
            add => AddHandler(SelectedDateChangedEvent, value);
            remove => RemoveHandler(SelectedDateChangedEvent, value);
        }

        private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var field = (DateField)d;
            field.UpdateText();
            field.RaiseEvent(new RoutedEventArgs(SelectedDateChangedEvent, field));
        }

        private void UpdateText()
        {
            if (DateText == null)
            {
                return;
            }

            if (!SelectedDate.HasValue)
            {
                DateText.Text = EmptyText;
                DateText.SetResourceReference(TextBlock.ForegroundProperty, "HintTextBrush");
                return;
            }

            DateTime date = SelectedDate.Value.Date;
            DateTime today = MoscowTime.Today;
            string prefix = date == today ? "Сегодня, " : date == today.AddDays(1) ? "Завтра, " : "";

            DateText.Text = LongFormat
                ? prefix + date.ToString(prefix.Length > 0 ? "d MMMM" : "ddd, d MMMM", Ru)
                : date.ToString("dd.MM.yyyy", Ru);
            DateText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        }

        // ---------------- Календарь ----------------

        private void Toggle_Checked(object sender, RoutedEventArgs e) => CalendarPopup.IsOpen = true;

        private void Toggle_Unchecked(object sender, RoutedEventArgs e) => CalendarPopup.IsOpen = false;

        private void Popup_Opened(object sender, EventArgs e)
        {
            DateTime basis = SelectedDate ?? MoscowTime.Today;
            _month = new DateTime(basis.Year, basis.Month, 1);
            ClearButton.Visibility = AllowEmpty ? Visibility.Visible : Visibility.Collapsed;
            Toggle.IsChecked = true;
            // Клик по самому полю, пока календарь открыт, не должен открывать его снова.
            Toggle.IsHitTestVisible = false;
            BuildDays();
        }

        private void Popup_Closed(object sender, EventArgs e)
        {
            Toggle.IsChecked = false;
            Dispatcher.BeginInvoke(new Action(() => Toggle.IsHitTestVisible = true));
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(-1);

        private void NextMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(1);

        private void Calendar_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            ShiftMonth(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        }

        private void ShiftMonth(int months)
        {
            _month = _month.AddMonths(months);
            BuildDays();
        }

        private void BuildDays()
        {
            string month = _month.ToString("MMMM yyyy", Ru);
            MonthText.Text = char.ToUpper(month[0]) + month.Substring(1);

            DaysGrid.Children.Clear();

            DateTime today = MoscowTime.Today;
            int offset = ((int)_month.DayOfWeek + 6) % 7; // понедельник = 0
            DateTime start = _month.AddDays(-offset);

            for (int i = 0; i < 42; i++)
            {
                DateTime day = start.AddDays(i);
                bool selected = SelectedDate.HasValue && SelectedDate.Value.Date == day;

                string state = selected ? "selected"
                    : day.Month != _month.Month ? "other"
                    : day == today ? "today"
                    : day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday ? "weekend"
                    : null;

                var button = new Button
                {
                    Content = day.Day.ToString(),
                    Style = (Style)FindResource("CalendarDayButton"),
                    Tag = state,
                    DataContext = day,
                    ToolTip = day.ToString("dddd, d MMMM", Ru)
                };
                button.Click += Day_Click;
                DaysGrid.Children.Add(button);
            }
        }

        private void Day_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = (DateTime)((FrameworkElement)sender).DataContext;
            CalendarPopup.IsOpen = false;
        }

        private void Quick_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = MoscowTime.Today.AddDays(int.Parse((string)((FrameworkElement)sender).Tag));
            CalendarPopup.IsOpen = false;
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = null;
            CalendarPopup.IsOpen = false;
        }
    }
}
