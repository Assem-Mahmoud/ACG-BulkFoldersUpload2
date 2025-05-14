using ACG_BulkFoldersUpload.Helpers;
using System.Configuration;
using System.Data;
using System.IO;
using System.Windows;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace ACG_BulkFoldersUpload
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            AppDomain.CurrentDomain.UnhandledException += GlobalExceptionHandler;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
            base.OnStartup(e);
        }

        private void GlobalExceptionHandler(object sender, UnhandledExceptionEventArgs e)
        {
            LogError((Exception)e.ExceptionObject);
            MessageBox.Show("An unexpected error occurred. Please check the error log.", "Application Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            LogError(e.Exception);
            MessageBox.Show("An unexpected error occurred. Please check the error log.", "Application Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }


        private void LogError(Exception ex)
        {

            string logPath = LogPaths.CreateLogFilePath("ACG_Bridge_ErrorLog");

            File.AppendAllText(logPath, $"{DateTime.Now}: {ex.Message}\n{ex.StackTrace}\n\n");
        }
    }

}
