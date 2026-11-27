using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassIsland
{
    internal sealed class AppLauncherWindow : Window
    {
        readonly ObservableCollection<AppShortcut> _apps;
        readonly ICollectionView _appView;
        readonly TextBox _searchBox;
        readonly TextBlock _status;
        readonly AppSettings _settings;
        string _filter = "";

        public AppLauncherWindow()
        {
            Title = "Glass Island - Apps";
            Width = 470;
            Height = 620;
            MinWidth = 400;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(15, 17, 20));
            Foreground = Brushes.White;
            ShowInTaskbar = true;

            _settings = SettingsStore.Load();
            _apps = new ObservableCollection<AppShortcut>(
                ShortcutCatalog.Load(_settings.PinnedApps));
            _appView = CollectionViewSource.GetDefaultView(_apps);
            _appView.Filter = MatchesFilter;

            var root = new Grid { Margin = new Thickness(20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(new TextBlock
            {
                Text = "Apps & shortcuts",
                FontSize = 22,
                FontWeight = FontWeights.SemiBold
            });
            header.Children.Add(new TextBlock
            {
                Text = "Search installed apps, Windows Settings, and folders",
                FontSize = 12,
                Opacity = 0.68,
                Margin = new Thickness(0, 4, 0, 0)
            });
            root.Children.Add(header);

            _searchBox = new TextBox
            {
                Height = 38,
                Padding = new Thickness(12, 7, 12, 7),
                FontSize = 14,
                Background = new SolidColorBrush(Color.FromRgb(34, 37, 42)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(68, 72, 80)),
                BorderThickness = new Thickness(1),
                ToolTip = "Search apps, settings, or folders"
            };
            _searchBox.TextChanged += (sender, args) =>
            {
                _filter = _searchBox.Text.Trim();
                _appView.Refresh();
                _status.Text = $"{_appView.Cast<AppShortcut>().Count()} results";
            };
            Grid.SetRow(_searchBox, 1);
            root.Children.Add(_searchBox);

            var list = new ListBox
            {
                ItemsSource = _appView,
                ItemTemplate = CreateAppTemplate(),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 10, 0, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            list.MouseDoubleClick += (sender, args) =>
            {
                if (list.SelectedItem is AppShortcut app)
                    Launch(app);
            };
            list.KeyDown += (sender, args) =>
            {
                if (args.Key == Key.Enter && list.SelectedItem is AppShortcut app)
                {
                    Launch(app);
                    args.Handled = true;
                }
            };
            Grid.SetRow(list, 2);
            root.Children.Add(list);

            _status = new TextBlock
            {
                Text = $"{_apps.Count} apps and shortcuts",
                FontSize = 11,
                Opacity = 0.65,
                Margin = new Thickness(0, 10, 0, 0)
            };
            Grid.SetRow(_status, 3);
            root.Children.Add(_status);

            Content = root;
            Loaded += (sender, args) =>
            {
                _searchBox.Focus();
                _searchBox.SelectAll();
            };
        }

        bool MatchesFilter(object item)
        {
            if (!(item is AppShortcut app) || string.IsNullOrWhiteSpace(_filter))
                return item is AppShortcut;

            return app.Name.IndexOf(_filter, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                   app.Path.IndexOf(_filter, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        DataTemplate CreateAppTemplate()
        {
            var template = new DataTemplate(typeof(AppShortcut));
            var row = new FrameworkElementFactory(typeof(Border));
            row.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(27, 30, 35)));
            row.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            row.SetValue(Border.PaddingProperty, new Thickness(11, 8, 8, 8));
            row.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 7));

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.AppendChild(new FrameworkElementFactory(typeof(ColumnDefinition)));
            var buttonColumn = new FrameworkElementFactory(typeof(ColumnDefinition));
            buttonColumn.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
            grid.AppendChild(buttonColumn);

            var text = new FrameworkElementFactory(typeof(StackPanel));
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetBinding(TextBlock.TextProperty, new Binding(nameof(AppShortcut.Name)));
            title.SetValue(TextBlock.FontSizeProperty, 13d);
            title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.AppendChild(title);

            var path = new FrameworkElementFactory(typeof(TextBlock));
            path.SetBinding(TextBlock.TextProperty, new Binding(nameof(AppShortcut.Path)));
            path.SetValue(TextBlock.FontSizeProperty, 10d);
            path.SetValue(TextBlock.OpacityProperty, 0.58d);
            path.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.AppendChild(path);
            grid.AppendChild(text);

            var actions = new FrameworkElementFactory(typeof(StackPanel));
            actions.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            actions.SetValue(Grid.ColumnProperty, 1);

            var pin = CreateActionButton("PinButton", nameof(AppShortcut.PinLabel), "pin");
            actions.AppendChild(pin);
            var open = CreateActionButton("OpenButton", "Open", "open");
            open.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
            actions.AppendChild(open);
            grid.AppendChild(actions);

            row.AppendChild(grid);
            template.VisualTree = row;
            return template;
        }

        static FrameworkElementFactory CreateActionButton(string name, string label, string action)
        {
            var button = new FrameworkElementFactory(typeof(Button));
            button.Name = name;
            if (label == nameof(AppShortcut.PinLabel))
                button.SetBinding(ContentControl.ContentProperty, new Binding(label));
            else
                button.SetValue(ContentControl.ContentProperty, label);
            button.SetValue(FrameworkElement.TagProperty, action);
            button.SetValue(Control.PaddingProperty, new Thickness(9, 5, 9, 5));
            button.SetValue(Control.ForegroundProperty, Brushes.White);
            button.SetValue(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(48, 53, 61)));
            button.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            button.AddHandler(Button.ClickEvent, new RoutedEventHandler(ActionButton_Click));
            return button;
        }

        static void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button button) ||
                !(button.DataContext is AppShortcut app) ||
                !(button.Tag is string action) ||
                !(Window.GetWindow(button) is AppLauncherWindow owner))
                return;

            if (action == "pin")
            {
                if (!app.IsPinned && owner._settings.PinnedApps.Count >= 12)
                {
                    owner._status.Text = "The dock supports up to 12 pinned shortcuts.";
                    return;
                }

                app.TogglePinned();
                owner.SavePins();
                owner._appView.Refresh();
                return;
            }

            owner.Launch(app);
        }

        void SavePins()
        {
            _settings.PinnedApps = _apps.Where(app => app.IsPinned)
                .Select(app => app.Path)
                .Take(12)
                .ToList();
            try
            {
                SettingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                _status.Text = $"Pinned shortcut could not be saved: {ex.Message}";
                Debug.WriteLine($"Saving pinned shortcuts failed: {ex}");
            }
        }

        void Launch(AppShortcut app)
        {
            try
            {
                if (app.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", app.Path)
                    {
                        UseShellExecute = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo(app.Path) { UseShellExecute = true });
                }
                _status.Text = $"Opened {app.Name}";
            }
            catch (Exception ex)
            {
                _status.Text = $"Could not open {app.Name}: {ex.Message}";
            }
        }
    }
}
