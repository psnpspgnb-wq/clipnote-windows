using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipNote.Core;

namespace ClipNote.App;

internal sealed class ClipRow
{
    public required ClipItem Item { get; init; }
    public string TitleLine => (Item.Pinned ? "📌 " : "") + Item.DisplayTitle;
    public string MetaLine =>
        $"{Item.KindLabel}  {Item.UpdatedAt:MM/dd HH:mm}" +
        (string.IsNullOrWhiteSpace(Item.SourceApp) ? "" : $"  {Item.SourceApp}") +
        (string.IsNullOrWhiteSpace(Item.Folder) ? "" : $"  [{Item.Folder}]");
}

/// <summary>Keyboard-first quick popup: type to filter, Enter to paste back.</summary>
internal sealed class QuickPopupWindow : Window
{
    private enum FilterTab { All, Pinned, Snippets, Images }

    private readonly AppController _controller;
    private readonly Theme _theme;
    private readonly TextBox _search;
    private readonly TextBlock _filterLabel;
    private readonly ListBox _list;
    private readonly TextBox _previewText;
    private readonly Image _previewImage;
    private readonly TextBlock _status;
    private FilterTab _tab = FilterTab.All;
    private bool _allowHideOnDeactivate = true;

    public QuickPopupWindow(AppController controller)
    {
        _controller = controller;
        _theme = controller.Theme;
        Title = "ClipNote";
        Width = 760;
        Height = 480;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = Theme.UiFont;
        FontSize = 13;

        _search = _theme.MakeTextBox();
        _search.FontSize = 15;
        _search.TextChanged += (_, _) => Refresh();
        _filterLabel = _theme.MakeLabel("", muted: true);
        _list = _theme.MakeListBox();
        _list.ItemTemplate = BuildRowTemplate();
        _list.SelectionChanged += (_, _) => UpdatePreview();
        _list.MouseDoubleClick += (_, _) => PasteSelected(plain: false, ocrText: false);
        _previewText = _theme.MakeTextBox(multiline: true);
        _previewText.IsReadOnly = true;
        _previewImage = new Image { Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        _status = _theme.MakeLabel(
            "Enter: 貼付  Shift+Enter: プレーンテキスト  Ctrl+Enter: OCR文字  " +
            "Tab: 絞り込み切替  Ctrl+P: ピン  Ctrl+Delete: 削除  Ctrl+Z: 戻す  Esc: 閉じる",
            muted: true, size: 11);

        var previewGrid = new Grid();
        previewGrid.Children.Add(_previewText);
        previewGrid.Children.Add(_previewImage);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_list, 0);
        Grid.SetColumn(previewGrid, 2);
        columns.Children.Add(_list);
        columns.Children.Add(previewGrid);

        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_search, 0);
        Grid.SetRow(_filterLabel, 1);
        Grid.SetRow(columns, 2);
        Grid.SetRow(_status, 3);
        root.Children.Add(_search);
        root.Children.Add(_filterLabel);
        root.Children.Add(columns);
        root.Children.Add(_status);

        Content = new Border
        {
            Background = _theme.Background,
            BorderBrush = _theme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Child = root,
        };

        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) =>
        {
            if (_allowHideOnDeactivate && IsVisible) Hide();
        };
    }

    private DataTemplate BuildRowTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.MarginProperty, new Thickness(4, 3, 4, 3));
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(ClipRow.TitleLine)));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(TextBlock.FontSizeProperty, 13.0);
        var meta = new FrameworkElementFactory(typeof(TextBlock));
        meta.SetBinding(TextBlock.TextProperty, new Binding(nameof(ClipRow.MetaLine)));
        meta.SetValue(TextBlock.ForegroundProperty, _theme.Muted);
        meta.SetValue(TextBlock.FontSizeProperty, 11.0);
        panel.AppendChild(title);
        panel.AppendChild(meta);
        return new DataTemplate { VisualTree = panel };
    }

    public void ShowPopup()
    {
        _tab = FilterTab.All;
        _search.Text = "";
        Refresh();
        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + (work.Height - Height) / 3;
        _allowHideOnDeactivate = true;
        Show();
        Activate();
        _search.Focus();
        Keyboard.Focus(_search);
    }

    public void Refresh()
    {
        if (!IsLoaded && !IsVisible && _list.Items.Count == 0 && _search.Text.Length == 0)
        {
            // still allow initial fill below
        }
        var filter = _tab switch
        {
            FilterTab.Pinned => new SearchFilter(_search.Text, PinnedOnly: true),
            FilterTab.Snippets => new SearchFilter(_search.Text, SnippetsOnly: true),
            FilterTab.Images => new SearchFilter(_search.Text, Kind: ClipKind.Image),
            _ => new SearchFilter(_search.Text),
        };
        var rows = _controller.Search(filter).Select(i => new ClipRow { Item = i }).ToList();
        _list.ItemsSource = rows;
        if (rows.Count > 0) _list.SelectedIndex = 0;
        _filterLabel.Text = _tab switch
        {
            FilterTab.Pinned => $"📌 ピン留めのみ（{rows.Count}件）",
            FilterTab.Snippets => $"定型文のみ（{rows.Count}件）",
            FilterTab.Images => $"画像のみ（{rows.Count}件）",
            _ => $"すべて（{rows.Count}件）",
        };
        UpdatePreview();
    }

    private ClipItem? Selected => (_list.SelectedItem as ClipRow)?.Item;

    private void UpdatePreview()
    {
        var item = Selected;
        if (item is null)
        {
            _previewText.Text = "";
            _previewText.Visibility = Visibility.Visible;
            _previewImage.Visibility = Visibility.Collapsed;
            return;
        }
        if (item.Kind == ClipKind.Image && item.ImagePngBase64.Length > 0)
        {
            try
            {
                var bytes = Convert.FromBase64String(item.ImagePngBase64);
                var image = new BitmapImage();
                using var ms = new MemoryStream(bytes);
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = ms;
                image.EndInit();
                image.Freeze();
                _previewImage.Source = image;
                _previewImage.Visibility = Visibility.Visible;
                _previewText.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                // fall through to text preview
            }
        }
        _previewImage.Visibility = Visibility.Collapsed;
        _previewText.Visibility = Visibility.Visible;
        _previewText.Text = item.Kind switch
        {
            ClipKind.FilePaths => string.Join("\n", item.FilePaths),
            ClipKind.Image => string.IsNullOrWhiteSpace(item.OcrText)
                ? "（OCR結果なし）" : item.OcrText,
            ClipKind.Snippet => item.Text,
            _ => item.Text,
        };
    }

    private void PasteSelected(bool plain, bool ocrText)
    {
        var item = Selected;
        if (item is null) return;
        _allowHideOnDeactivate = false;
        Hide();
        _controller.PasteItem(item, plain, ocrText);
    }

    private void MoveSelection(int delta)
    {
        if (_list.Items.Count == 0) return;
        var next = Math.Clamp(_list.SelectedIndex + delta, 0, _list.Items.Count - 1);
        _list.SelectedIndex = next;
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;
            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                PasteSelected(plain: shift, ocrText: ctrl);
                e.Handled = true;
                break;
            case Key.Tab:
                _tab = (FilterTab)(((int)_tab + (shift ? 3 : 1)) % 4);
                Refresh();
                e.Handled = true;
                break;
            case Key.P when ctrl:
                if (Selected is { } pinTarget)
                {
                    _controller.TogglePin(pinTarget);
                    Refresh();
                }
                e.Handled = true;
                break;
            case Key.Delete when ctrl || !_search.IsKeyboardFocused:
                if (Selected is { } deleteTarget)
                {
                    _controller.DeleteItem(deleteTarget);
                    Refresh();
                }
                e.Handled = true;
                break;
            case Key.Z when ctrl:
                _controller.UndoDelete();
                Refresh();
                e.Handled = true;
                break;
        }
    }
}
