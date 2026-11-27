using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GlassIsland
{
    internal sealed class FileShareRequest
    {
        const int MaxFileCount = 16;

        FileShareRequest(IReadOnlyList<string> files)
        {
            Files = files;
        }

        public IReadOnlyList<string> Files { get; }
        public string Preview => string.Join(Environment.NewLine, Files.Take(3).Select(Path.GetFileName));

        public static bool TryCreate(IEnumerable<string> paths, out FileShareRequest request)
        {
            request = null;
            if (paths == null)
                return false;

            string[] files = paths
                .Where(path => !string.IsNullOrWhiteSpace(path) &&
                               (File.Exists(path) || Directory.Exists(path)))
                .Take(MaxFileCount)
                .ToArray();
            if (files.Length == 0)
                return false;

            request = new FileShareRequest(files);
            return true;
        }
    }
}
