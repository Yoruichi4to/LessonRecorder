using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace LessonRecorder
{
    public partial class App : Application
    {
        // Две копии программы, пишущие в одни файлы, могут потерять данные.
        private const string MutexName = "Local\\LessonRecorder_SingleInstance";
        private Mutex _mutex;
        private bool _ownsMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, MutexName, out _ownsMutex);

            if (!_ownsMutex)
            {
                MessageBox.Show(
                    "Программа уже запущена.\n\nОткройте её на панели задач.",
                    "Запись на вводный урок",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_mutex != null)
            {
                if (_ownsMutex)
                {
                    try
                    {
                        _mutex.ReleaseMutex();
                    }
                    catch (ApplicationException)
                    {
                    }
                }

                _mutex.Dispose();
            }

            base.OnExit(e);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(
                "Произошла ошибка, программа продолжит работу:\n\n" + e.Exception.Message,
                "Запись на вводный урок",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);

            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            MessageBox.Show(
                "Критическая ошибка:\n\n" + ((e.ExceptionObject as Exception)?.Message ?? "неизвестная ошибка"),
                "Запись на вводный урок",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
