using System;
using System.IO;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Represents a single application shortcut item inside a top-level taskbar folder.
    /// </summary>
    public sealed class AppShortcutItem
    {
        private static readonly string[] SupportedExtensions = new string[] { ".lnk", ".url", ".exe" };

        public string FileName { get; set; }
        public string DisplayName { get; set; }
        public string FullPath { get; set; }
        public string Extension { get; set; }
        public DateTime LastWriteTimeUtc { get; set; }

        /// <summary>
        /// Returns true if the given file path or file name is a supported application entry (.lnk, .url, .exe).
        /// </summary>
        public static bool IsSupportedShortcutFile(string pathOrFileName)
        {
            if (string.IsNullOrEmpty(pathOrFileName))
            {
                return false;
            }

            string ext = Path.GetExtension(pathOrFileName);
            if (string.IsNullOrEmpty(ext))
            {
                return false;
            }

            for (int i = 0; i < SupportedExtensions.Length; i++)
            {
                if (string.Equals(ext, SupportedExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
