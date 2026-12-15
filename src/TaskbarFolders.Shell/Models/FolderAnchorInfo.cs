using System.Windows;

namespace TaskbarFolders.Shell.Models
{
    /// <summary>
    /// Screen and DPI anchor metadata passed from a clicked taskbar folder button to the popup panel.
    /// </summary>
    public sealed class FolderAnchorInfo
    {
        public string FolderId { get; set; }
        public string FolderName { get; set; }
        public Rect ButtonScreenBoundsPx { get; set; }
        public Rect ButtonBoundsDip { get; set; }
        public Rect TaskbarBoundsPx { get; set; }
        public Rect MonitorBoundsPx { get; set; }
        public Rect MonitorWorkAreaPx { get; set; }
        public TaskbarEdge TaskbarEdge { get; set; }
        public double DpiScaleX { get; set; }
        public double DpiScaleY { get; set; }
    }
}
