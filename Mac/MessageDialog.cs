using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Threading.Tasks;

namespace LessonRecorder
{
    /// <summary>Простой диалог в стиле приложения (в Avalonia нет MessageBox).</summary>
    public static class MessageDialog
    {
        public static Window CreateInfo(string title, string text) => Build(title, text, false, out _);

        public static async Task ShowInfo(Window owner, string title, string text)
        {
            Window w = Build(title, text, false, out _);
            await w.ShowDialog(owner);
        }

        /// <summary>Возвращает true, если нажали «Да».</summary>
        public static async Task<bool> Confirm(Window owner, string title, string text)
        {
            Window w = Build(title, text, true, out var result);
            await w.ShowDialog(owner);
            return result.Value;
        }

        private class Box { public bool Value; }

        private static Window Build(string title, string text, bool yesNo, out Box result)
        {
            var box = new Box();
            result = box;

            var window = new Window
            {
                Title = title,
                Width = 440,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };

            if (yesNo)
            {
                var no = new Button { Content = "Нет", MinWidth = 90 };
                no.Click += (s, e) => window.Close();
                var yes = new Button { Content = "Да", MinWidth = 90 };
                yes.Classes.Add("primary");
                yes.Click += (s, e) => { box.Value = true; window.Close(); };
                buttons.Children.Add(no);
                buttons.Children.Add(yes);
            }
            else
            {
                var ok = new Button { Content = "OK", MinWidth = 90 };
                ok.Classes.Add("primary");
                ok.Click += (s, e) => window.Close();
                buttons.Children.Add(ok);
            }

            window.Content = new StackPanel
            {
                Margin = new Thickness(22, 20),
                Spacing = 18,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14 },
                    buttons
                }
            };

            return window;
        }
    }
}
