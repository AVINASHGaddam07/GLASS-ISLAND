using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace GlassIsland
{
    internal static class ShortcutCatalog
    {
        public static List<AppShortcut> Load(IEnumerable<string> pinnedPaths)
        {
            var pinned = new HashSet<string>(pinnedPaths, StringComparer.OrdinalIgnoreCase);
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
            };
            var shortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            AddQuickLinks(shortcuts);
            AddAppsFolderShortcuts(shortcuts);

            foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(root))
                    continue;

                var pendingDirectories = new Stack<string>();
                pendingDirectories.Push(root);
                while (pendingDirectories.Count > 0)
                {
                    string directory = pendingDirectories.Pop();
                    try
                    {
                        foreach (string path in Directory.EnumerateFiles(directory, "*.lnk"))
                        {
                            string name = Path.GetFileNameWithoutExtension(path);
                            if (!string.IsNullOrWhiteSpace(name))
                                shortcuts.TryAdd(path, name);
                        }

                        foreach (string child in Directory.EnumerateDirectories(directory))
                            pendingDirectories.Push(child);
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                    catch (DirectoryNotFoundException)
                    {
                    }
                }
            }

            return shortcuts
                .Select(entry => new AppShortcut(entry.Value, entry.Key, pinned.Contains(entry.Key)))
                .OrderByDescending(app => app.IsPinned)
                .ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        static void AddAppsFolderShortcuts(IDictionary<string, string> shortcuts)
        {
            Type shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
                throw new InvalidOperationException("Windows AppsFolder is unavailable.");

            object shell = Activator.CreateInstance(shellType);
            object folder = null;
            object items = null;
            try
            {
                dynamic shellObject = shell;
                folder = shellObject.Namespace("shell:AppsFolder");
                if (folder == null)
                    throw new InvalidOperationException("Windows AppsFolder could not be opened.");

                dynamic folderObject = folder;
                items = folderObject.Items();
                dynamic itemCollection = items;
                int count = itemCollection.Count;
                for (int index = 0; index < count; index++)
                {
                    object item = itemCollection.Item(index);
                    try
                    {
                        dynamic appItem = item;
                        string name = appItem.Name as string;
                        string path = appItem.Path as string;
                        string appId = null;
                        try
                        {
                            appId = appItem.ExtendedProperty("System.AppUserModel.ID") as string;
                        }
                        catch (COMException)
                        {
                            appId = null;
                        }

                        if (string.IsNullOrWhiteSpace(name))
                            continue;

                        string target;
                        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                            target = path;
                        else if (!string.IsNullOrWhiteSpace(appId))
                            target = $"shell:AppsFolder\\{appId}";
                        else
                            continue;

                        if (!string.IsNullOrWhiteSpace(target))
                            shortcuts.TryAdd(target, name);
                    }
                    finally
                    {
                        ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                ReleaseComObject(items);
                ReleaseComObject(folder);
                ReleaseComObject(shell);
            }
        }

        static void ReleaseComObject(object value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.FinalReleaseComObject(value);
        }

        static void AddQuickLinks(IDictionary<string, string> shortcuts)
        {
            AddFolder(shortcuts, "Desktop", Environment.SpecialFolder.DesktopDirectory);
            AddFolder(shortcuts, "Documents", Environment.SpecialFolder.MyDocuments);
            AddFolder(shortcuts, "Downloads", null,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            AddFolder(shortcuts, "Pictures", Environment.SpecialFolder.MyPictures);
            AddFolder(shortcuts, "Music", Environment.SpecialFolder.MyMusic);
            AddFolder(shortcuts, "Videos", Environment.SpecialFolder.MyVideos);
            shortcuts.TryAdd("shell:MyComputerFolder", "This PC");
            shortcuts.TryAdd("ms-settings:", "Windows Settings");
            shortcuts.TryAdd("ms-settings:network", "Network Settings");
            shortcuts.TryAdd("ms-settings:network-wifi", "Wi-Fi Settings");
            shortcuts.TryAdd("ms-settings:nearbysharing", "Nearby Sharing Settings");
            shortcuts.TryAdd("ms-settings:sound", "Sound Settings");
            shortcuts.TryAdd("ms-settings:display", "Display Settings");
            shortcuts.TryAdd("ms-settings:notifications", "Notification Settings");
            shortcuts.TryAdd("ms-settings:bluetooth", "Bluetooth Settings");
            shortcuts.TryAdd("ms-settings:personalization", "Personalization Settings");
        }

        static void AddFolder(
            IDictionary<string, string> shortcuts,
            string name,
            Environment.SpecialFolder? knownFolder,
            string path = null)
        {
            path ??= Environment.GetFolderPath(knownFolder.Value);
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                shortcuts.TryAdd(path, name);
        }
    }
}
