using LessonRecorder.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace LessonRecorder
{
    /// <summary>
    /// Одно окно уведомлений поверх всех программ (правый нижний угол).
    /// Новые наступившие перезвоны добавляются в него, а не открывают новые окна.
    /// Окно не забирает фокус — можно продолжать печатать в другой программе.
    /// </summary>
    public partial class NotificationWindow : Window
    {
        public class Item
        {
            public Guid Id { get; set; }
            public string Phone { get; set; }
            public string Comment { get; set; }
            public string TimeText { get; set; }
            public Brush TimeBrush { get; set; }
        }

        private readonly ObservableCollection<Item> _items = new ObservableCollection<Item>();

        public event Action<Guid> OpenRequested;

        /// <summary>Отложить: id перезвонов и минуты.</summary>
        public event Action<IList<Guid>, int> SnoozeRequested;

        public NotificationWindow()
        {
            InitializeComponent();
            ItemsList.ItemsSource = _items;
            SizeChanged += (s, e) => PositionWindow();
        }

        public int Count => _items.Count;

        public void AddOrUpdate(IEnumerable<Callback> callbacks, DateTime now)
        {
            foreach (Callback c in callbacks)
            {
                Item existing = _items.FirstOrDefault(i => i.Id == c.Id);
                if (existing != null)
                {
                    _items.Remove(existing);
                }

                bool late = (now - c.CallbackDateTime).TotalMinutes >= 15;

                _items.Add(new Item
                {
                    Id = c.Id,
                    Phone = c.Phone,
                    Comment = string.IsNullOrWhiteSpace(c.Comment) ? "без комментария" : c.Comment,
                    TimeText = c.CallbackDateTime.Date == now.Date ? c.TimeText : c.DueText,
                    TimeBrush = (Brush)FindResource(late ? "RedBrush" : "AccentBrush")
                });
            }

            UpdateHeader();
        }

        /// <summary>Убирает из окна перезвоны, которые уже обработаны в основном окне.</summary>
        public void RemoveWhere(Func<Guid, bool> shouldRemove)
        {
            foreach (Item item in _items.Where(i => shouldRemove(i.Id)).ToList())
            {
                _items.Remove(item);
            }

            if (_items.Count == 0)
            {
                Close();
                return;
            }

            UpdateHeader();
        }

        private void UpdateHeader()
        {
            SubtitleText.Text = _items.Count == 1
                ? "1 клиент ждёт звонка"
                : _items.Count + " клиентов ждут звонка";
            SnoozeAllButton.Visibility = _items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PositionWindow()
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - ActualHeight - 8;
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                OpenRequested?.Invoke(id);
            }
        }

        private void SnoozeOne_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                SnoozeRequested?.Invoke(new List<Guid> { id }, 10);
                RemoveWhere(x => x == id);
            }
        }

        private void SnoozeAll_Click(object sender, RoutedEventArgs e)
        {
            SnoozeRequested?.Invoke(_items.Select(i => i.Id).ToList(), 10);
            _items.Clear();
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
