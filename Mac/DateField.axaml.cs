using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using LessonRecorder.Services;
using System;
using System.Globalization;

namespace LessonRecorder
{
    /// <summary>
    /// Поле выбора даты с календарём в стиле приложения
    /// (понедельник — первый день, сегодня обведено, колесо листает месяцы).
    /// </summary>
    public partial class DateField : UserControl
    {
        private static readonly CultureInfo Ru = new CultureInfo("ru-RU");
        private static readonly string[] WeekDays = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

        public static readonly StyledProperty<DateTime?> SelectedDateProperty =
            AvaloniaProperty.Register<DateField, DateTime?>(nameof(SelectedDate));

        public static readonly StyledProperty<bool> AllowEmptyProperty =
            AvaloniaProperty.Register<DateField, bool>(nameof(AllowEmpty));

        public event EventHandler SelectedDateChanged;

        private DateTime _month;

        public DateField()
        {
            InitializeComponent();

            foreach (string day in WeekDays)
            {
                var t = new TextBlock { Text = day, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2) };
                t.Classes.Add("secondary");
                WeekHeader.Children.Add(t);
            }

            CalendarPopup.Opened += (s, e) =>
            {
                DateTime basis = SelectedDate ?? MoscowTime.Today;
                _month = new DateTime(basis.Year, basis.Month, 1);
                ClearButton.IsVisible = AllowEmpty;
                BuildDays();
            };

            UpdateText();
        }

        public DateTime? SelectedDate
        {
            get => GetValue(SelectedDateProperty);
            set => SetValue(SelectedDateProperty, value);
        }

        public bool AllowEmpty
        {
            get => GetValue(AllowEmptyProperty);
            set => SetValue(AllowEmptyProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == SelectedDateProperty)
            {
                UpdateText();
                SelectedDateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void UpdateText()
        {
            if (DateText == null)
            {
                return;
            }

            if (!SelectedDate.HasValue)
            {
                DateText.Text = "Любая дата";
                DateText.Classes.Set("hint", true);
                return;
            }

            DateText.Classes.Set("hint", false);
            DateTime date = SelectedDate.Value.Date;
            DateTime today = MoscowTime.Today;
            string prefix = date == today ? "Сегодня, " : date == today.AddDays(1) ? "Завтра, " : "";
            DateText.Text = prefix + date.ToString(prefix.Length > 0 ? "d MMMM" : "ddd, d MMMM", Ru);
        }

        private void Field_Click(object sender, RoutedEventArgs e) => CalendarPopup.IsOpen = !CalendarPopup.IsOpen;

        private void PrevMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(-1);

        private void NextMonth_Click(object sender, RoutedEventArgs e) => ShiftMonth(1);

        private void Calendar_Wheel(object sender, PointerWheelEventArgs e)
        {
            ShiftMonth(e.Delta.Y > 0 ? -1 : 1);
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
            int offset = ((int)_month.DayOfWeek + 6) % 7;
            DateTime start = _month.AddDays(-offset);

            for (int i = 0; i < 42; i++)
            {
                DateTime day = start.AddDays(i);
                var button = new Button { Content = day.Day.ToString(), Tag = day };
                button.Classes.Add("day");

                if (SelectedDate.HasValue && SelectedDate.Value.Date == day) button.Classes.Add("selected");
                else if (day.Month != _month.Month) button.Classes.Add("other");
                else if (day == today) button.Classes.Add("today");
                else if (day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday) button.Classes.Add("weekend");

                ToolTip.SetTip(button, day.ToString("dddd, d MMMM", Ru));
                button.Click += (s, e) =>
                {
                    SelectedDate = (DateTime)((Button)s).Tag;
                    CalendarPopup.IsOpen = false;
                };
                DaysGrid.Children.Add(button);
            }
        }

        private void Quick_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = MoscowTime.Today.AddDays(int.Parse((string)((Button)sender).Tag));
            CalendarPopup.IsOpen = false;
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            SelectedDate = null;
            CalendarPopup.IsOpen = false;
        }
    }
}
