using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Win32;
using TaskbarFolders.Data.Diagnostics;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Manages current-user Windows autostart registration under HKCU\...\Run.
    /// Never writes machine-wide (HKLM) registry keys or requires administrator privileges.
    /// </summary>
    public sealed class StartupRegistrationService
    {
        public const string DefaultRunSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string DefaultValueName = "TaskbarFolders";

        private readonly string _subKeyPath;
        private readonly string _valueName;
        private readonly string _executablePath;

        public StartupRegistrationService()
            : this(DefaultRunSubKeyPath, DefaultValueName, ResolveDefaultExecutablePath())
        {
        }

        public StartupRegistrationService(string subKeyPath, string valueName, string executablePath)
        {
            _subKeyPath = string.IsNullOrEmpty(subKeyPath) || subKeyPath.Trim().Length == 0
                ? DefaultRunSubKeyPath
                : subKeyPath.Trim();
            _valueName = string.IsNullOrEmpty(valueName) || valueName.Trim().Length == 0
                ? DefaultValueName
                : valueName.Trim();
            _executablePath = string.IsNullOrEmpty(executablePath)
                ? ResolveDefaultExecutablePath()
                : executablePath.Trim();
        }

        public string SubKeyPath
        {
            get { return _subKeyPath; }
        }

        public string ValueName
        {
            get { return _valueName; }
        }

        public string ExecutablePath
        {
            get { return _executablePath; }
        }

        public string GetRegisteredCommand()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(_subKeyPath, false))
                {
                    if (key == null)
                    {
                        return null;
                    }
                    object val = key.GetValue(_valueName);
                    return val as string;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to read HKCU autostart key: " + ex.Message);
                return null;
            }
        }

        public bool IsEnabled()
        {
            string cmd = GetRegisteredCommand();
            return !string.IsNullOrEmpty(cmd) && cmd.Trim().Length > 0;
        }

        public void SetEnabled(bool enabled)
        {
            if (enabled)
            {
                if (string.IsNullOrEmpty(_executablePath) || _executablePath.Trim().Length == 0)
                {
                    throw new InvalidOperationException("无法确定程序可执行文件路径，无法设置开机自启。");
                }

                string fullPath = Path.GetFullPath(_executablePath);
                string quotedCommand = "\"" + fullPath + "\"";

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(_subKeyPath))
                {
                    if (key == null)
                    {
                        throw new InvalidOperationException("无法打开当前用户启动项注册表键。");
                    }
                    key.SetValue(_valueName, quotedCommand, RegistryValueKind.String);
                }

                AppLogger.Info("Enabled current-user autostart: HKCU\\" + _subKeyPath + "\\" + _valueName + " = " + quotedCommand);
            }
            else
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(_subKeyPath, true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(_valueName, false);
                    }
                }

                AppLogger.Info("Disabled current-user autostart: HKCU\\" + _subKeyPath + "\\" + _valueName);
            }
        }

        private static string ResolveDefaultExecutablePath()
        {
            try
            {
                Process proc = Process.GetCurrentProcess();
                if (proc != null && proc.MainModule != null && !string.IsNullOrEmpty(proc.MainModule.FileName))
                {
                    return proc.MainModule.FileName;
                }
            }
            catch
            {
                // Fallback to entry/executing assembly below.
            }

            Assembly asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return asm != null ? asm.Location : string.Empty;
        }
    }
}
