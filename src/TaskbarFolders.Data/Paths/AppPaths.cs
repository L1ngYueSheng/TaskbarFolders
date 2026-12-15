using System;
using System.IO;

namespace TaskbarFolders.Data.Paths
{
    /// <summary>
    /// Provides standard directory paths used by TaskbarFolders.
    /// </summary>
    public static class AppPaths
    {
        private const string AppFolderName = "TaskbarFolders";

        /// <summary>
        /// Gets the default root directory where user taskbar folders live (%USERPROFILE%\TaskbarFolders).
        /// </summary>
        public static string DefaultRootFolder
        {
            get
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrEmpty(userProfile))
                {
                    userProfile = Environment.GetEnvironmentVariable("USERPROFILE");
                }
                if (string.IsNullOrEmpty(userProfile))
                {
                    userProfile = AppDomain.CurrentDomain.BaseDirectory;
                }
                return Path.Combine(userProfile, AppFolderName);
            }
        }

        /// <summary>
        /// Gets the roaming configuration directory (%APPDATA%\TaskbarFolders).
        /// </summary>
        public static string ConfigDirectory
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(appData))
                {
                    appData = AppDomain.CurrentDomain.BaseDirectory;
                }
                return Path.Combine(appData, AppFolderName);
            }
        }

        /// <summary>
        /// Gets the path to the persisted folders configuration file (%APPDATA%\TaskbarFolders\folders.json).
        /// </summary>
        public static string FoldersConfigFilePath
        {
            get
            {
                return Path.Combine(ConfigDirectory, "folders.json");
            }
        }

        /// <summary>
        /// Gets the directory storing pinnable native taskbar shortcuts for each folder (%APPDATA%\TaskbarFolders\PinnedShortcuts).
        /// </summary>
        public static string PinnedShortcutsDirectory
        {
            get
            {
                return Path.Combine(ConfigDirectory, "PinnedShortcuts");
            }
        }

        /// <summary>
        /// Gets the local log directory (%LOCALAPPDATA%\TaskbarFolders\logs).
        /// </summary>
        public static string LogDirectory
        {
            get
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(localAppData))
                {
                    localAppData = AppDomain.CurrentDomain.BaseDirectory;
                }
                return Path.Combine(Path.Combine(localAppData, AppFolderName), "logs");
            }
        }

        /// <summary>
        /// Ensures the default root folder exists and returns its full path.
        /// </summary>
        public static string EnsureDefaultRootFolderExists()
        {
            string path = DefaultRootFolder;
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
            return path;
        }
    }
}
