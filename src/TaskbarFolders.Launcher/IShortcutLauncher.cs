using TaskbarFolders.Launcher.Models;

namespace TaskbarFolders.Launcher
{
    /// <summary>
    /// Contract for shortcut resolution, launching, and Explorer location reveal.
    /// </summary>
    public interface IShortcutLauncher
    {
        ResolvedShortcut Resolve(string shortcutPath);
        bool Launch(string shortcutPath, bool runAsAdministrator);
        LaunchResult LaunchDetailed(string shortcutPath, bool runAsAdministrator);
        LaunchResult OpenShortcutLocation(string shortcutPath);
    }
}
