namespace TaskbarFolders.Launcher.Models
{
    /// <summary>
    /// Parsed metadata and validity status for a shortcut item (.lnk, .url, .exe).
    /// </summary>
    public sealed class ResolvedShortcut
    {
        public string ShortcutPath { get; set; }
        public string DisplayName { get; set; }
        public ShortcutKind Kind { get; set; }
        public string TargetPath { get; set; }
        public string TargetUrl { get; set; }
        public string Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public string IconLocation { get; set; }
        public int IconIndex { get; set; }
        public int ShowCommand { get; set; }
        public bool IsShellObjectShortcut { get; set; }
        public bool IsBroken { get; set; }
        public string BrokenReason { get; set; }
    }
}
