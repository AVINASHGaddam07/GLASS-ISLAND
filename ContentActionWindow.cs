using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassIsland
{
    internal sealed class ContentActionWindow : Window
    {
        readonly FileShareRequest _request;

        public ContentActionWindow(FileShareRequest request)
        {
            _request = request ?? throw new ArgumentNullException(nameof(request));
            Title = "Glass Island - File actions";
            Width = 440;
            SizeToContent = SizeToContent.Height;
            MinHeight = 250;
            MaxHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(18, 20, 24));
            Foreground = Brushes.White;
            ShowInTaskbar = false;

            var root = new StackPanel { Margin = new Thickness(22) };
            root.Children.Add(new TextBlock
            {
                Text = "Files ready to share",
                FontSize = 21,
                FontWeight = FontWeights.SemiBold
            });
            root.Children.Add(new TextBlock
            {
                Text = "Choose an action. Nothing is sent until you confirm it in the destination app.",
                FontSize = 12,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 14)
            });

            var filePreview = new TextBox
            {
                Text = request.Preview,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 130,
                Padding = new Thickness(10),
                Background = new SolidColorBrush(Color.FromRgb(31, 34, 40)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(61, 66, 74)),
                BorderThickness = new Thickness(1),
            };
            root.Children.Add(filePreview);
            if (request.Files.All(File.Exists))
            {
                root.Children.Add(new TextBlock
                {
                    Text = request.Files.Count == 1 && IsImageFile(request.Files[0])
                        ? "For WhatsApp, choose a chat and press Ctrl+V to paste this image. Use the paperclip and choose Document for other files or multiple files. Review and send manually."
                        : "For WhatsApp, choose a chat and use the paperclip to attach these files as Documents. Review and send manually.",
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 60,
                    Opacity = 0.72,
                    Margin = new Thickness(0, 8, 0, 0)
                });
            }

            var actions = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
            AddAction(actions, "Open", OpenFiles);
            AddAction(actions, "Show in Explorer", ShowInExplorer);
            if (request.Files.All(File.Exists))
                AddAsyncAction(actions, "Copy files & open WhatsApp", CopyFilesAndOpenWhatsAppAsync);
            AddAction(actions, "Other installed apps...", ChooseFileApp);

            AddAction(actions, "Close", Close);
            root.Children.Add(actions);
            Content = root;
        }

        void AddAction(Panel panel, string label, Action action)
        {
            var button = new Button
            {
                Content = label,
                MinWidth = 96,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(11, 8, 11, 8),
                Background = new SolidColorBrush(Color.FromRgb(44, 49, 58)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(75, 82, 94)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            button.Click += (sender, args) =>
            {
                try
                {
                    action();
                    Dispatcher.BeginInvoke(new Action(Close));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "The selected action could not be completed.\n\n" + ex.Message,
                        "Glass Island", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
            panel.Children.Add(button);
        }

        void AddAsyncAction(Panel panel, string label, Func<Task> action)
        {
            var button = new Button
            {
                Content = label,
                MinWidth = 96,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(11, 8, 11, 8),
                Background = new SolidColorBrush(Color.FromRgb(44, 49, 58)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(75, 82, 94)),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            button.Click += async (sender, args) =>
            {
                button.IsEnabled = false;
                try
                {
                    await action();
                    Close();
                }
                catch (Exception ex)
                {
                    button.IsEnabled = true;
                    MessageBox.Show(this,
                        "Could not prepare the files for WhatsApp. Check that the files are available and the clipboard is not being used by another app.\n\n" + ex.Message,
                        "WhatsApp sharing", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            panel.Children.Add(button);
        }

        void OpenFiles()
        {
            foreach (string path in _request.Files)
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        void ShowInExplorer()
        {
            foreach (string path in _request.Files)
            {
                string argument = Directory.Exists(path)
                    ? $"\"{path}\""
                    : $"/select,\"{path}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", argument)
                {
                    UseShellExecute = true
                });
            }
        }

        void ChooseFileApp()
        {
            Process.Start(new ProcessStartInfo("rundll32.exe",
                $"shell32.dll,OpenAs_RunDLL \"{_request.Files[0]}\"")
            {
                UseShellExecute = true
            });
        }

        async Task CopyFilesAndOpenWhatsAppAsync()
        {
            var files = new StringCollection();
            files.AddRange(_request.Files.ToArray());
            var data = new DataObject();
            data.SetFileDropList(files);
            if (_request.Files.Count == 1 && IsImageFile(_request.Files[0]))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(_request.Files[0], UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                data.SetImage(image);
            }

            ExternalException lastClipboardError = null;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(data, true);
                    lastClipboardError = null;
                    break;
                }
                catch (ExternalException ex)
                {
                    lastClipboardError = ex;
                    if (attempt < 9)
                        await Task.Delay(100);
                }
            }

            if (lastClipboardError != null)
                throw new IOException("The Windows clipboard stayed busy after several retries.", lastClipboardError);

            Process.Start(new ProcessStartInfo("whatsapp://")
            {
                UseShellExecute = true
            });
        }

        static bool IsImageFile(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".gif", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase);
        }

    }
}
