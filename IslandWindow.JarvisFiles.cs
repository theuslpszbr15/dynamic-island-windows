using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

// A file in Jarvis's answer (a print, a file it found): its name is a link that opens it, a picture shows in the
// corner, and Copiar / Celular act on it right there.
public partial class IslandWindow
{
    string? _jarvisFile;

    void ShowJarvisFiles(string? answer)
    {
        var (text, files) = answer == null ? ("", []) : SentFiles.Split(answer);
        _jarvisFile = files.FirstOrDefault(File.Exists);
        if (files.Count > 0)
        {
            JarvisAnswer.Inlines.Clear();
            if (text.Length > 0) JarvisAnswer.Inlines.Add(new Run(text));
            foreach (var path in files)
            {
                if (JarvisAnswer.Inlines.Count > 0) JarvisAnswer.Inlines.Add(new LineBreak());
                JarvisAnswer.Inlines.Add(new Run("\uE8A5 ") { FontFamily = (FontFamily)FindResource("Icons"), FontSize = 13 });
                // a plain click opens it (Ctrl+click too, like a browser)
                var link = new Hyperlink(new Run(Path.GetFileName(path))) { ToolTip = path, Cursor = Cursors.Hand };
                link.Foreground = new SolidColorBrush(Color.FromRgb(0x83, 0xD4, 0xB4));
                link.Click += (_, e) => { e.Handled = true; SentFiles.Open(path); };
                JarvisAnswer.Inlines.Add(link);
            }
        }
        var picture = _jarvisFile != null && SentFiles.IsPicture(_jarvisFile) ? Thumbnail(_jarvisFile) : null;
        JarvisThumb.Background = picture != null ? new ImageBrush(picture) { Stretch = Stretch.UniformToFill } : null;
        JarvisThumb.Visibility = Vis(picture != null);
        JarvisScroll.Margin = new Thickness(0, 4, picture != null ? 140 : 0, 6);
        JarvisFileActions.Visibility = Vis(_jarvisFile != null);
        JarvisStateText.Visibility = Vis(_jarvisFile == null);
    }

    static BitmapImage? Thumbnail(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    void JarvisThumb_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_jarvisFile != null) SentFiles.Open(_jarvisFile);
    }

    void JarvisFileCopy_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_jarvisFile is not { } path || !File.Exists(path)) return;
        try
        {
            // our own copy isn't taken for a new print
            _ownImageUntil = DateTime.Now.AddSeconds(2);
            if (SentFiles.IsPicture(path)) Clipboard.SetImage(LoadPicture(path));
            else Clipboard.SetFileDropList([path]);
            ShowInfo("\uE8C8", SentFiles.IsPicture(path) ? "Imagem copiada" : "Arquivo copiado", "Ctrl+V para colar", glyphColor: JarvisColor, seconds: 2);
        }
        catch (Exception ex)
        {
            Log.Warn("Jarvis copiar", ex.Message);
            ShowInfo("\uE8C8", "Não consegui copiar agora", "", glyphColor: Meter.Red, seconds: 2);
        }
    }

    void JarvisFilePhone_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_jarvisFile is { } path && File.Exists(path)) SendToPhone([path]);
    }
}
