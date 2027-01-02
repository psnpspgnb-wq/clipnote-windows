using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipNote.Core;

namespace ClipNote.App;

/// <summary>OCR preview/edit window: confirm or fix text before copy/paste.</summary>
internal sealed class OcrResultWindow : Window
{
    private readonly AppController _controller;
    private readonly ClipItem _item;
    private readonly TextBox _text;

    public OcrResultWindow(AppController controller, ClipItem item, string initialText)
    {
        _controller = controller;
        _item = item;
        var theme = controller.Theme;
        theme.ApplyTo(this);
        Title = "ClipNote OCR結果";
        Width = 860;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true;

        var image = new Image { Stretch = Stretch.Uniform };
        try
        {
            var bytes = Convert.FromBase64String(item.ImagePngBase64);
            var bitmap = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 1200; // preview only; cap decode memory
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            image.Source = bitmap;
        }
        catch
        {
            // image preview is best-effort
        }

        _text = theme.MakeTextBox(multiline: true);
        _text.Text = initialText;
        _text.FontSize = 14;

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var imageBorder = new Border
        {
            Background = theme.Surface,
            BorderBrush = theme.Border,
            BorderThickness = new Thickness(1),
            Child = image,
        };
        Grid.SetColumn(imageBorder, 0);
        Grid.SetColumn(_text, 2);
        columns.Children.Add(imageBorder);
        columns.Children.Add(_text);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var copy = theme.MakeButton("コピー", primary: true);
        copy.Click += (_, _) => { SaveText(); _controller.CopyTextToClipboard(_text.Text); Close(); };
        var paste = theme.MakeButton("元のアプリへ貼付");
        paste.Click += (_, _) =>
        {
            SaveText();
            Close();
            _controller.PasteText(_text.Text);
        };
        var oneLine = theme.MakeButton("1行化");
        oneLine.Click += (_, _) => _text.Text = TextTransforms.OneLine(_text.Text);
        var clean = theme.MakeButton("日本語スペース除去");
        clean.Click += (_, _) => _text.Text = TextTransforms.CleanOcrText(_text.Text);
        var extract = theme.MakeButton("連絡先を抽出");
        extract.Click += (_, _) =>
        {
            var extracted = TextTransforms.ExtractContacts(_text.Text);
            _text.Text = extracted.Length > 0 ? extracted : "（抽出できる連絡先がありません）";
        };
        var close = theme.MakeButton("閉じる");
        close.Click += (_, _) => { SaveText(); Close(); };
        foreach (var b in new[] { copy, paste, oneLine, clean, extract, close })
            buttons.Children.Add(b);

        var root = new Grid { Margin = new Thickness(14) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(columns, 0);
        Grid.SetRow(buttons, 1);
        root.Children.Add(columns);
        root.Children.Add(buttons);
        Content = root;

        if (!controller.Ocr.IsAvailable || !controller.Ocr.JapaneseAvailable)
            Title += "（" + controller.Ocr.StatusText + "）";
    }

    private void SaveText()
    {
        _item.OcrText = _text.Text;
        _controller.Save();
        _controller.RefreshPopup();
    }
}
