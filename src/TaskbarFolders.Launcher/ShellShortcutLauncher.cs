using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Launcher.Models;

namespace TaskbarFolders.Launcher
{
    /// <summary>
    /// Parameters passed to Win32 ShellExecuteEx.
    /// </summary>
    public sealed class ShellExecuteRequest
    {
        public string Verb { get; set; }
        public string File { get; set; }
        public string Parameters { get; set; }
        public string WorkingDirectory { get; set; }
        public int ShowCommand { get; set; }
    }

    /// <summary>
    /// Full TF-05 launcher resolving .lnk/.url/.exe and launching via Win32 ShellExecuteEx.
    /// </summary>
    public sealed class ShellShortcutLauncher : IShortcutLauncher
    {
        private readonly Func<ShellExecuteRequest, LaunchResult> _executor;

        public ShellShortcutLauncher()
            : this(null)
        {
        }

        public ShellShortcutLauncher(Func<ShellExecuteRequest, LaunchResult> customExecutor)
        {
            _executor = customExecutor ?? ExecuteViaWin32;
        }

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
            ResolvedShortcut resolved = ShortcutResolver.Resolve(shortcutPath);
            if (resolved.IsBroken)
            {
                AppLogger.Warn("Cannot launch broken shortcut '" + (shortcutPath ?? string.Empty) + "': " + resolved.BrokenReason);
                return LaunchResult.Fail(resolved.BrokenReason);
            }

            ShellExecuteRequest req = new ShellExecuteRequest();
            req.ShowCommand = resolved.ShowCommand > 0 ? resolved.ShowCommand : ShellLinkInterop.SW_SHOWNORMAL;

            switch (resolved.Kind)
            {
                case ShortcutKind.Lnk:
                    if (resolved.IsShellObjectShortcut)
                    {
                        req.File = resolved.ShortcutPath;
                        req.Verb = runAsAdministrator ? "runas" : "open";
                    }
                    else
                    {
                        req.File = resolved.TargetPath;
                        req.Parameters = string.IsNullOrEmpty(resolved.Arguments) ? null : resolved.Arguments;
                        req.WorkingDirectory = ResolveValidWorkingDirectory(resolved.WorkingDirectory, resolved.TargetPath);
                        req.Verb = runAsAdministrator ? "runas" : "open";
                    }
                    break;

                case ShortcutKind.Url:
                    req.File = resolved.TargetUrl;
                    req.Verb = "open";
                    req.ShowCommand = ShellLinkInterop.SW_SHOWNORMAL;
                    break;

                case ShortcutKind.Exe:
                    req.File = resolved.TargetPath;
                    req.WorkingDirectory = ResolveValidWorkingDirectory(resolved.WorkingDirectory, resolved.TargetPath);
                    req.Verb = runAsAdministrator ? "runas" : "open";
                    break;

                default:
                    return LaunchResult.Fail("不支持的快捷方式类型。");
            }

            LaunchResult execResult = _executor(req);
            if (execResult.Success)
            {
                AppLogger.Info(string.Format(
                    "Launched {0} '{1}' -> '{2}' (Admin={3}).",
                    resolved.Kind,
                    resolved.DisplayName,
                    req.File,
                    runAsAdministrator));
            }
            else if (!execResult.UserCancelled)
            {
                AppLogger.Warn(string.Format(
                    "Launch failed for '{0}': {1}",
                    shortcutPath,
                    execResult.ErrorMessage));
            }
            return execResult;
        }

        public LaunchResult OpenShortcutLocation(string shortcutPath)
        {
            if (string.IsNullOrEmpty(shortcutPath) || !File.Exists(shortcutPath))
            {
                return LaunchResult.Fail("快捷方式文件不存在：" + (shortcutPath ?? string.Empty));
            }

            ShellExecuteRequest req = new ShellExecuteRequest();
            req.Verb = "open";
            req.File = "explorer.exe";
            req.Parameters = BuildSelectArguments(shortcutPath);
            req.ShowCommand = ShellLinkInterop.SW_SHOWNORMAL;

            LaunchResult result = _executor(req);
            if (result.Success)
            {
                AppLogger.Info("Opened shortcut location in Explorer: " + shortcutPath);
            }
            return result;
        }

        public static string BuildSelectArguments(string shortcutPath)
        {
            string fullPath = Path.GetFullPath(shortcutPath);
            return "/select,\"" + fullPath + "\"";
        }

        private static string ResolveValidWorkingDirectory(string configuredDir, string targetPath)
        {
            if (!string.IsNullOrEmpty(configuredDir) && Directory.Exists(configuredDir))
            {
                return configuredDir;
            }
            if (!string.IsNullOrEmpty(targetPath))
            {
                string parent = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    return parent;
                }
            }
            return null;
        }

        private static LaunchResult ExecuteViaWin32(ShellExecuteRequest req)
        {
            try
            {
                ShellLinkInterop.SHELLEXECUTEINFO sei = new ShellLinkInterop.SHELLEXECUTEINFO();
                sei.cbSize = Marshal.SizeOf(typeof(ShellLinkInterop.SHELLEXECUTEINFO));
                sei.fMask = ShellLinkInterop.SEE_MASK_UNICODE | ShellLinkInterop.SEE_MASK_FLAG_NO_UI;
                sei.hwnd = IntPtr.Zero;
                sei.lpVerb = string.IsNullOrEmpty(req.Verb) ? "open" : req.Verb;
                sei.lpFile = req.File;
                sei.lpParameters = string.IsNullOrEmpty(req.Parameters) ? null : req.Parameters;
                sei.lpDirectory = string.IsNullOrEmpty(req.WorkingDirectory) ? null : req.WorkingDirectory;
                sei.nShow = req.ShowCommand > 0 ? req.ShowCommand : ShellLinkInterop.SW_SHOWNORMAL;

                if (ShellLinkInterop.ShellExecuteEx(ref sei))
                {
                    return LaunchResult.Ok();
                }

                int err = Marshal.GetLastWin32Error();
                if (err == ShellLinkInterop.ERROR_CANCELLED)
                {
                    return LaunchResult.Cancelled();
                }

                string winMessage = new Win32Exception(err).Message;
                return LaunchResult.Fail(string.Format("启动失败（错误码 {0}）：{1}", err, winMessage));
            }
            catch (Exception ex)
            {
                return LaunchResult.Fail("启动异常：" + ex.Message);
            }
        }
    }
}
