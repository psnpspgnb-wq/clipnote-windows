using System;
using System.IO;
using System.Text;
using System.Windows.Threading;
using ClipNote.Core;

namespace ClipNote.App;

/// <summary>Prototype storage: whole ClipData JSON, DPAPI (CurrentUser) encrypted,
/// in %LocalAppData%\ClipNote\data.bin. Production step per REQUIREMENTS is
/// encrypted SQLite; see docs/MVP.md.</summary>
internal sealed class Storage
{
    public string DirectoryPath { get; }
    public string DataPath { get; }
    public string LogPath { get; }

    private readonly DispatcherTimer _saveTimer;
    private Func<ClipData>? _pending;

    public Storage()
    {
        DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClipNote");
        Directory.CreateDirectory(DirectoryPath);
        DataPath = Path.Combine(DirectoryPath, "data.bin");
        LogPath = Path.Combine(DirectoryPath, "error.log");
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (_pending is not null) SaveNow(_pending());
            _pending = null;
        };
    }

    public ClipData Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(DataPath)) return new ClipData();
        try
        {
            var cipher = File.ReadAllBytes(DataPath);
            var plain = Dpapi.Unprotect(cipher);
            return ClipData.FromJson(Encoding.UTF8.GetString(plain));
        }
        catch (Exception ex)
        {
            // Keep the unreadable file for possible recovery instead of deleting it.
            try
            {
                var backup = DataPath + ".unreadable-" +
                             DateTime.Now.ToString("yyyyMMddHHmmss") + ".bak";
                File.Copy(DataPath, backup, overwrite: false);
                warning = "保存データを読み込めなかったため、新規で開始しました。" +
                          "元のファイルは退避しています: " + backup;
            }
            catch
            {
                warning = "保存データを読み込めなかったため、新規で開始しました。";
            }
            Log("load failed: " + ex.GetType().Name);
            return new ClipData();
        }
    }

    public void SaveDebounced(Func<ClipData> data)
    {
        _pending = data;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow(ClipData data)
    {
        try
        {
            var plain = Encoding.UTF8.GetBytes(data.ToJson());
            var cipher = Dpapi.Protect(plain);
            var temp = DataPath + ".tmp";
            File.WriteAllBytes(temp, cipher);
            if (File.Exists(DataPath))
                File.Replace(temp, DataPath, null);
            else
                File.Move(temp, DataPath);
        }
        catch (Exception ex)
        {
            Log("save failed: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    public long DataFileBytes =>
        File.Exists(DataPath) ? new FileInfo(DataPath).Length : 0;

    /// <summary>Logs errors only. Never log clipboard content.</summary>
    public void Log(string message)
    {
        try
        {
            File.AppendAllText(LogPath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + "\n");
        }
        catch
        {
            // logging must never crash the app
        }
    }
}
