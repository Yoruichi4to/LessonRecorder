using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LessonRecorder.Services;
using System;
using System.IO;
using System.Threading;

namespace LessonRecorder
{
    public partial class App : Application
    {
        // Две копии программы, пишущие в одни файлы, могут потерять данные.
        private static Mutex _mutex;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // На Mac данные лежат в ~/Library/Application Support/LessonRecorder.
                if (OperatingSystem.IsMacOS())
                {
                    JsonStorage.DefaultFolderOverride = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        "Library", "Application Support", "LessonRecorder");
                }

                bool createdNew = true;
                try
                {
                    _mutex = new Mutex(true, "LessonRecorder_Mac_SingleInstance", out createdNew);
                }
                catch
                {
                    // Если именованные мьютексы недоступны — просто работаем.
                }

                if (!createdNew)
                {
                    desktop.MainWindow = MessageDialog.CreateInfo("Запись на вводный урок",
                        "Программа уже запущена. Откройте её через Dock.");
                }
                else
                {
                    desktop.MainWindow = new MainWindow();
                }
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
