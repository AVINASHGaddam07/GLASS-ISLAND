using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassIsland
{
    internal sealed class BatteryDetailWindow : Window
    {
        public BatteryDetailWindow(PowerEventInfo info)
        {
            Title = "Battery & Power Details";
            Width = 380;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(22, 25, 30));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");
            ShowInTaskbar = false;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;

            var outerBorder = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(240, 24, 27, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(22)
            };

            var root = new StackPanel();

            // Header
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleBlock = new StackPanel();
            titleBlock.Children.Add(new TextBlock
            {
                Text = "Battery & Power",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold
            });
            titleBlock.Children.Add(new TextBlock
            {
                Text = info.IsCharging ? "Connected to Power" : "Running on Battery",
                FontSize = 12,
                Foreground = new SolidColorBrush(info.IsCharging ? Color.FromRgb(0x30, 0xD1, 0x58) : Color.FromRgb(0xFF, 0x9F, 0x0A)),
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(titleBlock, 0);
            header.Children.Add(titleBlock);

            var closeBtn = new Button
            {
                Content = "✕",
                Width = 28,
                Height = 28,
                FontSize = 12,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            closeBtn.Click += (s, e) => Close();
            Grid.SetColumn(closeBtn, 1);
            header.Children.Add(closeBtn);
            root.Children.Add(header);

            // Large percentage and gauge
            var gaugePanel = new Grid { Margin = new Thickness(0, 18, 0, 14) };
            gaugePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gaugePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string iconGlyph = info.IsCharging ? "⚡" : (info.Percent <= 20 ? "🪫" : "🔋");
            var iconBox = new Border
            {
                Width = 52,
                Height = 52,
                CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(info.IsCharging
                    ? Color.FromArgb(0x30, 0x30, 0xD1, 0x58)
                    : (info.Percent <= 20 ? Color.FromArgb(0x30, 0xFF, 0x45, 0x3A) : Color.FromArgb(0x30, 0x0A, 0x84, 0xFF))),
                Child = new TextBlock
                {
                    Text = iconGlyph,
                    FontSize = 24,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            Grid.SetColumn(iconBox, 0);
            gaugePanel.Children.Add(iconBox);

            var pctStack = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            pctStack.Children.Add(new TextBlock
            {
                Text = $"{info.Percent}%",
                FontSize = 28,
                FontWeight = FontWeights.Bold
            });

            // Progress bar
            var barBg = new Border
            {
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Margin = new Thickness(0, 4, 0, 4),
                ClipToBounds = true
            };
            var barFill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = Math.Max(4, (info.Percent / 100.0) * 220),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(info.IsCharging
                    ? Color.FromRgb(0x30, 0xD1, 0x58)
                    : (info.Percent <= 10 ? Color.FromRgb(0xFF, 0x45, 0x3A) : (info.Percent <= 20 ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x0A, 0x84, 0xFF))))
            };
            barBg.Child = barFill;
            pctStack.Children.Add(barBg);

            string remainingText = PowerNotificationService.FormatRemainingTime(info.EstimatedSecondsRemaining, info.IsCharging);
            pctStack.Children.Add(new TextBlock
            {
                Text = remainingText,
                FontSize = 11,
                Opacity = 0.75
            });

            Grid.SetColumn(pctStack, 1);
            gaugePanel.Children.Add(pctStack);
            root.Children.Add(gaugePanel);

            // Additional info row
            if (info.IsBatterySaver)
            {
                var saverTag = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(40, 255, 214, 10)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = new TextBlock
                    {
                        Text = "⚡ Windows Battery Saver is active (visual effects reduced)",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A))
                    }
                };
                root.Children.Add(saverTag);
            }

            // Action buttons
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };

            var settingsBtn = new Button
            {
                Content = "Windows Power Settings",
                Padding = new Thickness(12, 7, 12, 7),
                FontSize = 12,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(0.5),
                Cursor = Cursors.Hand
            };
            settingsBtn.Click += (s, e) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:powersleep") { UseShellExecute = true });
                }
                catch { }
                Close();
            };
            actions.Children.Add(settingsBtn);

            var okBtn = new Button
            {
                Content = "Done",
                Padding = new Thickness(16, 7, 16, 7),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x84, 0xFF)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            okBtn.Click += (s, e) => Close();
            actions.Children.Add(okBtn);

            root.Children.Add(actions);
            outerBorder.Child = root;
            Content = outerBorder;

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };

            MouseLeftButtonDown += (s, e) =>
            {
                try { DragMove(); } catch { }
            };
        }
    }
}
