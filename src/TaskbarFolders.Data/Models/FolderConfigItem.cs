using System;
using System.Collections.Generic;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Persisted configuration entry for a single taskbar folder.
    /// </summary>
    public sealed class FolderConfigItem
    {
        private static readonly string[] SupportedIconExtensions = new string[] { ".ico", ".png", ".exe", ".dll" };

        public string Id { get; set; }
        public string FolderName { get; set; }
        public string IconPath { get; set; }
        public int Order { get; set; }
        public List<string> ItemsOrder { get; set; }

        public FolderConfigItem()
        {
            Id = Guid.NewGuid().ToString("D");
            ItemsOrder = new List<string>();
        }

        /// <summary>
        /// Validates whether iconPath is empty (default folder icon) or uses a supported format (.ico, .png, .exe, .dll).
        /// Supports optional trailing resource index such as "shell32.dll,3".
        /// </summary>
        public static bool IsSupportedIconPath(string iconPath)
        {
            if (string.IsNullOrEmpty(iconPath))
            {
                return true;
            }

            string trimmed = iconPath.Trim();
            if (trimmed.Length == 0)
            {
                return true;
            }

            string pathPart = trimmed;
            int commaIdx = trimmed.LastIndexOf(',');
            if (commaIdx > 0)
            {
                string suffix = trimmed.Substring(commaIdx + 1).Trim();
                int dummyIndex;
                if (int.TryParse(suffix, out dummyIndex))
                {
                    pathPart = trimmed.Substring(0, commaIdx).Trim();
                }
            }

            if (string.IsNullOrEmpty(pathPart) ||
                pathPart.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(pathPart);
            if (string.IsNullOrEmpty(ext))
            {
                return false;
            }

            for (int i = 0; i < SupportedIconExtensions.Length; i++)
            {
                if (string.Equals(ext, SupportedIconExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public FolderConfigItem Clone()
        {
            FolderConfigItem copy = new FolderConfigItem();
            copy.Id = Id;
            copy.FolderName = FolderName;
            copy.IconPath = IconPath;
            copy.Order = Order;
            copy.ItemsOrder = ItemsOrder != null ? new List<string>(ItemsOrder) : new List<string>();
            return copy;
        }
    }
}
