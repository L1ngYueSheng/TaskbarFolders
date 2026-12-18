using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Paths;
using TaskbarFolders.Launcher.Interop;

namespace TaskbarFolders.Launcher
{
    /// <summary>
    /// Creates and synchronizes pinnable Windows .lnk shortcuts for each taskbar folder.
    /// Assigns a unique System.AppUserModel.ID per folder so Windows taskbar treats each folder
    /// as an independent pinnable icon anywhere alongside native apps.
    /// </summary>
    public static class PinnedShortcutService
    {
        public static string CreateOrUpdateFolderShortcut(
            FolderSnapshot folder,
            string executablePath,
            string outputDirectory)
        {
            if (folder == null || string.IsNullOrEmpty(folder.Id) || string.IsNullOrEmpty(folder.FolderName))
            {
                throw new ArgumentException("Folder metadata is invalid.", "folder");
            }
            if (string.IsNullOrEmpty(executablePath) || !File.Exists(executablePath))
            {
                throw new FileNotFoundException("TaskbarFolders executable was not found.", executablePath);
            }

            string targetDir = string.IsNullOrEmpty(outputDirectory)
                ? AppPaths.PinnedShortcutsDirectory
                : Path.GetFullPath(outputDirectory);
            if (!Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            string safeName = SanitizeShortcutFileName(folder.FolderName);
            string lnkPath = Path.Combine(targetDir, safeName + ".lnk");

            string iconFile;
            int iconIndex;
            ResolveShortcutIcon(folder, targetDir, out iconFile, out iconIndex);

            ShellLinkInterop.IShellLinkW link = null;
            IPersistFile pf = null;
            ShellLinkInterop.IPropertyStore propStore = null;
            ShellLinkInterop.PROPVARIANT pv = new ShellLinkInterop.PROPVARIANT();

            try
            {
                link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
                link.SetPath(executablePath);
                link.SetArguments("--open-folder \"" + folder.Id + "\"");
                string exeDir = Path.GetDirectoryName(executablePath);
                if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir))
                {
                    link.SetWorkingDirectory(exeDir);
                }
                link.SetDescription("打开任务栏文件夹：" + folder.FolderName);
                link.SetShowCmd(ShellLinkInterop.SW_SHOWMINNOACTIVE);
                if (!string.IsNullOrEmpty(iconFile))
                {
                    link.SetIconLocation(iconFile, iconIndex);
                }

                propStore = (ShellLinkInterop.IPropertyStore)link;
                string appId = BuildAppUserModelId(folder.Id);
                pv.vt = ShellLinkInterop.VT_LPWSTR;
                pv.pwszVal = Marshal.StringToCoTaskMemUni(appId);
                ShellLinkInterop.PROPERTYKEY key = ShellLinkInterop.PKEY_AppUserModel_ID;
                propStore.SetValue(ref key, ref pv);
                propStore.Commit();

                pf = (IPersistFile)link;
                pf.Save(lnkPath, true);
                return lnkPath;
            }
            finally
            {
                ShellLinkInterop.PropVariantClear(ref pv);
                if (pf != null && Marshal.IsComObject(pf))
                {
                    Marshal.ReleaseComObject(pf);
                }
                if (propStore != null && Marshal.IsComObject(propStore))
                {
                    Marshal.ReleaseComObject(propStore);
                }
                if (link != null && Marshal.IsComObject(link))
                {
                    Marshal.ReleaseComObject(link);
                }
            }
        }

        public static string BuildAppUserModelId(string folderId)
        {
            return "TaskbarFolders.Folder." + (folderId ?? string.Empty);
        }

        public static string ReadAppUserModelId(string lnkPath)
        {
            if (string.IsNullOrEmpty(lnkPath) || !File.Exists(lnkPath))
            {
                return null;
            }

            ShellLinkInterop.IShellLinkW link = null;
            IPersistFile pf = null;
            ShellLinkInterop.IPropertyStore propStore = null;
            ShellLinkInterop.PROPVARIANT pv = new ShellLinkInterop.PROPVARIANT();

            try
            {
                link = (ShellLinkInterop.IShellLinkW)new ShellLinkInterop.ShellLink();
                pf = (IPersistFile)link;
                pf.Load(lnkPath, 0);
                propStore = (ShellLinkInterop.IPropertyStore)link;
                ShellLinkInterop.PROPERTYKEY key = ShellLinkInterop.PKEY_AppUserModel_ID;
                propStore.GetValue(ref key, out pv);
                if (pv.vt == ShellLinkInterop.VT_LPWSTR && pv.pwszVal != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(pv.pwszVal);
                }
                return null;
            }
            finally
            {
                ShellLinkInterop.PropVariantClear(ref pv);
                if (pf != null && Marshal.IsComObject(pf))
                {
                    Marshal.ReleaseComObject(pf);
                }
                if (propStore != null && Marshal.IsComObject(propStore))
                {
                    Marshal.ReleaseComObject(propStore);
                }
                if (link != null && Marshal.IsComObject(link))
                {
                    Marshal.ReleaseComObject(link);
                }
            }
        }

        public static void SyncAllShortcuts(
            IList<FolderSnapshot> folders,
            string executablePath,
            string outputDirectory)
        {
            if (folders == null || string.IsNullOrEmpty(executablePath) || !File.Exists(executablePath))
            {
                return;
            }

            string targetDir = string.IsNullOrEmpty(outputDirectory)
                ? AppPaths.PinnedShortcutsDirectory
                : Path.GetFullPath(outputDirectory);
            if (!Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            HashSet<string> expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < folders.Count; i++)
            {
                FolderSnapshot f = folders[i];
                if (f == null || string.IsNullOrEmpty(f.Id) || string.IsNullOrEmpty(f.FolderName))
                {
                    continue;
                }
                try
                {
                    string path = CreateOrUpdateFolderShortcut(f, executablePath, targetDir);
                    expectedFiles.Add(Path.GetFileName(path));
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Failed to sync pinned shortcut for '" + f.FolderName + "': " + ex.Message);
                }
            }

            try
            {
                string[] existing = Directory.GetFiles(targetDir, "*.lnk", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < existing.Length; i++)
                {
                    string name = Path.GetFileName(existing[i]);
                    if (!expectedFiles.Contains(name))
                    {
                        File.Delete(existing[i]);
                    }
                }
            }
            catch
            {
                // Ignore stale shortcut cleanup failure.
            }
        }

        public static bool OpenAndSelectShortcutInExplorer(string lnkPath)
        {
            if (string.IsNullOrEmpty(lnkPath) || !File.Exists(lnkPath))
            {
                return false;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "/select,\"" + lnkPath + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to open Explorer for pinned shortcut '" + lnkPath + "': " + ex.Message);
                return false;
            }
        }

        private static void ResolveShortcutIcon(
            FolderSnapshot folder,
            string shortcutDir,
            out string iconFile,
            out int iconIndex)
        {
            string defaultShell32 = Path.Combine(Environment.SystemDirectory, "shell32.dll");
            iconFile = defaultShell32;
            iconIndex = 3;

            if (string.IsNullOrEmpty(folder.IconPath) || folder.IconPath.Trim().Length == 0)
            {
                return;
            }

            string raw = folder.IconPath.Trim();
            string parsedFile = raw;
            int parsedIdx = 0;
            int commaIdx = raw.LastIndexOf(',');
            if (commaIdx > 0)
            {
                int idxVal;
                if (int.TryParse(raw.Substring(commaIdx + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idxVal))
                {
                    parsedFile = raw.Substring(0, commaIdx).Trim();
                    parsedIdx = idxVal;
                }
            }
            parsedFile = Environment.ExpandEnvironmentVariables(parsedFile);
            if (!File.Exists(parsedFile))
            {
                return;
            }

            string ext = Path.GetExtension(parsedFile);
            if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
            {
                string cachedIco = TryConvertPngToIcoCache(parsedFile, shortcutDir, folder.Id);
                if (!string.IsNullOrEmpty(cachedIco))
                {
                    iconFile = cachedIco;
                    iconIndex = 0;
                }
                return;
            }

            if (string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                iconFile = parsedFile;
                iconIndex = parsedIdx;
            }
        }

        private static string TryConvertPngToIcoCache(string pngPath, string shortcutDir, string folderId)
        {
            if (string.IsNullOrEmpty(folderId) ||
                !System.Text.RegularExpressions.Regex.IsMatch(folderId, "^[A-Za-z0-9_-]{1,64}$"))
            {
                return null;
            }
            try
            {
                byte[] pngBytes = File.ReadAllBytes(pngPath);
                if (pngBytes.Length < 24 ||
                    pngBytes[0] != 0x89 || pngBytes[1] != 0x50 || pngBytes[2] != 0x4E || pngBytes[3] != 0x47)
                {
                    return null;
                }

                int width = (pngBytes[16] << 24) | (pngBytes[17] << 16) | (pngBytes[18] << 8) | pngBytes[19];
                int height = (pngBytes[20] << 24) | (pngBytes[21] << 16) | (pngBytes[22] << 8) | pngBytes[23];
                if (width <= 0 || height <= 0)
                {
                    return null;
                }

                string iconsDir = Path.Combine(shortcutDir, "Icons");
                if (!Directory.Exists(iconsDir))
                {
                    Directory.CreateDirectory(iconsDir);
                }

                string outIco = Path.Combine(iconsDir, folderId + ".ico");
                string fullIconsDir = Path.GetFullPath(iconsDir).TrimEnd('\\') + "\\";
                if (!Path.GetFullPath(outIco).StartsWith(fullIconsDir, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                using (MemoryStream ms = new MemoryStream(22 + pngBytes.Length))
                {
                    ms.WriteByte(0); ms.WriteByte(0); // Reserved
                    ms.WriteByte(1); ms.WriteByte(0); // Type = Icon
                    ms.WriteByte(1); ms.WriteByte(0); // Count = 1

                    ms.WriteByte(width >= 256 ? (byte)0 : (byte)width);
                    ms.WriteByte(height >= 256 ? (byte)0 : (byte)height);
                    ms.WriteByte(0); // ColorCount
                    ms.WriteByte(0); // Reserved
                    ms.WriteByte(1); ms.WriteByte(0); // Planes = 1
                    ms.WriteByte(32); ms.WriteByte(0); // BitCount = 32

                    byte[] sizeBytes = BitConverter.GetBytes(pngBytes.Length);
                    ms.Write(sizeBytes, 0, 4);
                    byte[] offsetBytes = BitConverter.GetBytes(22);
                    ms.Write(offsetBytes, 0, 4);
                    ms.Write(pngBytes, 0, pngBytes.Length);

                    File.WriteAllBytes(outIco, ms.ToArray());
                }
                return outIco;
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to wrap PNG icon into .ico cache: " + ex.Message);
                return null;
            }
        }

        private static string SanitizeShortcutFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string cleaned = name.Trim();
            for (int i = 0; i < invalid.Length; i++)
            {
                cleaned = cleaned.Replace(invalid[i], '_');
            }
            return cleaned.Length > 0 ? cleaned : "Folder";
        }
    }
}
