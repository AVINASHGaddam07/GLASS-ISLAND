using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace GlassIsland
{
    internal sealed class IslandSettingsWindow : Window
    {
        readonly AppSettings _settings;
        readonly ComboBox _accentTheme = new ComboBox();
        readonly ComboBox _mediaBackgroundMode = new ComboBox();
        readonly ComboBox _batterySaverMode = new ComboBox();
        readonly ComboBox _position = new ComboBox();
        readonly ComboBox _targetMonitor = new ComboBox();
        readonly TextBox _mediaCaptureToken = new TextBox();
        readonly TextBox _toggleIslandHotkey = new TextBox();
        readonly TextBox _toggleDndHotkey = new TextBox();
        readonly Slider _glassOpacity = CreateSlider(100, 220);
        readonly Slider _compactWidth = CreateSlider(130, 240);
        readonly Slider _expandedWidth = CreateSlider(350, 520);
        readonly Slider _expandedHeight = CreateSlider(150, 240);
        readonly Slider _topMargin = CreateSlider(0, 80);
        readonly Slider _animationSpeed = CreateSlider(0.5, 2, 0.1);
        readonly Slider _notificationDuration = CreateSlider(2, 10, 1);
        readonly Slider _lowBatteryThreshold = CreateSlider(15, 30, 1);
        readonly Slider _criticalBatteryThreshold = CreateSlider(5, 15, 1);
        readonly Slider _chargeLimitPercent = CreateSlider(50, 95, 5);

        readonly CheckBox _showIdleEyes = new CheckBox();
        readonly CheckBox _showWelcomeNote = new CheckBox();
        readonly CheckBox _reducedMotion = new CheckBox();
        readonly CheckBox _reduceEffects = new CheckBox();
        readonly CheckBox _appNotifications = new CheckBox();
        readonly CheckBox _trackNotifications = new CheckBox();
        readonly CheckBox _playbackFeedback = new CheckBox();
        readonly CheckBox _expandOnHover = new CheckBox();
        readonly CheckBox _launchAtSignIn = new CheckBox();
        readonly CheckBox _chargeLimitReminder = new CheckBox();
        readonly CheckBox _playPowerSounds = new CheckBox();
        readonly CheckBox _criticalOverFullscreen = new CheckBox();
        readonly CheckBox _hideOnFullscreen = new CheckBox();
        readonly CheckBox _autoHideWhenAppActive = new CheckBox();
        readonly CheckBox _doNotDisturb = new CheckBox();
        readonly CheckBox _debugStatsLog = new CheckBox();

        readonly TextBox _welcomeMessage = new TextBox();
        readonly TextBox _mutedApps = new TextBox();

        readonly ContentControl _contentHost = new ContentControl();
        readonly List<Border> _navItems = new List<Border>();
        readonly List<UIElement> _categoryViews = new List<UIElement>();
        int _selectedCategoryIndex = 0;

        public AppSettings ResultSettings { get; private set; }

        public IslandSettingsWindow(AppSettings settings)
        {
            _settings = settings.Copy();
            Title = "Glass Island Preferences";
            Width = 860;
            Height = 620;
            MinWidth = 760;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, sans-serif");

            InitializeControlValues();

            var outerCard = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(18, 18, 22)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(44, 44, 52)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                ClipToBounds = true,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 36,
                    ShadowDepth = 8,
                    Opacity = 0.7,
                    Color = Colors.Black
                }
            };

            var mainLayout = new DockPanel();
            var titleBar = CreateTitleBar();
            var footerBar = CreateFooterBar();

            DockPanel.SetDock(titleBar, Dock.Top);
            DockPanel.SetDock(footerBar, Dock.Bottom);
            mainLayout.Children.Add(titleBar);
            mainLayout.Children.Add(footerBar);

            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sidebar = CreateSidebar();
            var divider = new Border { Background = new SolidColorBrush(Color.FromRgb(36, 36, 44)) };

            _categoryViews.Add(CreateAppearanceView());
            _categoryViews.Add(CreateGeometryView());
            _categoryViews.Add(CreatePowerView());
            _categoryViews.Add(CreateNotificationsView());
            _categoryViews.Add(CreateEyesView());
            _categoryViews.Add(CreateBehaviorView());
            _categoryViews.Add(CreateShortcutsView());

            var scrollViewer = new ScrollViewer
            {
                Content = _contentHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(24, 20, 24, 20)
            };

            Grid.SetColumn(sidebar, 0);
            Grid.SetColumn(divider, 1);
            Grid.SetColumn(scrollViewer, 2);

            bodyGrid.Children.Add(sidebar);
            bodyGrid.Children.Add(divider);
            bodyGrid.Children.Add(scrollViewer);

            mainLayout.Children.Add(bodyGrid);
            outerCard.Child = mainLayout;
            Content = outerCard;

            SelectCategory(0);
        }

        void InitializeControlValues()
        {
            _accentTheme.Items.Add("Dark");
            _accentTheme.Items.Add("Artwork");
            _accentTheme.Items.Add("Ocean");
            _accentTheme.Items.Add("Violet");
            _accentTheme.Items.Add("Rose");
            _accentTheme.Items.Add("Emerald");
            _accentTheme.SelectedItem = _settings.AccentTheme;

            _mediaBackgroundMode.Items.Add("Off");
            _mediaBackgroundMode.Items.Add("Animated thumbnail");
            _mediaBackgroundMode.Items.Add("Real video");
            _mediaBackgroundMode.SelectedItem = _settings.MediaBackgroundMode == "Off"
                ? "Off"
                : _settings.MediaBackgroundMode == "RealVideo"
                    ? "Real video"
                    : "Animated thumbnail";

            _batterySaverMode.Items.Add("Auto (on battery or low charge)");
            _batterySaverMode.Items.Add("Always On");
            _batterySaverMode.Items.Add("Off");
            _batterySaverMode.SelectedItem = _settings.BatterySaverMode == "On"
                ? "Always On"
                : _settings.BatterySaverMode == "Off"
                    ? "Off"
                    : "Auto (on battery or low charge)";

            _position.Items.Add("Center");
            _position.Items.Add("Left");
            _position.Items.Add("Right");
            _position.SelectedItem = _settings.Position;

            var monitors = SystemWindowHelper.GetMonitors();
            if (monitors.Count == 0)
            {
                _targetMonitor.Items.Add("Primary display");
            }
            else
            {
                for (int index = 0; index < monitors.Count; index++)
                {
                    _targetMonitor.Items.Add((monitors[index].dwFlags & 1) != 0
                        ? $"Display {index + 1} (Primary)"
                        : $"Display {index + 1}");
                }
            }
            _targetMonitor.SelectedIndex = Math.Clamp(_settings.TargetMonitorIndex, 0, _targetMonitor.Items.Count - 1);

            _toggleIslandHotkey.Text = _settings.HotkeyToggleIsland;
            _toggleDndHotkey.Text = _settings.HotkeyToggleDnd;
            _toggleIslandHotkey.VerticalContentAlignment = VerticalAlignment.Center;
            _toggleDndHotkey.VerticalContentAlignment = VerticalAlignment.Center;

            _mediaCaptureToken.Text = _settings.MediaCaptureToken;
            _mediaCaptureToken.IsReadOnly = true;
            _mediaCaptureToken.VerticalContentAlignment = VerticalAlignment.Center;
            _mediaCaptureToken.FontFamily = new FontFamily("Consolas");
            _mediaCaptureToken.FontSize = 10;

            _glassOpacity.Value = _settings.GlassOpacity;
            _compactWidth.Value = _settings.CompactWidth;
            _expandedWidth.Value = _settings.ExpandedWidth;
            _expandedHeight.Value = _settings.ExpandedHeight;
            _topMargin.Value = _settings.TopMargin;
            _animationSpeed.Value = _settings.AnimationSpeed;
            _notificationDuration.Value = _settings.NotificationDurationSeconds;
            _lowBatteryThreshold.Value = _settings.LowBatteryThreshold;
            _criticalBatteryThreshold.Value = _settings.CriticalBatteryThreshold;
            _chargeLimitPercent.Value = _settings.ChargeLimitPercent;

            _showIdleEyes.IsChecked = _settings.ShowIdleEyes;
            _showWelcomeNote.IsChecked = _settings.ShowWelcomeNote;
            _reducedMotion.IsChecked = _settings.ReducedMotion;
            _reduceEffects.IsChecked = _settings.ReduceEffects;
            _appNotifications.IsChecked = _settings.AppNotificationsEnabled;
            _trackNotifications.IsChecked = _settings.ShowTrackNotifications;
            _playbackFeedback.IsChecked = _settings.ShowPlaybackFeedback;
            _expandOnHover.IsChecked = _settings.ExpandOnHover;
            _launchAtSignIn.IsChecked = _settings.LaunchAtSignIn;
            _chargeLimitReminder.IsChecked = _settings.ChargeLimitReminderEnabled;
            _playPowerSounds.IsChecked = _settings.PlayPowerSounds;
            _criticalOverFullscreen.IsChecked = _settings.CriticalOverFullscreen;
            _hideOnFullscreen.IsChecked = _settings.HideOnFullscreen;
            _autoHideWhenAppActive.IsChecked = _settings.AutoHideWhenAppActive;
            _doNotDisturb.IsChecked = _settings.DoNotDisturb;
            _debugStatsLog.IsChecked = _settings.DebugStatsLog;

            _welcomeMessage.Text = _settings.WelcomeMessage;
            _mutedApps.Text = string.Join(Environment.NewLine, _settings.MutedNotificationApps);
        }

        UIElement CreateTitleBar()
        {
            var titleBar = new Grid
            {
                Height = 52,
                Background = new SolidColorBrush(Color.FromRgb(24, 24, 28))
            };
            titleBar.MouseLeftButtonDown += (s, e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                    DragMove();
            };

            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Brand header with macOS Traffic Lights
            var brandPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 0, 0)
            };

            // macOS Traffic Lights
            var trafficLights = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0)
            };
            var redBtn = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(255, 95, 86)),
                Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Close"
            };
            redBtn.MouseLeftButtonDown += (s, e) => { Close(); };
            var yellowBtn = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(255, 189, 46)),
                Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Minimize"
            };
            yellowBtn.MouseLeftButtonDown += (s, e) => { WindowState = WindowState.Minimized; };
            var greenBtn = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromRgb(39, 201, 63)),
                Cursor = Cursors.Hand
            };
            trafficLights.Children.Add(redBtn);
            trafficLights.Children.Add(yellowBtn);
            trafficLights.Children.Add(greenBtn);
            brandPanel.Children.Add(trafficLights);

            var pillIcon = new Border
            {
                Width = 24,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Black,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0, 122, 255)),
                BorderThickness = new Thickness(1.2),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var greenDot = new Border
            {
                Width = 4,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromRgb(52, 199, 89)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 3, 0)
            };
            pillIcon.Child = greenDot;
            brandPanel.Children.Add(pillIcon);

            brandPanel.Children.Add(new TextBlock
            {
                Text = "Glass Island",
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            });

            brandPanel.Children.Add(new TextBlock
            {
                Text = "•  Preferences",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });

            Grid.SetColumn(brandPanel, 0);
            titleBar.Children.Add(brandPanel);

            // Controls on right
            var rightPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };

            // Preset Quick Buttons
            var minimalBtn = CreatePresetChip("Minimal", ApplyPresetMinimal);
            var expressiveBtn = CreatePresetChip("Expressive", ApplyPresetExpressive);
            var saverBtn = CreatePresetChip("Saver", ApplyPresetBatterySaver);
            rightPanel.Children.Add(minimalBtn);
            rightPanel.Children.Add(expressiveBtn);
            rightPanel.Children.Add(saverBtn);

            // Window close button
            var closeBtn = new Button
            {
                Content = "✕",
                Width = 32,
                Height = 30,
                Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 205)),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                FontSize = 13,
                Margin = new Thickness(10, 0, 0, 0)
            };
            closeBtn.Click += (s, e) => { DialogResult = false; Close(); };
            closeBtn.MouseEnter += (s, e) => closeBtn.Foreground = new SolidColorBrush(Color.FromRgb(255, 100, 100));
            closeBtn.MouseLeave += (s, e) => closeBtn.Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 205));
            rightPanel.Children.Add(closeBtn);

            Grid.SetColumn(rightPanel, 1);
            titleBar.Children.Add(rightPanel);

            return titleBar;
        }

        UIElement CreateFooterBar()
        {
            var footer = new Grid
            {
                Height = 56,
                Background = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
                Margin = new Thickness(0)
            };

            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hintText = new TextBlock
            {
                Text = "⚡ Settings take effect immediately upon saving.",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(22, 0, 0, 0)
            };
            Grid.SetColumn(hintText, 0);
            footer.Children.Add(hintText);

            var buttonGroup = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 20, 0)
            };

            var cancelBtn = new Button
            {
                Content = "Cancel",
                MinWidth = 88,
                Height = 34,
                Padding = new Thickness(14, 0, 14, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 230)),
                Background = new SolidColorBrush(Color.FromRgb(36, 36, 44)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 56, 68)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 10, 0),
                IsCancel = true
            };
            cancelBtn.Click += (s, e) => { DialogResult = false; Close(); };

            var saveBtn = new Button
            {
                Content = "Save Preferences",
                MinWidth = 144,
                Height = 34,
                Padding = new Thickness(18, 0, 18, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0, 122, 255)),
                BorderThickness = new Thickness(0),
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                IsDefault = true
            };
            saveBtn.Click += Save_Click;

            buttonGroup.Children.Add(cancelBtn);
            buttonGroup.Children.Add(saveBtn);

            Grid.SetColumn(buttonGroup, 1);
            footer.Children.Add(buttonGroup);

            return footer;
        }

        UIElement CreateSidebar()
        {
            var panel = new StackPanel
            {
                Background = new SolidColorBrush(Color.FromRgb(20, 20, 24)),
                Margin = new Thickness(0)
            };

            panel.Children.Add(new TextBlock
            {
                Text = "PREFERENCES",
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147)),
                Margin = new Thickness(18, 18, 0, 10)
            });

            AddNavItem(panel, "🎨", "Appearance & Glass", "Theme, blur & colors", 0);
            AddNavItem(panel, "⚡", "Notch & Geometry", "Placement, size & spring", 1);
            AddNavItem(panel, "🔋", "Battery & Power", "Alerts, saver & limits", 2);
            AddNavItem(panel, "🔔", "Notifications & DND", "Banners, timers & mute", 3);
            AddNavItem(panel, "👀", "Pixel Eyes & Motion", "Idle expressions & note", 4);
            AddNavItem(panel, "⚙️", "Window & Behavior", "Auto-hide & fullscreen", 5);
            AddNavItem(panel, "⌨️", "Shortcuts & Displays", "Hotkeys & target screen", 6);

            return panel;
        }

        void AddNavItem(StackPanel parent, string icon, string title, string subtitle, int index)
        {
            var itemBorder = new Border
            {
                Height = 48,
                Margin = new Thickness(8, 2, 8, 2),
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var iconText = new TextBlock
            {
                Text = icon,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetColumn(iconText, 0);
            grid.Children.Add(iconText);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            textStack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = Brushes.White
            });
            textStack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147))
            });
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            itemBorder.Child = grid;

            itemBorder.MouseEnter += (s, e) =>
            {
                if (_selectedCategoryIndex != index)
                    itemBorder.Background = new SolidColorBrush(Color.FromRgb(32, 32, 38));
            };
            itemBorder.MouseLeave += (s, e) =>
            {
                if (_selectedCategoryIndex != index)
                    itemBorder.Background = Brushes.Transparent;
            };
            itemBorder.MouseLeftButtonDown += (s, e) => SelectCategory(index);

            _navItems.Add(itemBorder);
            parent.Children.Add(itemBorder);
        }

        void SelectCategory(int index)
        {
            _selectedCategoryIndex = index;
            for (int i = 0; i < _navItems.Count; i++)
            {
                if (i == index)
                {
                    _navItems[i].Background = new SolidColorBrush(Color.FromRgb(0, 122, 255));
                    _navItems[i].BorderThickness = new Thickness(0);
                }
                else
                {
                    _navItems[i].Background = Brushes.Transparent;
                    _navItems[i].BorderThickness = new Thickness(0);
                }
            }

            if (index >= 0 && index < _categoryViews.Count)
            {
                _contentHost.Content = _categoryViews[index];
            }
        }

        UIElement CreateAppearanceView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Appearance & Glass", "Customize the frosted acrylic styling, accent colors, and media backdrops."));

            var card1 = CreateCard(
                CreateLabeledControl("Accent Color Theme", _accentTheme),
                CreateLabeledControl("Live Media Backdrop", _mediaBackgroundMode),
                CreateSliderRow("Glass Opacity", _glassOpacity, v => $"{v / 2.2:0}%"),
                CreateToggleRow("Reduce Visual Effects", "Minimize blur intensity and dynamic halos for peak performance", _reduceEffects)
            );
            panel.Children.Add(card1);
            return panel;
        }

        UIElement CreateGeometryView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Dynamic Notch & Geometry", "Tune the resting and expanded size, placement, and animation spring."));

            var card1 = CreateCard(
                CreateLabeledControl("Screen Position", _position),
                CreateSliderRow("Top Notch Offset", _topMargin, v => $"{v:0} px"),
                CreateSliderRow("Compact Width", _compactWidth, v => $"{v:0} px"),
                CreateSliderRow("Expanded Width", _expandedWidth, v => $"{v:0} px"),
                CreateSliderRow("Expanded Height", _expandedHeight, v => $"{v:0} px"),
                CreateSliderRow("Animation Motion Speed", _animationSpeed, v => $"{v:0.0}×")
            );
            panel.Children.Add(card1);
            return panel;
        }

        UIElement CreatePowerView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Battery & Power Alerts", "Manage charging animations, battery level thresholds, and audio feedback."));

            var card1 = CreateCard(
                CreateLabeledControl("Battery Saver Mode", _batterySaverMode),
                CreateSliderRow("Low Battery Alert Level", _lowBatteryThreshold, v => $"{v:0}%"),
                CreateSliderRow("Critical Battery Alert Level", _criticalBatteryThreshold, v => $"{v:0}%"),
                CreateToggleRow("Charge Target Reminder", "Prompt to unplug once battery reaches a specified target", _chargeLimitReminder),
                CreateSliderRow("Target Charge Threshold", _chargeLimitPercent, v => $"{v:0}%"),
                CreateToggleRow("Power Cable Sounds", "Play sound chime when power cord is connected or removed", _playPowerSounds),
                CreateToggleRow("Critical Warnings Over Fullscreen", "Allow critical battery warnings to overlay exclusive games/presentations", _criticalOverFullscreen)
            );
            panel.Children.Add(card1);
            return panel;
        }

        UIElement CreateNotificationsView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Notifications & Do Not Disturb", "Control banner alerts, auto-dismiss timers, and app filters."));

            var card1 = CreateCard(
                CreateToggleRow("App Notification Banners", "Display top-edge pop-downs from WhatsApp and allowed apps", _appNotifications),
                CreateToggleRow("Do Not Disturb Mode", "Silence all non-critical popups and banners", _doNotDisturb),
                CreateSliderRow("Banner Display Duration", _notificationDuration, v => $"{v:0} sec"),
                CreateToggleRow("Track Change Pop-down", "Show brief island badge when music track changes", _trackNotifications),
                CreateToggleRow("Playback Feedback", "Show brief Playing / Paused indicator in the island", _playbackFeedback)
            );
            panel.Children.Add(card1);

            var card2 = CreateCard(
                new TextBlock
                {
                    Text = "Muted Apps (one app name per line, e.g. Spotify, Slack):",
                    Foreground = new SolidColorBrush(Color.FromRgb(180, 192, 210)),
                    FontSize = 12,
                    Margin = new Thickness(0, 2, 0, 6)
                },
                _mutedApps
            );
            _mutedApps.AcceptsReturn = true;
            _mutedApps.MinHeight = 70;
            _mutedApps.Padding = new Thickness(10, 8, 10, 8);
            _mutedApps.TextWrapping = TextWrapping.Wrap;
            StyleInput(_mutedApps);

            panel.Children.Add(card2);
            return panel;
        }

        UIElement CreateEyesView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Pixel Eyes & Expressions", "Delightful retro eyes that look around, blink, and react to state."));

            var card1 = CreateCard(
                CreateToggleRow("Pixel Eyes While Idle", "Show animated retro pixel eyes in the island during idle", _showIdleEyes),
                CreateToggleRow("Welcome Note", "Show friendly greeting note when idle starts", _showWelcomeNote),
                CreateLabeledControl("Custom Welcome Greeting", _welcomeMessage),
                CreateToggleRow("Reduce Motion", "Replace elastic spring bounces with simple fades", _reducedMotion)
            );
            panel.Children.Add(card1);
            return panel;
        }

        UIElement CreateBehaviorView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Window & Behavior", "Automatic hiding, hover triggers, and system startup."));

            var card1 = CreateCard(
                CreateToggleRow("Auto-Hide In Apps", "Slide under top screen edge after 3 sec when in apps (bumping top notch ceiling reveals it)", _autoHideWhenAppActive),
                CreateToggleRow("Expand On Hover", "Expand the island into full interactive card on mouse hover", _expandOnHover),
                CreateToggleRow("Hide In Fullscreen Games", "Automatically hide the island during exclusive-fullscreen apps", _hideOnFullscreen),
                CreateToggleRow("Launch on Windows Startup", "Automatically start Glass Island when signing in", _launchAtSignIn),
                CreateToggleRow("Diagnostics Logging", "Record CPU and RAM metrics to app.log for performance tracking", _debugStatsLog)
            );
            panel.Children.Add(card1);
            return panel;
        }

        UIElement CreateShortcutsView()
        {
            var panel = new StackPanel();
            panel.Children.Add(CreateHeader("Shortcuts & Displays", "Choose target display monitor and global keyboard shortcuts."));

            var card1 = CreateCard(
                CreateLabeledControl("Target Monitor", _targetMonitor),
                CreateLabeledControl("Toggle Island Hotkey", _toggleIslandHotkey),
                CreateLabeledControl("Toggle Do Not Disturb Hotkey", _toggleDndHotkey),
                new TextBlock
                {
                    Text = "Shortcut format: Win, Alt, Ctrl, or Shift followed by a key (e.g. Win+Alt+I). Shortcuts require at least one modifier.",
                    Foreground = new SolidColorBrush(Color.FromRgb(140, 154, 174)),
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 6),
                    TextWrapping = TextWrapping.Wrap
                }
            );
            panel.Children.Add(card1);

            var card2 = CreateCard(
                CreateLabeledControl("Local Media Frame Server Token", _mediaCaptureToken)
            );
            panel.Children.Add(card2);
            return panel;
        }

        UIElement CreateHeader(string title, string description)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 0, 0, 4)
            });
            stack.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(140, 153, 172)),
                TextWrapping = TextWrapping.Wrap
            });
            return stack;
        }

        static Border CreateCard(params UIElement[] children)
        {
            var panel = new StackPanel();
            for (int i = 0; i < children.Length; i++)
            {
                if (i > 0)
                {
                    panel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = new SolidColorBrush(Color.FromRgb(40, 40, 48)),
                        Margin = new Thickness(0, 8, 0, 8)
                    });
                }
                panel.Children.Add(children[i]);
            }

            return new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(28, 28, 34)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(44, 44, 52)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 0, 16),
                Child = panel
            };
        }

        static UIElement CreateToggleRow(string title, string description, CheckBox backing)
        {
            var row = new Grid
            {
                Margin = new Thickness(0, 4, 0, 4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var textPanel = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            textPanel.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium
            });
            if (!string.IsNullOrEmpty(description))
            {
                textPanel.Children.Add(new TextBlock
                {
                    Text = description,
                    Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 147)),
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            Grid.SetColumn(textPanel, 0);
            row.Children.Add(textPanel);

            // iOS-style switch
            var track = new Border
            {
                Width = 44,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                VerticalAlignment = VerticalAlignment.Center
            };
            var knob = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            track.Child = knob;

            void UpdateSwitch(bool isChecked)
            {
                track.Background = isChecked
                    ? new SolidColorBrush(Color.FromRgb(52, 199, 89))
                    : new SolidColorBrush(Color.FromRgb(58, 58, 66));
                knob.Margin = isChecked
                    ? new Thickness(23, 0, 3, 0)
                    : new Thickness(3, 0, 23, 0);
            }

            UpdateSwitch(backing.IsChecked == true);
            backing.Checked += (s, e) => UpdateSwitch(true);
            backing.Unchecked += (s, e) => UpdateSwitch(false);

            row.MouseLeftButtonDown += (s, e) =>
            {
                backing.IsChecked = !(backing.IsChecked == true);
                e.Handled = true;
            };

            Grid.SetColumn(track, 1);
            row.Children.Add(track);
            return row;
        }

        static UIElement CreateSliderRow(string label, Slider slider, Func<double, string> format)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };

            var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelText = new TextBlock
            {
                Text = label,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(labelText, 0);
            header.Children.Add(labelText);

            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(36, 36, 44)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 56, 68)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            var badgeText = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(10, 132, 255)),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            };
            badge.Child = badgeText;
            Grid.SetColumn(badge, 1);
            header.Children.Add(badge);

            panel.Children.Add(header);

            slider.Margin = new Thickness(0, 2, 0, 0);
            slider.Height = 22;
            slider.ValueChanged += (s, e) => badgeText.Text = format(e.NewValue);
            badgeText.Text = format(slider.Value);

            panel.Children.Add(slider);
            return panel;
        }

        static UIElement CreateLabeledControl(string label, Control control)
        {
            var field = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            field.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(0, 0, 0, 6)
            });
            StyleInput(control);
            field.Children.Add(control);
            return field;
        }

        static void StyleInput(Control control)
        {
            control.Foreground = Brushes.White;
            control.Background = new SolidColorBrush(Color.FromRgb(36, 36, 44));
            control.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 56, 68));
            control.BorderThickness = new Thickness(1);
            control.MinHeight = 34;

            if (control is TextBox textBox)
                textBox.Padding = new Thickness(9, 6, 9, 6);

            if (control is ComboBox comboBox)
            {
                comboBox.Padding = new Thickness(9, 5, 9, 5);
                comboBox.ItemContainerStyle = new Style(typeof(ComboBoxItem));
                comboBox.ItemContainerStyle.Setters.Add(
                    new Setter(Control.ForegroundProperty, Brushes.White));
                comboBox.ItemContainerStyle.Setters.Add(
                    new Setter(Control.BackgroundProperty, control.Background));
                comboBox.ItemContainerStyle.Setters.Add(
                    new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));
            }
        }

        static Button CreatePresetChip(string title, Action action)
        {
            var btn = new Button
            {
                Content = title,
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(4, 0, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(220, 220, 230)),
                Background = new SolidColorBrush(Color.FromRgb(36, 36, 44)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 56, 68)),
                BorderThickness = new Thickness(1),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
            btn.Click += (s, e) => action();
            return btn;
        }

        static Slider CreateSlider(double minimum, double maximum, double tick = 1)
            => new Slider
            {
                Minimum = minimum,
                Maximum = maximum,
                TickFrequency = tick,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };

        void ApplyPresetMinimal()
        {
            _showIdleEyes.IsChecked = false;
            _showWelcomeNote.IsChecked = false;
            _reducedMotion.IsChecked = true;
            _reduceEffects.IsChecked = true;
            _compactWidth.Value = 130;
            _mediaBackgroundMode.SelectedItem = "Off";
            _batterySaverMode.SelectedItem = "Auto (on battery or low charge)";
        }

        void ApplyPresetExpressive()
        {
            _showIdleEyes.IsChecked = true;
            _showWelcomeNote.IsChecked = true;
            _reducedMotion.IsChecked = false;
            _reduceEffects.IsChecked = false;
            _compactWidth.Value = 140;
            _mediaBackgroundMode.SelectedItem = "Animated thumbnail";
            _batterySaverMode.SelectedItem = "Off";
        }

        void ApplyPresetBatterySaver()
        {
            _showIdleEyes.IsChecked = false;
            _reducedMotion.IsChecked = true;
            _reduceEffects.IsChecked = true;
            _mediaBackgroundMode.SelectedItem = "Off";
            _batterySaverMode.SelectedItem = "Always On";
        }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!SystemWindowHelper.TryParseHotkey(_toggleIslandHotkey.Text, out _, out _) ||
                !SystemWindowHelper.TryParseHotkey(_toggleDndHotkey.Text, out _, out _))
            {
                MessageBox.Show(this,
                    "Enter valid shortcuts such as Win+Alt+I or Ctrl+Shift+D. Each shortcut needs a modifier and a key.",
                    "Invalid keyboard shortcut", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings.AccentTheme = _accentTheme.SelectedItem as string ?? "Artwork";
            string selectedMediaBackground = _mediaBackgroundMode.SelectedItem as string;
            _settings.MediaBackgroundMode = selectedMediaBackground == "Off"
                ? "Off"
                : selectedMediaBackground == "Real video"
                    ? "RealVideo"
                    : "AnimatedThumbnail";

            string selectedSaver = _batterySaverMode.SelectedItem as string;
            _settings.BatterySaverMode = selectedSaver == "Always On"
                ? "On"
                : selectedSaver == "Off"
                    ? "Off"
                    : "Auto";

            _settings.GlassOpacity = (int)Math.Round(_glassOpacity.Value);
            _settings.Position = _position.SelectedItem as string ?? "Center";
            _settings.TargetMonitorIndex = Math.Max(0, _targetMonitor.SelectedIndex);
            _settings.HotkeyToggleIsland = _toggleIslandHotkey.Text.Trim();
            _settings.HotkeyToggleDnd = _toggleDndHotkey.Text.Trim();
            _settings.CompactWidth = _compactWidth.Value;
            _settings.ExpandedWidth = _expandedWidth.Value;
            _settings.ExpandedHeight = _expandedHeight.Value;
            _settings.TopMargin = _topMargin.Value;
            _settings.AnimationSpeed = _animationSpeed.Value;
            _settings.NotificationDurationSeconds = (int)Math.Round(_notificationDuration.Value);
            _settings.LowBatteryThreshold = (int)Math.Round(_lowBatteryThreshold.Value);
            _settings.CriticalBatteryThreshold = (int)Math.Round(_criticalBatteryThreshold.Value);
            _settings.ChargeLimitPercent = (int)Math.Round(_chargeLimitPercent.Value);

            _settings.ShowIdleEyes = _showIdleEyes.IsChecked == true;
            _settings.ShowWelcomeNote = _showWelcomeNote.IsChecked == true;
            _settings.WelcomeMessage = _welcomeMessage.Text;
            _settings.ReducedMotion = _reducedMotion.IsChecked == true;
            _settings.ReduceEffects = _reduceEffects.IsChecked == true;
            _settings.AppNotificationsEnabled = _appNotifications.IsChecked == true;
            _settings.ShowTrackNotifications = _trackNotifications.IsChecked == true;
            _settings.ShowPlaybackFeedback = _playbackFeedback.IsChecked == true;
            _settings.ExpandOnHover = _expandOnHover.IsChecked == true;
            _settings.LaunchAtSignIn = _launchAtSignIn.IsChecked == true;
            _settings.ChargeLimitReminderEnabled = _chargeLimitReminder.IsChecked == true;
            _settings.PlayPowerSounds = _playPowerSounds.IsChecked == true;
            _settings.CriticalOverFullscreen = _criticalOverFullscreen.IsChecked == true;
            _settings.HideOnFullscreen = _hideOnFullscreen.IsChecked == true;
            _settings.AutoHideWhenAppActive = _autoHideWhenAppActive.IsChecked == true;
            _settings.DoNotDisturb = _doNotDisturb.IsChecked == true;
            _settings.DebugStatsLog = _debugStatsLog.IsChecked == true;

            _settings.MutedNotificationApps = _mutedApps.Text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(name => name.Trim())
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            _settings.Normalize();
            ResultSettings = _settings;
            DialogResult = true;
        }
    }
}
