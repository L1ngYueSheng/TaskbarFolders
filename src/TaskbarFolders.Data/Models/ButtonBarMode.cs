namespace TaskbarFolders.Data.Models
{
    /// <summary>
    /// Controls whether the optional floating folder button bar is displayed alongside the taskbar.
    /// Hidden is the default when folders are pinned directly as native taskbar shortcuts.
    /// </summary>
    public enum ButtonBarMode
    {
        Hidden = 0,
        FloatingAboveTaskbar = 1
    }
}
