using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GlassIsland
{
    internal sealed class NotificationOnboardingWindow : Window
    {
        public bool UserChoseEnable { get; private set; }

        public NotificationOnboardingWindow()
        {
            Title = "Glass Island - Notification Access";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromRgb(22, 25, 30));
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");
            ShowInTaskbar = false;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;

            var outer = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(245, 24, 27, 34)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(24)
            };

            var root = new StackPanel();

            // Header Icon & Title
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            var iconBox = new Border
            {
                Width = 44,
                Height = 44,
                CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromArgb(0x30, 0x0A, 0x84, 0xFF)),
                Child = new TextBlock
                {
                    Text = "🔔",
                    FontSize = 22,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            header.Children.Add(iconBox);

            var titleText = new StackPanel { Margin = new Thickness(14, 2, 0, 0) };
            titleText.Children.Add(new TextBlock
            {
                Text = "Notification Access",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold
            });
            titleText.Children.Add(new TextBlock
            {
                Text = "Stay informed at a glance",
                FontSize = 12,
                Opacity = 0.7
            });
            header.Children.Add(titleText);
            root.Children.Add(header);

            // Explanation
            var expl = new TextBlock
            {
                Text = "If you allow access, Glass Island can show the titles and message previews Windows provides from WhatsApp and other apps. This feature is optional and requires Windows notification permission.",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Opacity = 0.9,
                Margin = new Thickness(0, 0, 0, 12)
            };
            root.Children.Add(expl);

            var reassurance = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 18),
                Child = new TextBlock
                {
                    Text = "Your notification content is handled on this device and is not uploaded by Glass Island. The app does not read chats or send replies. You can continue without access; music, Clock, and battery features will still work.",
                    FontSize = 11,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xD0, 0xDF, 0xF2))
                }
            };
            root.Children.Add(reassurance);

            // Action Buttons
            var btnStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

            var denyBtn = new Button
            {
                Content = "Continue without notifications",
                Padding = new Thickness(12, 8, 12, 8),
                FontSize = 12,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(0.5),
                Cursor = Cursors.Hand
            };
            denyBtn.Click += (s, e) =>
            {
                UserChoseEnable = false;
                Close();
            };
            btnStack.Children.Add(denyBtn);

            var allowBtn = new Button
            {
                Content = "Enable Notifications",
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(8, 0, 0, 0),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF)),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            allowBtn.Click += (s, e) =>
            {
                UserChoseEnable = true;
                Close();
            };
            btnStack.Children.Add(allowBtn);

            root.Children.Add(btnStack);
            outer.Child = root;
            Content = outer;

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
