using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace ClipNote.App;

internal static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    public static void Main()
    {
        _mutex = new Mutex(initiallyOwned: true, "ClipNote.SingleInstance", out var created);
        if (!created)
        {
            MessageBox.Show("ClipNoteは既に起動しています。タスクトレイのアイコンを確認してください。",
                "ClipNote", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var controller = new AppController();
        app.DispatcherUnhandledException += (_, e) =>
        {
            controller.Storage.Log("unhandled: " + e.Exception.GetType().Name +
                                   ": " + e.Exception.Message);
            controller.Balloon("ClipNote", "エラーが発生しました。詳細はerror.logを確認してください。");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClipNote");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") +
                    " fatal: " + (e.ExceptionObject as Exception)?.GetType().Name + "\n");
            }
            catch
            {
                // nothing else we can do
            }
        };

        controller.Start();
        app.Run();
        controller.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
