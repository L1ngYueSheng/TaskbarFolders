using System;
using System.Diagnostics;
using System.IO;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Launcher.Models;

namespace TaskbarFolders.Launcher
{
    /// <summary>
    /// Baseline TF-04 shortcut launcher kept compatible with IShortcutLauncher.
    /// </summary>
    public sealed class BasicShortcutLauncher : IShortcutLauncher
    {
        public ResolvedShortcut Resolve(string shortcutPath)
        {
            return ShortcutResolver.Resolve(shortcutPath);
        }

        public bool Launch(string shortcutPath, bool runAsAdministrator)
        {
            return LaunchDetailed(shortcutPath, runAsAdministrator).Success;
        }

        public LaunchResult LaunchDetailed(string shortcutPath, bool runAsAdministrator)
        {
            if (string.IsNullOrEmpty(shortcutPath) || !File.Exists(shortcutPath))
            {
                AppLogger.Warn("BasicShortcutLauncher: target shortcut file does not exist: " + (shortcutPath ?? string.Empty));
                return LaunchResult.Fail("快捷方式文件不存在。");
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(shortcutPath);
                psi.UseShellExecute = true;
                if (runAsAdministrator)
                {
                    psi.Verb = "runas";
                }
                Process.Start(psi);
                AppLogger.Info("Launched shortcut: " + shortcutPath);
                return LaunchResult.Ok();
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to launch shortcut: " + shortcutPath, ex);
                return LaunchResult.Fail(ex.Message);
            }
        }

        public LaunchResult OpenShortcutLocation(string shortcutPath)
        {
            if (string.IsNullOrEmpty(shortcutPath) || !File.Exists(shortcutPath))
            {
                return LaunchResult.Fail("快捷方式文件不存在。");
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", ShellShortcutLauncher.BuildSelectArguments(shortcutPath));
                psi.UseShellExecute = true;
                Process.Start(psi);
                return LaunchResult.Ok();
            }
            catch (Exception ex)
            {
                return LaunchResult.Fail(ex.Message);
            }
        }
    }
}
