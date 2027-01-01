using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ClipNote.Core;
using Forms = System.Windows.Forms;

namespace ClipNote.App;

/// <summary>Management (history/snippets) and settings window. Daily use is the
/// quick popup; this window is for organizing and configuration.</summary>
internal sealed class ManagementWindow : Window
{
    private readonly AppController _controller;
    private readonly Theme _theme;

    // history tab
    private readonly ListBox _historyList;
    private readonly TextBox _titleBox;
    private readonly TextBox _folderBox;
    private readonly TextBox _tagsBox;
    private readonly TextBox _bodyBox;
    private readonly CheckBox _pinBox;
    private readonly TextBlock _usageLabel;

    // snippet tab
    private readonly ListBox _snippetList;
    private readonly TextBox _snippetName;
    private readonly TextBox _snippetGroup;
    private readonly TextBox _snippetKeywords;
    private readonly TextBox _snippetBody;
    private ClipItem? _editingSnippet;

    // settings tab
    private readonly ComboBox _retentionBox;
    private readonly CheckBox _ocrBox;
    private readonly CheckBox _autoStartBox;
    private readonly CheckBox _pauseBox;
    private readonly TextBox _excludedBox;
    private readonly ComboBox _popupHotkeyBox;
    private readonly ComboBox _captureHotkeyBox;
    private readonly TextBlock _settingsStatus;

    public ManagementWindow(AppController controller)
    {
        _controller = controller;
        _theme = controller.Theme;
        _theme.ApplyTo(this);
        Title = "ClipNote 管理・設定";
        Width = 920;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _historyList = _theme.MakeListBox();
        _titleBox = _theme.MakeTextBox();
        _folderBox = _theme.MakeTextBox();
        _tagsBox = _theme.MakeTextBox();
        _bodyBox = _theme.MakeTextBox(multiline: true);
        _pinBox = new CheckBox { Content = "ピン留め", Foreground = _theme.Text, Margin = new Thickness(0, 8, 0, 0) };
        _usageLabel = _theme.MakeLabel("", muted: true);

        _snippetList = _theme.MakeListBox();
        _snippetName = _theme.MakeTextBox();
        _snippetGroup = _theme.MakeTextBox();
        _snippetKeywords = _theme.MakeTextBox();
        _snippetBody = _theme.MakeTextBox(multiline: true);

        _retentionBox = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        _ocrBox = new CheckBox { Content = "画像の自動OCR", Foreground = _theme.Text };
        _autoStartBox = new CheckBox { Content = "Windows起動時に自動で起動する", Foreground = _theme.Text };
        _pauseBox = new CheckBox { Content = "履歴の記録を一時停止", Foreground = _theme.Text };
        _excludedBox = _theme.MakeTextBox();
        _popupHotkeyBox = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        _captureHotkeyBox = new ComboBox { Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        _settingsStatus = _theme.MakeLabel("", muted: true);

        var tabs = new TabControl
        {
            Background = _theme.Background,
            Foreground = _theme.Text,
            BorderBrush = _theme.Border,
        };
        tabs.Items.Add(new TabItem { Header = "履歴", Content = BuildHistoryTab() });
        tabs.Items.Add(new TabItem { Header = "定型文", Content = BuildSnippetTab() });
        tabs.Items.Add(new TabItem { Header = "設定", Content = BuildSettingsTab() });
        Content = tabs;

        _historyList.SelectionChanged += (_, _) => LoadHistorySelection();
        _snippetList.SelectionChanged += (_, _) => LoadSnippetSelection();
        RefreshAll();
    }

    // ---------- history tab ----------
    private UIElement BuildHistoryTab()
    {
        var left = new DockPanel { Margin = new Thickness(10) };
        var refresh = _theme.MakeButton("再読み込み");
        refresh.Click += (_, _) => RefreshAll();
        DockPanel.SetDock(refresh, Dock.Top);
        DockPanel.SetDock(_usageLabel, Dock.Bottom);
        left.Children.Add(refresh);
        left.Children.Add(_usageLabel);
        left.Children.Add(_historyList);

        var right = new StackPanel { Margin = new Thickness(10) };
        right.Children.Add(_theme.MakeLabel("タイトル"));
        right.Children.Add(_titleBox);
        right.Children.Add(_theme.MakeLabel("フォルダ"));
        right.Children.Add(_folderBox);
        right.Children.Add(_theme.MakeLabel("タグ（カンマ区切り）"));
        right.Children.Add(_tagsBox);
        right.Children.Add(_pinBox);
        right.Children.Add(_theme.MakeLabel("内容（テキスト／OCR文字）"));
        _bodyBox.Height = 180;
        right.Children.Add(_bodyBox);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var save = _theme.MakeButton("保存", primary: true);
        save.Click += (_, _) => SaveHistorySelection();
        var toSnippet = _theme.MakeButton("定型文化");
        toSnippet.Click += (_, _) =>
        {
            if (SelectedHistory() is { } item)
            {
                _controller.ConvertToSnippet(item);
                RefreshAll();
            }
        };
        var delete = _theme.MakeButton("削除");
        delete.Click += (_, _) =>
        {
            if (SelectedHistory() is { } item)
            {
                _controller.DeleteItem(item);
                RefreshAll();
            }
        };
        var clearUnpinned = _theme.MakeButton("ピン以外を削除");
        clearUnpinned.Click += (_, _) =>
        {
            if (Confirm("ピン留め・フォルダ・定型文以外をすべて削除しますか？"))
            {
                _controller.ClearUnpinned();
                RefreshAll();
            }
        };
        var clearAll = _theme.MakeButton("全削除");
        clearAll.Click += (_, _) =>
        {
            if (Confirm("定型文を含むすべてを削除しますか？この操作は戻せません。"))
            {
                _controller.ClearAll();
                RefreshAll();
            }
        };
        foreach (var b in new[] { save, toSnippet, delete, clearUnpinned, clearAll })
            buttons.Children.Add(b);
        right.Children.Add(buttons);

        var exportRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var export = _theme.MakeButton("パスフレーズ暗号化エクスポート");
        export.Click += (_, _) => Export();
        var import = _theme.MakeButton("インポート");
        import.Click += (_, _) => Import();
        exportRow.Children.Add(export);
        exportRow.Children.Add(import);
        right.Children.Add(exportRow);
        right.Children.Add(_theme.MakeLabel(
            "エクスポートはPC交換・移行用です。パスフレーズを忘れると復元できません。",
            muted: true, size: 11));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        var scroll = new ScrollViewer { Content = right };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(left);
        grid.Children.Add(scroll);
        return grid;
    }

    private ClipItem? SelectedHistory() => (_historyList.SelectedItem as ClipRow)?.Item;

    private void LoadHistorySelection()
    {
        var item = SelectedHistory();
        _titleBox.Text = item?.Title ?? "";
        _folderBox.Text = item?.Folder ?? "";
        _tagsBox.Text = item is null ? "" : string.Join(", ", item.Tags);
        _pinBox.IsChecked = item?.Pinned ?? false;
        _bodyBox.Text = item is null ? ""
            : item.Kind == ClipKind.Image ? item.OcrText
            : item.Kind == ClipKind.FilePaths ? string.Join("\n", item.FilePaths)
            : item.Text;
        _bodyBox.IsReadOnly = item?.Kind == ClipKind.FilePaths;
    }

    private void SaveHistorySelection()
    {
        var item = SelectedHistory();
        if (item is null) return;
        item.Title = _titleBox.Text.Trim();
        item.Folder = _folderBox.Text.Trim();
        item.Tags = SplitList(_tagsBox.Text);
        item.Pinned = _pinBox.IsChecked == true;
        if (item.Kind == ClipKind.Image) item.OcrText = _bodyBox.Text;
        else if (item.Kind != ClipKind.FilePaths)
        {
            item.Text = _bodyBox.Text;
            item.Hash = item.ComputeHash();
        }
        item.UpdatedAt = DateTimeOffset.Now;
        _controller.Save();
        _controller.RefreshPopup();
        RefreshAll(keepHistoryId: item.Id);
    }

    // ---------- snippet tab ----------
    private UIElement BuildSnippetTab()
    {
        var left = new DockPanel { Margin = new Thickness(10) };
        var add = _theme.MakeButton("新規定型文");
        add.Click += (_, _) =>
        {
            _editingSnippet = null;
            _snippetList.SelectedIndex = -1;
            _snippetName.Text = "";
            _snippetGroup.Text = "";
            _snippetKeywords.Text = "";
            _snippetBody.Text = "";
            _snippetName.Focus();
        };
        DockPanel.SetDock(add, Dock.Top);
        left.Children.Add(add);
        left.Children.Add(_snippetList);

        var right = new StackPanel { Margin = new Thickness(10) };
        right.Children.Add(_theme.MakeLabel("名前"));
        right.Children.Add(_snippetName);
        right.Children.Add(_theme.MakeLabel("グループ"));
        right.Children.Add(_snippetGroup);
        right.Children.Add(_theme.MakeLabel("検索キーワード（カンマ区切り、読み仮名・略称など）"));
        right.Children.Add(_snippetKeywords);
        right.Children.Add(_theme.MakeLabel("本文（{date} {time} {datetime} {date:yyyy-MM-dd} が使えます）"));
        _snippetBody.Height = 220;
        right.Children.Add(_snippetBody);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var save = _theme.MakeButton("保存", primary: true);
        save.Click += (_, _) => SaveSnippet();
        var delete = _theme.MakeButton("削除");
        delete.Click += (_, _) =>
        {
            if (_editingSnippet is not null)
            {
                _controller.DeleteItem(_editingSnippet);
                _editingSnippet = null;
                RefreshAll();
            }
        };
        buttons.Children.Add(save);
        buttons.Children.Add(delete);
        right.Children.Add(buttons);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        var scroll = new ScrollViewer { Content = right };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(left);
        grid.Children.Add(scroll);
        return grid;
    }

    private void LoadSnippetSelection()
    {
        _editingSnippet = (_snippetList.SelectedItem as ClipRow)?.Item;
        _snippetName.Text = _editingSnippet?.Title ?? "";
        _snippetGroup.Text = _editingSnippet?.Folder ?? "";
        _snippetKeywords.Text = _editingSnippet is null
            ? "" : string.Join(", ", _editingSnippet.Tags);
        _snippetBody.Text = _editingSnippet?.Text ?? "";
    }

    private void SaveSnippet()
    {
        if (string.IsNullOrWhiteSpace(_snippetName.Text) &&
            string.IsNullOrWhiteSpace(_snippetBody.Text)) return;
        var item = _editingSnippet ?? new ClipItem { Kind = ClipKind.Snippet };
        item.Title = _snippetName.Text.Trim();
        item.Folder = _snippetGroup.Text.Trim();
        item.Tags = SplitList(_snippetKeywords.Text);
        item.Text = _snippetBody.Text;
        item.UpdatedAt = DateTimeOffset.Now;
        item.Hash = item.ComputeHash();
        if (_editingSnippet is null) _controller.AddSnippet(item);
        _editingSnippet = item;
        _controller.Save();
        _controller.RefreshPopup();
        RefreshAll(keepSnippetId: item.Id);
    }

    // ---------- settings tab ----------
    private UIElement BuildSettingsTab()
    {
        var settings = _controller.Settings;
        foreach (var (label, days) in new[]
                 { ("30日", 30), ("90日", 90), ("180日", 180), ("無期限", 0) })
            _retentionBox.Items.Add(new ComboBoxItem { Content = label, Tag = days });
        _retentionBox.SelectedItem = _retentionBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (int)i.Tag == settings.RetentionDays) ?? _retentionBox.Items[1];

        foreach (var preset in HotkeySpec.Presets)
        {
            _popupHotkeyBox.Items.Add(preset);
            _captureHotkeyBox.Items.Add(preset);
        }
        _popupHotkeyBox.SelectedItem = settings.PopupHotkey;
        _captureHotkeyBox.SelectedItem = settings.CaptureHotkey;
        _ocrBox.IsChecked = settings.OcrEnabled;
        _autoStartBox.IsChecked = settings.AutoStart;
        _pauseBox.IsChecked = settings.Paused;
        _excludedBox.Text = string.Join(", ", settings.ExcludedApps);

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(_theme.MakeLabel("履歴の保持期間（ピン・フォルダ・定型文は対象外）"));
        panel.Children.Add(_retentionBox);
        panel.Children.Add(_theme.MakeLabel("呼び出しキー"));
        panel.Children.Add(_popupHotkeyBox);
        panel.Children.Add(_theme.MakeLabel("範囲キャプチャキー"));
        panel.Children.Add(_captureHotkeyBox);
        _ocrBox.Margin = new Thickness(0, 14, 0, 4);
        panel.Children.Add(_ocrBox);
        panel.Children.Add(_theme.MakeLabel(_controller.Ocr.StatusText, muted: true, size: 11));
        _autoStartBox.Margin = new Thickness(0, 10, 0, 4);
        panel.Children.Add(_autoStartBox);
        panel.Children.Add(_theme.MakeLabel(
            "登録先: HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run の \"ClipNote\"。" +
            "現在のexe: " + _controller.ExecutablePath, muted: true, size: 11));
        _pauseBox.Margin = new Thickness(0, 10, 0, 4);
        panel.Children.Add(_pauseBox);
        panel.Children.Add(_theme.MakeLabel("記録しないアプリ（プロセス名、カンマ区切り。例: KeePass, 1Password）"));
        panel.Children.Add(_excludedBox);
        panel.Children.Add(_theme.MakeLabel(
            "パスワードマネージャ等が付ける除外フォーマット付きコピーは、この設定によらず常に保存しません。",
            muted: true, size: 11));

        var apply = _theme.MakeButton("設定を適用", primary: true);
        apply.Margin = new Thickness(0, 16, 0, 0);
        apply.HorizontalAlignment = HorizontalAlignment.Left;
        apply.Click += (_, _) => ApplySettings();
        panel.Children.Add(apply);
        panel.Children.Add(_settingsStatus);
        panel.Children.Add(_theme.MakeLabel(
            "保存先: " + _controller.Storage.DataPath +
            "（DPAPI暗号化。試作版の保存形式です）", muted: true, size: 11));
        return new ScrollViewer { Content = panel };
    }

    private void ApplySettings()
    {
        var settings = _controller.Settings;
        if (_retentionBox.SelectedItem is ComboBoxItem item)
            settings.RetentionDays = (int)item.Tag;
        settings.PopupHotkey = _popupHotkeyBox.SelectedItem as string ?? settings.PopupHotkey;
        settings.CaptureHotkey = _captureHotkeyBox.SelectedItem as string ?? settings.CaptureHotkey;
        settings.OcrEnabled = _ocrBox.IsChecked == true;
        settings.AutoStart = _autoStartBox.IsChecked == true;
        settings.Paused = _pauseBox.IsChecked == true;
        settings.ExcludedApps = SplitList(_excludedBox.Text);
        var message = _controller.ApplySettings();
        _settingsStatus.Text = message ?? "設定を適用しました。";
        RefreshAll();
    }

    // ---------- export / import ----------
    private void Export()
    {
        using var dialog = new Forms.SaveFileDialog
        {
            Filter = "ClipNoteエクスポート (*.clipnote)|*.clipnote",
            FileName = "clipnote-export.clipnote",
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        var passphrase = AskPassphrase("エクスポート用パスフレーズを入力してください");
        if (passphrase is null) return;
        try
        {
            _controller.ExportTo(dialog.FileName, passphrase);
            MessageBox.Show(this, "エクスポートしました。", "ClipNote");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "エクスポートに失敗しました: " + ex.Message, "ClipNote");
        }
    }

    private void Import()
    {
        using var dialog = new Forms.OpenFileDialog
        {
            Filter = "ClipNoteエクスポート (*.clipnote)|*.clipnote|すべてのファイル (*.*)|*.*",
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        var passphrase = AskPassphrase("インポート用パスフレーズを入力してください");
        if (passphrase is null) return;
        try
        {
            var count = _controller.ImportFrom(dialog.FileName, passphrase);
            MessageBox.Show(this, $"{count}件を取り込みました（既存と統合）。", "ClipNote");
            RefreshAll();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "インポートに失敗しました: " + ex.Message, "ClipNote");
        }
    }

    private string? AskPassphrase(string prompt)
    {
        var window = new Window
        {
            Title = "ClipNote",
            Width = 380,
            Height = 180,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
        };
        _theme.ApplyTo(window);
        var password = new PasswordBox
        {
            Background = _theme.Surface,
            Foreground = _theme.Text,
            BorderBrush = _theme.Border,
            Padding = new Thickness(6, 4, 6, 4),
            Margin = new Thickness(0, 8, 0, 12),
        };
        string? result = null;
        var ok = _theme.MakeButton("OK", primary: true);
        ok.Click += (_, _) => { result = password.Password; window.Close(); };
        var cancel = _theme.MakeButton("キャンセル");
        cancel.Click += (_, _) => window.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(_theme.MakeLabel(prompt));
        panel.Children.Add(password);
        panel.Children.Add(buttons);
        window.Content = panel;
        window.Loaded += (_, _) => password.Focus();
        window.ShowDialog();
        return string.IsNullOrEmpty(result) ? null : result;
    }

    // ---------- helpers ----------
    public void RefreshAll(string? keepHistoryId = null, string? keepSnippetId = null)
    {
        var history = _controller.Search(new SearchFilter())
            .Where(i => i.Kind != ClipKind.Snippet)
            .Select(i => new ClipRow { Item = i }).ToList();
        _historyList.ItemsSource = history;
        _historyList.DisplayMemberPath = nameof(ClipRow.TitleLine);
        var snippets = _controller.Search(new SearchFilter(SnippetsOnly: true))
            .Select(i => new ClipRow { Item = i }).ToList();
        _snippetList.ItemsSource = snippets;
        _snippetList.DisplayMemberPath = nameof(ClipRow.TitleLine);

        if (keepHistoryId is not null)
            _historyList.SelectedItem = history.FirstOrDefault(r => r.Item.Id == keepHistoryId);
        if (keepSnippetId is not null)
            _snippetList.SelectedItem = snippets.FirstOrDefault(r => r.Item.Id == keepSnippetId);

        var bytes = ClipStore.TotalBytes(_controller.Data.Items);
        _usageLabel.Text =
            $"{_controller.Data.Items.Count}件 / 約{bytes / 1024.0 / 1024.0:F1} MB" +
            $"（上限 {_controller.Settings.CapacityBytes / 1024 / 1024} MB）";
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "ClipNote",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private static List<string> SplitList(string text) =>
        text.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
}
