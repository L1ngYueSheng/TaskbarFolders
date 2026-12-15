using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Launcher.Models;

namespace TaskbarFolders.Launcher
{
    /// <summary>
    /// Resolves .lnk, .url, and .exe shortcuts and validates target availability.
    /// </summary>
    public static class ShortcutResolver
    {
        private const int MaxPathBuffer = 1024;
        private const int MaxArgsBuffer = 2048;

        public static ResolvedShortcut Resolve(string shortcutPath)
        {
            ResolvedShortcut result = new ResolvedShortcut();
            result.ShortcutPath = shortcutPath ?? string.Empty;
            result.DisplayName = string.IsNullOrEmpty(shortcutPath)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(shortcutPath);
            result.ShowCommand = ShellLinkInterop.SW_SHOWNORMAL;

            if (string.IsNullOrEmpty(shortcutPath) || !File.Exists(shortcutPath))
            {
                result.IsBroken = true;
                result.BrokenReason = "快捷方式文件不存在";
                return result;
            }

            string ext = Path.GetExtension(shortcutPath);
            if (string.Equals(ext, ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                result.Kind = ShortcutKind.Lnk;
                ResolveLnk(shortcutPath, result);
                return result;
            }

            if (string.Equals(ext, ".url", StringComparison.OrdinalIgnoreCase))
            {
                result.Kind = ShortcutKind.Url;
                ResolveUrl(shortcutPath, result);
                return result;
            }

            if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase))
            {
                result.Kind = ShortcutKind.Exe;
                result.TargetPath = shortcutPath;
                result.WorkingDirectory = Path.GetDirectoryName(shortcutPath);
                result.IsBroken = false;
                return result;
            }

            result.Kind = ShortcutKind.Unknown;
            result.IsBroken = true;
            result.BrokenReason = "不支持的快捷方式类型：" + (ext ?? string.Empty);
            return result;
        }

        private static void ResolveLnk(string shortcutPath, ResolvedShortcut result)
        {
            ShellLinkInterop.IShellLinkW link = null;
            IPersistFile persistFile = null;

            try
            {
                link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
                persistFile = (IPersistFile)link;
                persistFile.Load(shortcutPath, 0); // STGM_READ

                StringBuilder pathSb = new StringBuilder(MaxPathBuffer);
                link.GetPath(pathSb, pathSb.Capacity, IntPtr.Zero, ShellLinkInterop.SLGP_RAWPATH);
                string rawTarget = pathSb.ToString().Trim();
                if (rawTarget.Length == 0)
                {
                    pathSb.Length = 0;
                    link.GetPath(pathSb, pathSb.Capacity, IntPtr.Zero, 0);
                    rawTarget = pathSb.ToString().Trim();
                }

                StringBuilder argsSb = new StringBuilder(MaxArgsBuffer);
                link.GetArguments(argsSb, argsSb.Capacity);
                result.Arguments = argsSb.ToString();

                StringBuilder workDirSb = new StringBuilder(MaxPathBuffer);
                link.GetWorkingDirectory(workDirSb, workDirSb.Capacity);
                result.WorkingDirectory = ExpandEnvTrim(workDirSb.ToString());

                StringBuilder iconSb = new StringBuilder(MaxPathBuffer);
                int iconIndex;
                link.GetIconLocation(iconSb, iconSb.Capacity, out iconIndex);
                result.IconLocation = ExpandEnvTrim(iconSb.ToString());
                result.IconIndex = iconIndex;

                int showCmd;
                link.GetShowCmd(out showCmd);
                result.ShowCommand = showCmd > 0 ? showCmd : ShellLinkInterop.SW_SHOWNORMAL;

                string expandedTarget = ExpandEnvTrim(rawTarget);
                result.TargetPath = expandedTarget;

                if (string.IsNullOrEmpty(expandedTarget))
                {
                    IntPtr pidl = IntPtr.Zero;
                    try
                    {
                        link.GetIDList(out pidl);
                        if (pidl != IntPtr.Zero)
                        {
                            result.IsShellObjectShortcut = true;
                            result.IsBroken = false;
                            return;
                        }
                    }
                    finally
                    {
                        if (pidl != IntPtr.Zero)
                        {
                            Marshal.FreeCoTaskMem(pidl);
                        }
                    }

                    result.IsBroken = true;
                    result.BrokenReason = "快捷方式目标路径为空";
                    return;
                }

                if (File.Exists(expandedTarget) || Directory.Exists(expandedTarget))
                {
                    result.IsBroken = false;
                    return;
                }

                // Some 64-bit apps referenced from SysWOW64/ProgramFiles(x86) or PATH may need fallback check.
                result.IsBroken = true;
                result.BrokenReason = "目标路径不存在：" + expandedTarget;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to resolve .lnk '" + shortcutPath + "': " + ex.Message);
                result.IsBroken = true;
                result.BrokenReason = "解析快捷方式失败：" + ex.Message;
            }
            finally
            {
                if (persistFile != null && Marshal.IsComObject(persistFile))
                {
                    Marshal.ReleaseComObject(persistFile);
                }
                if (link != null && Marshal.IsComObject(link))
                {
                    Marshal.ReleaseComObject(link);
                }
            }
        }

        private static void ResolveUrl(string shortcutPath, ResolvedShortcut result)
        {
            try
            {
                string[] lines = File.ReadAllLines(shortcutPath, Encoding.Default);
                bool inInternetShortcut = false;
                string url = null;
                string iconFile = null;
                int iconIndex = 0;

                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i] != null ? lines[i].Trim() : string.Empty;
                    if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                    {
                        inInternetShortcut = string.Equals(line, "[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!inInternetShortcut)
                    {
                        continue;
                    }

                    int eqIdx = line.IndexOf('=');
                    if (eqIdx <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, eqIdx).Trim();
                    string val = line.Substring(eqIdx + 1).Trim();

                    if (string.Equals(key, "URL", StringComparison.OrdinalIgnoreCase))
                    {
                        url = val;
                    }
                    else if (string.Equals(key, "IconFile", StringComparison.OrdinalIgnoreCase))
                    {
                        iconFile = ExpandEnvTrim(val);
                    }
                    else if (string.Equals(key, "IconIndex", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsedIdx;
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedIdx))
                        {
                            iconIndex = parsedIdx;
                        }
                    }
                }

                result.TargetUrl = url;
                result.IconLocation = iconFile;
                result.IconIndex = iconIndex;

                if (string.IsNullOrEmpty(url))
                {
                    result.IsBroken = true;
                    result.BrokenReason = "网页快捷方式缺少 URL 地址";
                    return;
                }

                Uri parsedUri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out parsedUri))
                {
                    result.IsBroken = true;
                    result.BrokenReason = "无效的 URL 地址：" + url;
                    return;
                }

                result.IsBroken = false;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to parse .url '" + shortcutPath + "': " + ex.Message);
                result.IsBroken = true;
                result.BrokenReason = "解析网页快捷方式失败：" + ex.Message;
            }
        }

        private static string ExpandEnvTrim(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            string trimmed = value.Trim();
            if (trimmed.Length == 0)
            {
                return string.Empty;
            }
            return Environment.ExpandEnvironmentVariables(trimmed).Trim();
        }

        /// <summary>
        /// Creates a .lnk shortcut file pointing to targetExePath using COM IShellLinkW.
        /// </summary>
        public static bool CreateShortcutFile(string lnkPath, string targetExePath)
        {
            if (string.IsNullOrEmpty(lnkPath) || string.IsNullOrEmpty(targetExePath) || !File.Exists(targetExePath))
            {
                return false;
            }

            ShellLinkInterop.IShellLinkW link = null;
            IPersistFile pf = null;
            try
            {
                link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
                link.SetPath(targetExePath);
                string workDir = Path.GetDirectoryName(targetExePath);
                if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir))
                {
                    link.SetWorkingDirectory(workDir);
                }
                pf = (IPersistFile)link;
                pf.Save(lnkPath, true);
                return File.Exists(lnkPath);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to create shortcut '" + lnkPath + "' -> '" + targetExePath + "'.", ex);
                return false;
            }
            finally
            {
                if (pf != null && Marshal.IsComObject(pf))
                {
                    Marshal.ReleaseComObject(pf);
                }
                if (link != null && Marshal.IsComObject(link))
                {
                    Marshal.ReleaseComObject(link);
                }
            }
        }
    }
}
