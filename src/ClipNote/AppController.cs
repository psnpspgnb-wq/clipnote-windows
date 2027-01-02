using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClipNote.Core;
using Microsoft.Win32;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using Forms = System.Windows.Forms;

namespace ClipNote.App;

/// <summary>Owns data, tray icon, clipboard monitoring, hotkeys, paste-back,
/// capture and the OCR queue.</summary>
internal sealed class AppController : IDisposable
{
    private const long MaxTextBytes = 10L * 1024 * 1024;
    private const long MaxImageBytes = 20L * 1024 * 1024;

    public Theme Theme { get; private set; } = Theme.Current();

    /// <summary>Re-reads the Windows light/dark and accent settings.
    /// Called before opening windows so runtime changes are followed.</summary>
    public void RefreshTheme() => Theme = Theme.Current(Settings.Theme);
    public Storage Storage { get; } = new();
    public OcrService Ocr { get; } = new();
    public ClipData Data { get; private set; } = new();
    public AppSettings Settings => Data.Settings;
    public string ExecutablePath =>
        Environment.ProcessPath ?? AppContext.BaseDirectory;
    public string? HotkeyStatus { get; private set; }

    private readonly MessageWindow _messageWindow = new();
    private readonly DoubleTapHook _doubleTapHook = new();

    /// <summary>Set while the settings window records a hotkey, so tapping
    /// modifiers there does not open the popup.</summary>
    public bool SuppressDoubleTap { get; set; }
    private readonly Forms.NotifyIcon _tray = new();
    private readonly DispatcherTimer _clipboardTimer;
    private readonly Stack<ClipItem> _undoStack = new();
    private readonly SemaphoreSlim _ocrGate = new(1, 1);

    private QuickPopupWindow? _popup;
    private AnnotationOverlayWindow? _annotation;
    private ManagementWindow? _management;
    private IntPtr _targetWindow;
    private bool _ignoreNextCopy;
    private string? _selfHash;
    private DateTimeOffset _selfHashAt;
    private bool _disposed;

    // Registered clipboard formats for the Windows exclusion spec.
    private static readonly uint FmtExcludeMonitor =
        NativeMethods.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FmtCanIncludeHistory =
        NativeMethods.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FmtViewerIgnore =
        NativeMethods.RegisterClipboardFormat("Clipboard Viewer Ignore");

    public AppController()
    {
        _clipboardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _clipboardTimer.Tick += (_, _) =>
        {
            _clipboardTimer.Stop();
            CaptureClipboard();
        };
    }

    public void Start()
    {
        Data = Storage.Load(out var warning);
        ClipStore.Prune(Data.Items, Settings, DateTimeOffset.Now);
        BuildTray();
        _messageWindow.ClipboardUpdated += () =>
        {
            // Coalesce bursts and let the owner finish writing formats.
            _clipboardTimer.Stop();
            _clipboardTimer.Start();
        };
        _messageWindow.HotkeyPressed += id =>
        {
            if (id == MessageWindow.HotkeyPopupId) ShowPopup();
            else if (id == MessageWindow.HotkeyCaptureId) StartCapture();
            else if (id == MessageWindow.HotkeyAnnotationId) ToggleAnnotation();
        };
        _doubleTapHook.Triggered += TogglePopup;
        _doubleTapHook.Suppressed = () => SuppressDoubleTap;
        RefreshTheme();
        var hotkeyMessage = ApplyHotkeys();
        var doubleTapMessage = ApplyDoubleTap();
        if (warning is not null) Balloon("ClipNote", warning);
        if (hotkeyMessage is not null) Balloon("ClipNote", hotkeyMessage);
        if (doubleTapMessage is not null) Balloon("ClipNote", doubleTapMessage);
        if (!Ocr.IsAvailable || !Ocr.JapaneseAvailable)
            Balloon("ClipNote OCR", Ocr.StatusText);
        Save();
    }

    // ---------- tray ----------
    private void BuildTray()
    {
        _tray.Icon = CreateTrayIcon();
        _tray.Text = "ClipNote";
        _tray.Visible = true;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("履歴を開く", null, (_, _) => ShowPopup());
        menu.Items.Add("範囲キャプチャ＋OCR", null, (_, _) => StartCapture());
        menu.Items.Add("プレゼン注釈", null, (_, _) => ToggleAnnotation());
        menu.Items.Add("管理・設定", null, (_, _) => ShowManagement());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var pauseItem = new Forms.ToolStripMenuItem("記録を一時停止")
        {
            Checked = Settings.Paused,
            CheckOnClick = true,
        };
        pauseItem.CheckedChanged += (_, _) =>
        {
            Settings.Paused = pauseItem.Checked;
            Save();
            Balloon("ClipNote", Settings.Paused ? "記録を一時停止しました。" : "記録を再開しました。");
        };
        menu.Items.Add(pauseItem);
        menu.Items.Add("次のコピーだけ無視", null, (_, _) =>
        {
            _ignoreNextCopy = true;
            Balloon("ClipNote", "次にコピーした内容は記録しません。");
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => Shutdown());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowPopup();
    }

    private static Drawing.Icon CreateTrayIcon()
    {
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(0, 103, 192));
            g.FillEllipse(brush, 2, 2, 28, 28);
            using var font = new Drawing.Font("Segoe UI", 16, Drawing.FontStyle.Bold);
            using var white = new Drawing.SolidBrush(Drawing.Color.White);
            var format = new Drawing.StringFormat
            {
                Alignment = Drawing.StringAlignment.Center,
                LineAlignment = Drawing.StringAlignment.Center,
            };
            g.DrawString("C", font, white, new Drawing.RectangleF(0, 1, 32, 32), format);
        }
        var handle = bitmap.GetHicon();
        try
        {
            using var icon = Drawing.Icon.FromHandle(handle);
            return (Drawing.Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Balloon(string title, string text)
    {
        try
        {
            _tray.BalloonTipTitle = title;
            _tray.BalloonTipText = text;
            _tray.ShowBalloonTip(4000);
        }
        catch
        {
            // notifications are best-effort
        }
    }

    // ---------- windows ----------
    public void ShowPopup()
    {
        RememberTarget();
        RefreshTheme();
        _popup ??= new QuickPopupWindow(this);
        _popup.ShowPopup();
    }

    private void TogglePopup()
    {
        if (_popup is { IsVisible: true }) _popup.Hide();
        else ShowPopup();
    }

    public void ShowManagement()
    {
        RefreshTheme();
        if (_management is null)
        {
            _management = new ManagementWindow(this);
            _management.Closed += (_, _) => _management = null;
        }
        _management.ShowWithFreshTheme();
    }

    /// <summary>Opens/closes the temporary presentation annotation
    /// overlay (F18). Created on demand and destroyed on close so it
    /// does not add to resident memory.</summary>
    public void ToggleAnnotation()
    {
        if (_annotation is not null)
        {
            _annotation.Close();
            return;
        }
        RememberTarget();
        _annotation = new AnnotationOverlayWindow(_targetWindow);
        _annotation.Closed += (_, _) => _annotation = null;
        _annotation.ShowOverlay();
    }

    /// <summary>Current memory figures for the settings screen and
    /// diagnostics. Values are measured at call time, never estimated.</summary>
    public string MemorySummary()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        process.Refresh();
        var payload = ClipStore.TotalBytes(Data.Items);
        return $"メモリ: WorkingSet {MemoryFormat.Bytes(process.WorkingSet64)} / " +
               $"Private {MemoryFormat.Bytes(process.PrivateMemorySize64)} / " +
               $"GCヒープ {MemoryFormat.Bytes(GC.GetTotalMemory(false))}\n" +
               $"履歴: {Data.Items.Count}件 / データ約{MemoryFormat.Bytes(payload)} / " +
               $"保存ファイル {MemoryFormat.Bytes(Storage.DataFileBytes)}";
    }

    public void RefreshPopup()
    {
        if (_popup is { IsVisible: true }) _popup.Refresh();
    }

    private void RememberTarget()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero) return;
        var process = NativeMethods.GetProcessName(foreground);
        var self = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
        if (!string.Equals(process, self, StringComparison.OrdinalIgnoreCase))
            _targetWindow = foreground;
    }

    // ---------- search / item operations ----------
    public IReadOnlyList<ClipItem> Search(SearchFilter filter) =>
        ClipStore.Search(Data.Items, filter);

    public void TogglePin(ClipItem item)
    {
        item.Pinned = !item.Pinned;
        Save();
    }

    public void DeleteItem(ClipItem item)
    {
        if (Data.Items.Remove(item))
        {
            _undoStack.Push(item);
            // Cap the undo stack so deleted large images do not stay
            // resident forever.
            while (_undoStack.Count > 20)
            {
                var kept = _undoStack.Take(20).Reverse().ToList();
                _undoStack.Clear();
                foreach (var k in kept) _undoStack.Push(k);
            }
            Save();
        }
    }

    public void UndoDelete()
    {
        if (_undoStack.Count == 0) return;
        var item = _undoStack.Pop();
        if (!Data.Items.Contains(item)) Data.Items.Add(item);
        Save();
    }

    public void ClearUnpinned()
    {
        Data.Items.RemoveAll(i => !i.IsExemptFromAutoDelete);
        Save();
        RefreshPopup();
    }

    public void ClearAll()
    {
        Data.Items.Clear();
        _undoStack.Clear();
        Save();
        RefreshPopup();
    }

    public void AddSnippet(ClipItem item)
    {
        Data.Items.Add(item);
        Save();
    }

    public void ConvertToSnippet(ClipItem source)
    {
        var snippet = new ClipItem
        {
            Kind = ClipKind.Snippet,
            Title = source.DisplayTitle,
            Text = source.Kind == ClipKind.Image ? source.OcrText : source.Text,
            Folder = source.Folder,
            Tags = new List<string>(source.Tags),
        };
        snippet.Hash = snippet.ComputeHash();
        Data.Items.Add(snippet);
        Save();
        RefreshPopup();
    }

    public void Save() => Storage.SaveDebounced(() => Data);

    // ---------- settings ----------
    public string? ApplySettings()
    {
        ApplyAutoStart();
        RefreshTheme();
        var message = ApplyHotkeys();
        var doubleTapMessage = ApplyDoubleTap();
        if (doubleTapMessage is not null)
            message = message is null ? doubleTapMessage
                : message + "\n" + doubleTapMessage;
        ClipStore.Prune(Data.Items, Settings, DateTimeOffset.Now);
        Save();
        RefreshPopup();
        return message;
    }

    private string? ApplyHotkeys()
    {
        var (popupError, captureError, annotationError) =
            _messageWindow.RegisterHotkeys(Settings);
        HotkeyStatus = string.Join("\n",
            new[] { popupError, captureError, annotationError }
                .Where(m => m is not null));
        return HotkeyStatus.Length > 0 ? HotkeyStatus : null;
    }

    private string? ApplyDoubleTap()
    {
        if (!Settings.DoubleTapEnabled)
        {
            _doubleTapHook.Stop();
            return null;
        }
        return _doubleTapHook.Start(Settings.DoubleTapKey)
            ? null
            : "修飾キー2回押しのキーボードフックを登録できませんでした。";
    }

    private void ApplyAutoStart()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null) return;
            if (Settings.AutoStart)
                key.SetValue("ClipNote", "\"" + ExecutablePath + "\"");
            else
                key.DeleteValue("ClipNote", throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Storage.Log("autostart failed: " + ex.GetType().Name);
        }
    }

    // ---------- clipboard capture ----------
    private void CaptureClipboard()
    {
        try
        {
            if (Settings.Paused) return;
            if (_ignoreNextCopy)
            {
                _ignoreNextCopy = false;
                return;
            }
            // Windows exclusion spec: never record these, no setting overrides.
            if (NativeMethods.IsClipboardFormatAvailable(FmtExcludeMonitor)) return;
            if (NativeMethods.IsClipboardFormatAvailable(FmtViewerIgnore)) return;
            if (NativeMethods.ReadClipboardDword(FmtCanIncludeHistory) == 0) return;

            var foreground = NativeMethods.GetForegroundWindow();
            var sourceApp = NativeMethods.GetProcessName(foreground);
            if (Settings.IsAppExcluded(sourceApp)) return;
            var self = System.Diagnostics.Process.GetCurrentProcess().ProcessName;
            if (string.Equals(sourceApp, self, StringComparison.OrdinalIgnoreCase)) return;

            var item = ReadClipboardItem();
            if (item is null) return;
            item.SourceApp = sourceApp;
            item.SourceTitle = NativeMethods.GetWindowTitle(foreground);
            var hash = item.ComputeHash();
            if (_selfHash is not null && hash == _selfHash &&
                DateTimeOffset.Now - _selfHashAt < TimeSpan.FromSeconds(3))
                return;

            var stored = ClipStore.AddOrTouch(Data.Items, item, DateTimeOffset.Now);
            ClipStore.Prune(Data.Items, Settings, DateTimeOffset.Now);
            Save();
            RefreshPopup();
            if (stored.Kind == ClipKind.Image && Settings.OcrEnabled &&
                string.IsNullOrWhiteSpace(stored.OcrText))
                QueueOcr(stored);
        }
        catch (Exception ex)
        {
            Storage.Log("clipboard capture failed: " + ex.GetType().Name);
        }
    }

    private ClipItem? ReadClipboardItem()
    {
        IDataObject? data = null;
        for (var attempt = 0; attempt < 5 && data is null; attempt++)
        {
            try { data = Clipboard.GetDataObject(); }
            catch { Thread.Sleep(40); }
        }
        if (data is null) return null;

        if (data.GetDataPresent(DataFormats.FileDrop) &&
            data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            return new ClipItem
            {
                Kind = ClipKind.FilePaths,
                FilePaths = files.ToList(),
                Text = string.Join("\n", files),
            };
        }

        if (data.GetDataPresent(DataFormats.Bitmap) &&
            data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
        {
            var png = EncodePng(bitmap);
            if (png is null || png.Length > MaxImageBytes) return null;
            // Prefer text when the source also offers it (e.g. copied spreadsheet
            // cells carry both); image-only copies stay images.
            var textWithImage = GetString(data, DataFormats.UnicodeText);
            if (string.IsNullOrWhiteSpace(textWithImage))
            {
                return new ClipItem
                {
                    Kind = ClipKind.Image,
                    ImagePngBase64 = Convert.ToBase64String(png),
                };
            }
        }

        var text = GetString(data, DataFormats.UnicodeText) ?? "";
        var html = GetString(data, DataFormats.Html) ?? "";
        var rtf = GetString(data, DataFormats.Rtf) ?? "";
        if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(html) &&
            string.IsNullOrEmpty(rtf))
            return null;
        if (Encoding.UTF8.GetByteCount(text) > MaxTextBytes ||
            Encoding.UTF8.GetByteCount(html) > MaxTextBytes ||
            Encoding.UTF8.GetByteCount(rtf) > MaxTextBytes)
            return null;
        var kind = !string.IsNullOrEmpty(html) ? ClipKind.Html
            : !string.IsNullOrEmpty(rtf) ? ClipKind.Rtf
            : ClipKind.Text;
        return new ClipItem { Kind = kind, Text = text, Html = html, Rtf = rtf };
    }

    private static string? GetString(IDataObject data, string format)
    {
        try
        {
            return data.GetDataPresent(format) ? data.GetData(format) as string : null;
        }
        catch
        {
            return null;
        }
    }

    private static byte[]? EncodePng(BitmapSource bitmap)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    // ---------- paste back ----------
    public void PasteItem(ClipItem item, bool plain, bool ocrText)
    {
        try
        {
            SetClipboardForItem(item, plain, ocrText);
        }
        catch (Exception ex)
        {
            Storage.Log("set clipboard failed: " + ex.GetType().Name);
            Balloon("ClipNote", "クリップボードへ設定できませんでした。");
            return;
        }
        item.UpdatedAt = DateTimeOffset.Now;
        Save();
        PasteToTarget();
    }

    public void PasteText(string text)
    {
        CopyTextToClipboard(text);
        PasteToTarget();
    }

    public void CopyTextToClipboard(string text)
    {
        var item = new ClipItem { Text = text };
        _selfHash = item.ComputeHash();
        _selfHashAt = DateTimeOffset.Now;
        Clipboard.SetText(text);
    }

    private void SetClipboardForItem(ClipItem item, bool plain, bool ocrText)
    {
        var data = new DataObject();
        if (item.Kind == ClipKind.Image && !ocrText && !plain &&
            item.ImagePngBase64.Length > 0)
        {
            var bytes = Convert.FromBase64String(item.ImagePngBase64);
            var image = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = ms;
            image.EndInit();
            image.Freeze();
            data.SetImage(image);
            _selfHash = item.ComputeHash();
        }
        else
        {
            var text = item.Kind switch
            {
                ClipKind.Snippet => TextTransforms.ExpandSnippet(item.Text, DateTimeOffset.Now),
                ClipKind.Image => item.OcrText,
                ClipKind.FilePaths => string.Join("\n", item.FilePaths),
                _ => item.Text,
            };
            if (!plain && item.Kind == ClipKind.Html && item.Html.Length > 0)
                data.SetData(DataFormats.Html, item.Html);
            if (!plain && item.Kind == ClipKind.Rtf && item.Rtf.Length > 0)
                data.SetData(DataFormats.Rtf, item.Rtf);
            if (!plain && item.Kind == ClipKind.FilePaths && item.FilePaths.Count > 0)
            {
                var collection = new StringCollection();
                collection.AddRange(item.FilePaths.ToArray());
                data.SetFileDropList(collection);
            }
            data.SetText(text);
            _selfHash = new ClipItem { Text = text }.ComputeHash();
        }
        _selfHashAt = DateTimeOffset.Now;
        Clipboard.SetDataObject(data, copy: true);
    }

    private async void PasteToTarget()
    {
        var target = _targetWindow;
        if (target == IntPtr.Zero || !NativeMethods.IsWindow(target))
        {
            Balloon("ClipNote", "コピーしました。貼り付け先でCtrl+Vを押してください。");
            return;
        }
        NativeMethods.SetForegroundWindow(target);
        await Task.Delay(80);
        if (NativeMethods.GetForegroundWindow() != target)
        {
            Balloon("ClipNote",
                "元のアプリへ戻れなかったため、自動貼り付けを中止しました。" +
                "コピーは済んでいるのでCtrl+Vで貼り付けてください。");
            return;
        }
        if (!NativeMethods.SendCtrlV())
        {
            Balloon("ClipNote",
                "自動貼り付けできませんでした（管理者権限アプリ等）。" +
                "コピーは済んでいるのでCtrl+Vで貼り付けてください。");
        }
    }

    // ---------- capture + OCR ----------
    public void StartCapture()
    {
        RememberTarget();
        try
        {
            var bounds = Forms.SystemInformation.VirtualScreen;
            var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height,
                DrawingImaging.PixelFormat.Format32bppArgb);
            using (var g = Drawing.Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
            }
            var overlay = new CaptureOverlayWindow(bitmap, bounds);
            overlay.Captured += png => OnCaptured(png);
            overlay.Show();
            overlay.Activate();
            overlay.Focus();
        }
        catch (Exception ex)
        {
            Storage.Log("capture failed: " + ex.GetType().Name);
            Balloon("ClipNote", "画面キャプチャに失敗しました。");
        }
    }

    private async void OnCaptured(byte[] png)
    {
        var item = new ClipItem
        {
            Kind = ClipKind.Image,
            ImagePngBase64 = Convert.ToBase64String(png),
            SourceApp = "ClipNoteキャプチャ",
        };
        var stored = ClipStore.AddOrTouch(Data.Items, item, DateTimeOffset.Now);
        ClipStore.Prune(Data.Items, Settings, DateTimeOffset.Now);
        Save();
        RefreshPopup();

        var text = "";
        if (Settings.OcrEnabled)
        {
            var recognized = await RecognizeAsync(png);
            text = recognized is null ? "" : TextTransforms.CleanOcrText(recognized);
            stored.OcrText = text;
            Save();
            RefreshPopup();
        }
        RefreshTheme();
        var window = new OcrResultWindow(this, stored, text);
        window.Show();
        window.Activate();
    }

    private void QueueOcr(ClipItem item)
    {
        _ = Task.Run(async () =>
        {
            await _ocrGate.WaitAsync();
            try
            {
                var bytes = Convert.FromBase64String(item.ImagePngBase64);
                if (bytes.Length > MaxImageBytes) return;
                var recognized = await RecognizeAsync(bytes);
                if (recognized is null) return;
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    item.OcrText = TextTransforms.CleanOcrText(recognized);
                    Save();
                    RefreshPopup();
                });
            }
            catch (Exception ex)
            {
                Storage.Log("ocr queue failed: " + ex.GetType().Name);
            }
            finally
            {
                _ocrGate.Release();
            }
        });
    }

    private Task<string?> RecognizeAsync(byte[] png) => Ocr.RecognizePngAsync(png);

    // ---------- export / import ----------
    public void ExportTo(string path, string passphrase)
    {
        var plain = Encoding.UTF8.GetBytes(Data.ToJson());
        File.WriteAllBytes(path, ExportCrypto.Encrypt(plain, passphrase));
    }

    public int ImportFrom(string path, string passphrase)
    {
        var plain = ExportCrypto.Decrypt(File.ReadAllBytes(path), passphrase);
        var imported = ClipData.FromJson(Encoding.UTF8.GetString(plain));
        var count = 0;
        foreach (var item in imported.Items)
        {
            if (item.Kind == ClipKind.Snippet)
            {
                item.Id = Guid.NewGuid().ToString("N");
                Data.Items.Add(item);
            }
            else
            {
                ClipStore.AddOrTouch(Data.Items, item, item.UpdatedAt);
            }
            count++;
        }
        ClipStore.Prune(Data.Items, Settings, DateTimeOffset.Now);
        Save();
        RefreshPopup();
        return count;
    }

    // ---------- shutdown ----------
    public void Shutdown()
    {
        Storage.SaveNow(Data);
        Dispose();
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _annotation?.Close();
        _annotation = null;
        _tray.Visible = false;
        _tray.Dispose();
        _doubleTapHook.Dispose();
        _messageWindow.Dispose();
        _ocrGate.Dispose();
    }
}
