using System;
using System.IO;
using System.Threading;
using ClipNote.Core;
using System.Windows;

namespace ClipNote.App;

internal static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    public static void Main(string[] args)
    {
        // Diagnostics mode: load the data, measure memory, write a text
        // report and exit without tray/hotkeys. Lets the company PC or CI
        // produce real numbers. Usage:
        //   ClipNote.exe --diagnostics[=path]
        // Default output: %LocalAppData%\ClipNote\diagnostics.txt
        // The report contains counts and sizes only, never clip content.
        var diagArg = Array.Find(args, a =>
            a.StartsWith("--diagnostics", StringComparison.OrdinalIgnoreCase));
        if (diagArg is not null)
        {
            RunDiagnostics(diagArg);
            return;
        }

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

    private static void RunDiagnostics(string arg)
    {
        var outputPath = arg.Contains('=')
            ? arg[(arg.IndexOf('=') + 1)..]
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClipNote", "diagnostics.txt");
        try
        {
            var storage = new Storage();
            var data = storage.Load(out _);
            var payload = ClipStore.TotalBytes(data.Items);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            process.Refresh();
            var exeBytes = 0L;
            try
            {
                if (Environment.ProcessPath is { } exe)
                    exeBytes = new FileInfo(exe).Length;
            }
            catch { /* best effort */ }
            var lines = new[]
            {
                "ClipNote diagnostics " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                "OS: " + Environment.OSVersion,
                ".NET: " + Environment.Version,
                "exe: " + MemoryFormat.Bytes(exeBytes),
                "WorkingSet: " + MemoryFormat.Bytes(process.WorkingSet64),
                "PrivateMemory: " + MemoryFormat.Bytes(process.PrivateMemorySize64),
                "GC heap (after full GC): " + MemoryFormat.Bytes(GC.GetTotalMemory(false)),
                "Items: " + data.Items.Count,
                "Payload total: " + MemoryFormat.Bytes(payload),
                "Data file: " + MemoryFormat.Bytes(storage.DataFileBytes),
                "Note: separate short-lived process with data loaded; " +
                "resident tray idle may differ. Measure again in Task Manager.",
            };
            var dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (dir is not null) Directory.CreateDirectory(dir);
            File.WriteAllLines(outputPath, lines);
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(outputPath,
                    "diagnostics failed: " + ex.GetType().Name + "\n");
            }
            catch { /* nothing else we can do */ }
        }
    }
}
