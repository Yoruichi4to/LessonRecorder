using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using LessonRecorder.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace LessonRecorder
{
    /// <summary>
    /// Одно окно уведомлений поверх всех программ (правый нижний угол экрана).
    /// Не забирает фокус. Новые наступившие перезвоны добавляются в него.
    /// </summary>
    public partial class NotificationWindow : Window
    {
        public class Item
        {
            public Guid Id { get; set; }
            public string Phone { get; set; }
            public string Comment { get; set; }
            public string TimeText { get; set; }
            public IBrush TimeBrush { get; set; }
        }

        private readonly ObservableCollection<Item> _items = new ObservableCollection<Item>();

        public event Action<Guid> OpenRequested;

        public event Action<IList<Guid>, int> SnoozeRequested;

        public NotificationWindow()
        {
            InitializeComponent();
            ItemsList.ItemsSource = _items;
            SizeChanged += (s, e) => PositionWindow();
            Opened += (s, e) => PositionWindow();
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
                object brush = null;
                Application.Current?.TryGetResource(late ? "RedBrush" : "AccentBrush", ActualThemeVariant, out brush);

                _items.Add(new Item
                {
                    Id = c.Id,
                    Phone = c.Phone,
                    Comment = string.IsNullOrWhiteSpace(c.Comment) ? "без комментария" : c.Comment,
                    TimeText = c.CallbackDateTime.Date == now.Date ? c.TimeText : c.DueText,
                    TimeBrush = brush as IBrush
                });
            }

            UpdateHeader();
        }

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
            SubtitleText.Text = _items.Count == 1 ? "1 клиент ждёт звонка" : _items.Count + " клиентов ждут звонка";
            SnoozeAllButton.IsVisible = _items.Count > 1;
        }

        private void PositionWindow()
        {
            Screen screen = Screens.Primary ?? Screens.All.FirstOrDefault();
            if (screen == null)
            {
                return;
            }

            PixelRect area = screen.WorkingArea;
            double scale = screen.Scaling;
            int width = (int)(Bounds.Width * scale);
            int height = (int)(Bounds.Height * scale);
            Position = new PixelPoint(area.Right - width - (int)(8 * scale), area.Bottom - height - (int)(8 * scale));
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.Tag is Guid id)
            {
                OpenRequested?.Invoke(id);
            }
        }

        private void SnoozeOne_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.Tag is Guid id)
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
