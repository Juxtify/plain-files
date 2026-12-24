using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace PlainFiles
{
    /// <summary>The right-hand pane. It reads files into memory so it never blocks renaming or deleting.</summary>
    public class PreviewPane : DockPanel
    {
        private int generation;
        private MediaElement media;
        private DispatcherTimer mediaTimer;
        private WebView2 pdf;

        public PreviewPane()
        {
            Margin = new Thickness(14);
            LastChildFill = true;
            Clear("Click a file to see it here.");
        }

        public void Clear(string message)
        {
            Reset();
            var text = Muted(message);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            text.TextAlignment = TextAlignment.Center;
            Children.Add(text);
        }

        private int Reset()
        {
            if (mediaTimer != null) { mediaTimer.Stop(); mediaTimer = null; }
            if (media != null) { media.Stop(); media.Close(); media.Source = null; media = null; }
            if (pdf != null) { pdf.Dispose(); pdf = null; }
            Children.Clear();
            return ++generation;
        }

        private static TextBlock Muted(string text)
        {
            var block = new TextBlock();
            block.Text = text;
            block.TextWrapping = TextWrapping.Wrap;
            block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            return block;
        }

        private static void Dock_(UIElement element, Dock side) { SetDock(element, side); }

        public void Show(FileEntry entry)
        {
            int mine = Reset();

            var header = new StackPanel();
            header.Margin = new Thickness(0, 0, 0, 12);
            var name = new TextBlock();
            name.Text = entry.Name;
            name.FontSize = 16;
            name.FontWeight = FontWeights.SemiBold;
            name.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(name);
            var details = Muted(entry.Kind + (entry.SizeText.Length > 0 ? "  \u00B7  " + entry.SizeText : "")
                + (entry.ModifiedText.Length > 0 ? "\nChanged " + entry.ModifiedText : ""));
            details.Margin = new Thickness(0, 3, 0, 0);
            header.Children.Add(details);
            Dock_(header, Dock.Top);
            Children.Add(header);

            string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
            try
            {
                if (entry.IsFolder) ShowIcon(entry, "");
                else if (ext == ".pdf") ShowPdf(entry, mine);
                else if (ext == ".svg") ShowText(entry);
                else if (FileKinds.Images.Contains(ext)) ShowImage(entry);
                else if (FileKinds.Music.Contains(ext) || FileKinds.Videos.Contains(ext)) ShowMedia(entry, FileKinds.Videos.Contains(ext));
                else if (IsTextual(ext)) ShowText(entry);
                else ShowIcon(entry, "No preview for this kind of file. Double-click it to open.");
            }
            catch (Exception)
            {
                ShowIcon(entry, "This file couldn't be previewed. Double-click it to open.");
            }
        }

        private static bool IsTextual(string ext)
        {
            return ".txt .md .log .csv .json .xml .ini .cfg .yaml .yml .toml .htm .html .css .js .ts .py .cs .java .c .cpp .h .rs .go .bat .cmd .ps1 .vbs .reg .srt"
                .Split(' ').AsContains(ext);
        }

        private void ShowIcon(FileEntry entry, string message)
        {
            var panel = new StackPanel();
            panel.VerticalAlignment = VerticalAlignment.Center;
            var image = new Image();
            image.Source = Icons.For(entry.FullPath, entry.IsFolder, entry.IsDrive);
            image.Width = image.Height = 64;
            panel.Children.Add(image);
            var text = Muted(message);
            text.TextAlignment = TextAlignment.Center;
            text.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(text);
            Children.Add(panel);
        }

        private void ShowImage(FileEntry entry)
        {
            var bitmap = new BitmapImage();
            using (var stream = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                int width = frame.PixelWidth;
                int turn = Orientation(frame.Metadata as BitmapMetadata);
                stream.Position = 0;
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                if (width > 1600) bitmap.DecodePixelWidth = 1600;
                if (turn == 3) bitmap.Rotation = Rotation.Rotate180;
                if (turn == 6) bitmap.Rotation = Rotation.Rotate90;
                if (turn == 8) bitmap.Rotation = Rotation.Rotate270;
                bitmap.EndInit();
            }
            var image = new Image();
            image.Source = bitmap;
            image.Stretch = Stretch.Uniform;
            image.StretchDirection = StretchDirection.DownOnly;
            image.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(image);
        }

        private static int Orientation(BitmapMetadata metadata)
        {
            try
            {
                if (metadata != null && metadata.ContainsQuery("/app1/ifd/{ushort=274}"))
                    return Convert.ToInt32(metadata.GetQuery("/app1/ifd/{ushort=274}"));
            }
            catch (NotSupportedException) { }
            return 1;
        }

        private void ShowText(FileEntry entry)
        {
            const int limit = 100 * 1024;
            byte[] bytes;
            bool more;
            using (var stream = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bytes = new byte[(int)Math.Min(stream.Length, limit)];
                int read = 0, n;
                while (read < bytes.Length && (n = stream.Read(bytes, read, bytes.Length - read)) > 0) read += n;
                more = stream.Length > limit;
            }
            var box = new TextBox();
            using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
                box.Text = reader.ReadToEnd() + (more ? "\n\n(Only the beginning is shown.)" : "");
            box.IsReadOnly = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.FontFamily = new FontFamily("Consolas");
            Children.Add(box);
        }

        private void ShowMedia(FileEntry entry, bool video)
        {
            var controls = new DockPanel();
            controls.Margin = new Thickness(0, 10, 0, 0);
            var play = new Button();
            play.Content = "Play";
            play.SetResourceReference(StyleProperty, "Push");
            SetDock(play, Dock.Left);
            controls.Children.Add(play);
            var slider = new Slider();
            slider.Margin = new Thickness(10, 0, 0, 0);
            slider.VerticalAlignment = VerticalAlignment.Center;
            slider.IsMoveToPointEnabled = true;
            controls.Children.Add(slider);
            SetDock(controls, Dock.Bottom);
            Children.Add(controls);

            media = new MediaElement();
            media.LoadedBehavior = MediaState.Manual;
            media.UnloadedBehavior = MediaState.Close;
            media.ScrubbingEnabled = true;
            media.Source = new Uri(entry.FullPath);
            var player = media;
            bool playing = false, updating = false;
            player.MediaOpened += (s, e) =>
            {
                if (player.NaturalDuration.HasTimeSpan) slider.Maximum = player.NaturalDuration.TimeSpan.TotalSeconds;
            };
            player.MediaEnded += (s, e) => { player.Stop(); playing = false; play.Content = "Play"; };
            player.MediaFailed += (s, e) =>
            {
                play.IsEnabled = false;
                play.Content = "Can't play here";
            };
            play.Click += (s, e) =>
            {
                playing = !playing;
                if (playing) player.Play(); else player.Pause();
                play.Content = playing ? "Pause" : "Play";
            };
            slider.ValueChanged += (s, e) => { if (!updating) player.Position = TimeSpan.FromSeconds(slider.Value); };
            mediaTimer = new DispatcherTimer();
            mediaTimer.Interval = TimeSpan.FromMilliseconds(500);
            mediaTimer.Tick += (s, e) =>
            {
                if (!playing) return;
                updating = true;
                slider.Value = player.Position.TotalSeconds;
                updating = false;
            };
            mediaTimer.Start();
            if (video) player.Pause(); // shows the first frame without playing
            Children.Add(player);
        }

        // A made-up address: the PDF is handed over from memory, so the file on disk is never held open.
        private const string PdfAddress = "https://preview.plainfiles/document.pdf";

        private async void ShowPdf(FileEntry entry, int mine)
        {
            var area = new Grid();
            var label = Muted("Opening\u2026");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            area.Children.Add(label);
            Children.Add(area);

            try
            {
                if (new FileInfo(entry.FullPath).Length > 150L * 1024 * 1024)
                {
                    label.Text = "Too large to preview. Double-click it to open.";
                    return;
                }
                var bytes = await Task.Run(() => File.ReadAllBytes(entry.FullPath));
                if (mine != generation) return;

                var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Plain Files", "WebView2");
                var environment = await CoreWebView2Environment.CreateAsync(null, data);
                if (mine != generation) return;

                var view = new WebView2();
                pdf = view;
                area.Children.Add(view);
                await view.EnsureCoreWebView2Async(environment);
                if (mine != generation) return; // Reset has already disposed it

                var core = view.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.AddWebResourceRequestedFilter(PdfAddress, CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) =>
                    e.Response = environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", "Content-Type: application/pdf");
                // Links inside a document must not turn the preview into a web browser.
                core.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith(PdfAddress, StringComparison.OrdinalIgnoreCase)) e.Cancel = true; };
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.DownloadStarting += (s, e) => e.Cancel = true;
                core.Navigate(PdfAddress);
                label.Text = "";
            }
            catch (WebView2RuntimeNotFoundException)
            {
                if (mine == generation) label.Text = "PDF previews need the Microsoft Edge WebView2 Runtime, which isn't installed. Double-click the file to open it.";
            }
            catch (Exception)
            {
                if (mine != generation) return;
                if (pdf != null) { area.Children.Remove(pdf); pdf.Dispose(); pdf = null; }
                label.Text = "This PDF couldn't be previewed. Double-click it to open.";
            }
        }
    }

    internal static class ArrayText
    {
        public static bool AsContains(this string[] list, string value) { return Array.IndexOf(list, value) >= 0; }
    }
}
