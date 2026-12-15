using System.Collections.Generic;

namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Root configuration structure persisted in %APPDATA%\TaskbarFolders\folders.json.
    /// </summary>
    public sealed class FoldersConfig
    {
        public int Version { get; set; }
        public string RootFolder { get; set; }
        public AppSettings Settings { get; set; }
        public List<FolderConfigItem> Folders { get; set; }
        public List<string> ExcludedFolders { get; set; }

        public FoldersConfig()
        {
            Version = 1;
            Settings = new AppSettings();
            Folders = new List<FolderConfigItem>();
            ExcludedFolders = new List<string>();
        }
    }
}
