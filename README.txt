GLASS ISLAND - a glass-style Dynamic Island for Windows 10/11

Run it
1. Install the .NET 8 SDK:   winget install Microsoft.DotNet.SDK.8
2. Open a terminal in this folder and run:   dotnet run
   The island appears along the top edge of your main screen.

Use it
- Activity flow:
  App / system activity (Media, Clock, or an allowed app notification)
      -> Windows media, Clock, or notification APIs
      -> Glass Island selects the matching activity
      -> Compact pill, then hover/click to expand and swipe between active pages
      -> Activity ends or notification expires, and its island view is removed
- The island stays visible on the Windows desktop and while media is playing or a Clock timer/stopwatch is active, including over other apps and browsers. When idle, it hides behind other apps; click within 8 pixels of a monitor's top-center edge to reveal it temporarily. Clicking an inactive/empty area of the pill does nothing; right-click for its menu.
- The pill springs into view when revealed; while music or a Clock timer/stopwatch is running, it has a gentle wobble, bob, breathing scale, and glass-sheen pulse. Reduced Motion disables motion; Reduce Effects disables the extra breathing and sheen. Album art or a music note appears for media; the idle pill has no placeholder icon.
- When the island is idle on the signed-in desktop, a pair of calm, static pixel eyes appears with an optional welcome note. The eyes stay hidden while media, Clock, charging, notifications, or file sharing are active, and the island remains hidden on Windows' secure lock screen.
- While media is playing, the compact pill shows a seven-bar, smoothly staggered waveform in the album's accent color; it settles when playback pauses.
- When no media or Clock activity is running, no alarm or notification is being shown, and Windows reports the battery is charging, the compact pill grows into a restrained charging layout with a green bolt badge, battery percentage, and charge-level bar. The bar fill eases when the reported level changes, with a subtle highlight sweeping only across the filled portion.
- Clicking the compact pill plays a short, smooth shake-and-bounce response without interrupting its ongoing music animation.
- The glass surface uses Windows acrylic blur with a cool tinted overlay, fine edge highlights, and a soft shadow.
- Hover or click the compact media/Clock section to open its expanded controls directly. Use previous / play-pause / next and click-to-seek; the expanded panel stays open for 4.5 seconds after the pointer leaves, and will not collapse while the pointer is still over it.
- Track changes can expand the island briefly as a now-playing notification.
- Changing the Windows output volume opens a short volume card with an animated level meter and an interactive slider; adjusting it changes the default playback device volume. Mute and volume remain in the temporary card rather than cluttering the compact island.
- Plugging in animates an energized charge ripple and spark; unplugging sends the spark away and gives the battery icon a brief release motion. Reduced Motion and Reduce Effects suppress these decorative animations.
- On the expanded Music page, the album-color background glow responds to detected bass transients, and the progress fill/playhead ease smoothly forward with playback time. The playhead briefly pulses on detected beats. Audio is analyzed from short-lived Windows loopback samples in memory only; it is not saved or transmitted, and capture stops when playback pauses or the Music page closes.
- Active Windows Clock timers and stopwatches remain visible in the compact pill while Clock is available; stopped activities and stale entries clear when Clock reports no activity or its window is closed. The next enabled alarm appears after opening Clock's Alarm view. Click a Clock item in the island to open Clock.
- Expand a running or paused Clock timer/stopwatch to use separate Start, Pause, and Stop controls; the controls search the matching Clock panel first and fall back to the full Clock window. Stop resets a stopwatch or stops a timer. The Clock value has a gentle pulse only while its activity is running, and the expanded island makes room for activity tabs so they do not overlap the controls.
- Clock reads and button actions are serialized, and stale media metadata refreshes are ignored so overlapping activity updates do not overwrite newer state.
- Clock activity survives a brief unreadable accessibility poll, clears after a readable view reports no task for the grace period, and clears immediately when the Clock window closes.
- When music and a Clock task are both running, the compact pill keeps its compact layout; expand it to switch between separate Music and Clock pages in the same island using the labeled page tabs or a horizontal swipe. The pages never merge into one panel or open as separate islands.
- App notifications appear briefly as a topmost island banner that drops down from the top edge even while another app or browser is active. Click a banner or its expanded notification card to open the sending app; the expanded card also has an Open app action, and WhatsApp retains its Share file action. The popup dismisses after a few seconds and the notification leaves the island after 15 seconds.
- Notification banners use the sending app's Windows icon (including WhatsApp when Windows provides its app logo) with the notification title/message instead of the generic message glyph.
- WhatsApp notifications show Open WhatsApp and Share file actions in the expanded notification. Share file lets you choose files and open the file actions window; WhatsApp opens only when you choose its action, and you still select the chat and send manually. The app does not read chats or send messages/files automatically. Notification access is optional, requires Windows notification permission, and processes app-provided titles/previews locally without uploading them.
- Right-click the island and choose Apps, Settings & Folders to search and open installed apps (including WhatsApp when installed), Windows Settings pages, and common folders. Pin up to 12 shortcuts.
- App activities flow from Windows media sessions, Clock state, or permitted app notifications into the island's compact view; hover, click, or swipe to inspect expanded activity. The island returns to its regular compact state when a notification expires or a media/Clock activity ends.
- Windows exposes activities through its own APIs, rather than OriginOS live activities or camera-cutout integration. Calls, navigation, and other app activity can appear only when Windows exposes them through a supported media session or an allowed notification.
- Right-click and choose Enable app notifications to request access to notifications from other apps. This feature requires installing the signed MSIX package; the unpackaged executable cannot receive full notification access.
- Right-click the island for controls, settings, and quit.
- Right-click and open Quick Windows Settings for direct links to Wi-Fi, Bluetooth, Nearby sharing, Network, Sound, Display, Notifications, Personalization, or all Windows Settings. These links open the Windows-managed settings pages; they do not directly toggle radios.
- Choose Island Settings from the context menu to adjust the accent theme, glass opacity, pill widths, display and screen position, keyboard shortcuts, eye and welcome-note visibility, animation speed, reduced motion, and effects reduction. Settings also control hover expansion, sign-in launch, track-change banners, app-notification duration and muted app names, and brief playback feedback. The expanded Clock page includes an Open Clock shortcut.
- Choose Off, Animated thumbnail, or Real video under Media background. For a YouTube live background in Brave, load the unpacked extension from the sibling BraveCanvasExtension folder (brave://extensions, enable Developer mode, then Load unpacked). In Island Settings select Real video and copy the Extension token into the extension's token setup page. Open the YouTube video in Brave, start playback, click the extension toolbar button, and choose Start live video background. The app binds its authenticated WebSocket only to 127.0.0.1:47831; frames are 320x180 JPEG and are sent only while the expanded media card is visible. The extension starts capture only on your click, keeps tab audio routed to playback, and falls back to the animated thumbnail if the tab pauses, becomes hidden, disconnects, or the island collapses. Click Stop capture in the extension to end capture. After updating extension files, click Reload at brave://extensions and refresh the YouTube tab. Real video requires the browser extension; normal media detection and controls work without it.
- Use the gear button in the expanded island to open settings.
- Use the notification-center button or right-click menu for the Glass Island Center.
- Open the Desktop dashboard from the expanded island or right-click menu. Search Start menu apps, launch them, and pin favorites to the dock.
- Work with anything that shows up in Windows' media overlay (Spotify, browsers, VLC, etc).

Dynamic Island Animations (from Video)
- Right-click the island and open "Dynamic Island Animations (from Video)" to trigger any demo:
  1. Lock Screen & Unlock Padlock: Compact padlock icon in the island that lifts and rotates open on unlock with elastic bounce and haptic click. Automatically integrates with Windows lock/unlock (Win+L).
  2. Silent Mode Switch: Smooth horizontal expansion showing an orange slashed bell and a red "Silent" capsule badge with bell pendulum wobble.
  3. Ring Mode Switch: White ringing bell with sound waves and a "Ring" label with ringing wobble.
  4. Low Battery: Pill expands with white "Low Battery" text and horizontal red battery glyph showing charge level and "20%".
  5. Charging: Clean Apple iOS charging layout with bold "Charging" label, green percentage, and green horizontal battery with lightning bolt.
  6. Screen Recording: 3-phase sequence: 3-2-1 countdown pop, live pulsating red dot with elapsed timer, and "Recording Saved to Photos" with video thumbnail preview.
  7. Voice Recording / Memos: Live 12-bar animated red waveform equalizer undulating in real-time, elapsed timer, and red stop button, settling into audio track with green checkmark.
  8. Face ID Unlock: Dynamic Island fluidly morphs into a square squircle box with 4 corner viewfinder brackets, face features, and scanning laser, springing into a vibrant Apple green checkmark circle.
  9. AirPods Connected: Dynamic Island expands with dual AirPods Pro vector glyph, device name, and circular battery progress ring.
  10. Timer Countdown: Orange circular pie progress ring with remaining countdown time.
  11. Dual Island Mode: Splits the dynamic island into two independent floating elements (main pill + detached 38x38 obsidian glass circle with timer) separated by a transparent gap.

Glass Island Center
- Shows recent track changes and playback start/pause activity from this app.
- Provides shortcuts to Windows Display, Sound, Notifications, Bluetooth, Network, and Personalization settings.
- The activity feed is local to the current app session; it does not collect notifications from other apps.
- After the packaged app is installed and Windows notification access is allowed, notifications from other apps can also appear as island banners.
- Windows Settings shortcuts open the system pages; protected Windows controls and other apps' private settings remain managed by Windows or those apps.

Desktop dashboard
- Opens as a regular, closable Windows app window; press Escape or use Close dashboard to exit.
- Lists shortcuts found in the Windows Start menu. Search to filter, Open to launch, and Pin to dock to save a favorite.
- The dashboard cannot reskin other apps or replace the Windows desktop shell.

Settings
- Change the island's display, horizontal position, glass intensity, dimensions, and toggle/DND keyboard shortcuts.
- Choose hover expansion, reduced motion, notification privacy preferences, and track-change notification behavior and duration.
- Preferences are saved in %LOCALAPPDATA%\GlassIsland\settings.json.
- If preferences cannot be read, Glass Island warns you and preserves the existing file. Saving preferences explicitly replaces it with the current settings.

Make a standalone app
   dotnet publish -c Release -r win-x64 --self-contained false
   (exe ends up in bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\)
   Put a shortcut to GlassIsland.exe in the folder opened by Win+R -> shell:startup to launch at login.

Enable notifications from other apps
   The notification listener requires an MSIX package with the userNotificationListener capability and the runFullTrust capability.
   Install Visual Studio's MSIX Packaging Tools and the Windows 10/11 SDK, then build GlassIsland.Package.wapproj for Release x64.
   Sign the generated MSIX with a certificate trusted by this PC and install it.
   Launch the installed Glass Island app and allow notification-listener permission when Windows asks. You can also use the island's right-click menu to request access.
   For notification access after sign-in, set the Startup-folder shortcut to launch the installed package rather than the unpackaged executable.
