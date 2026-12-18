using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Paths;

namespace TaskbarFolders.Data.Storage
{
    /// <summary>
    /// Reads and atomically persists folders.json configuration.
    /// </summary>
    public sealed class FoldersConfigStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly string _configFilePath;

        public FoldersConfigStore()
            : this(AppPaths.FoldersConfigFilePath)
        {
        }

        public FoldersConfigStore(string configFilePath)
        {
            _configFilePath = string.IsNullOrEmpty(configFilePath)
                ? AppPaths.FoldersConfigFilePath
                : configFilePath;
        }

        public string ConfigFilePath
        {
            get { return _configFilePath; }
        }

        /// <summary>
        /// Loads folders.json safely. Falls back to .bak or default config if corrupted,
        /// preserving a timestamped copy of any corrupted file.
        /// </summary>
        public FoldersConfig Load()
        {
            if (!File.Exists(_configFilePath))
            {
                return new FoldersConfig();
            }

            try
            {
                string json = ReadAllTextWithRetry(_configFilePath);
                if (string.IsNullOrEmpty(json) || json.Trim().Length == 0)
                {
                    throw new InvalidDataException("Configuration file is empty.");
                }
                return ParseAndNormalize(json);
            }
            catch (IOException ex)
            {
                AppLogger.Error("I/O error loading folders.json (keeping original untouched): " + _configFilePath, ex);
                throw;
            }
            catch (UnauthorizedAccessException ex)
            {
                AppLogger.Error("Access denied loading folders.json (keeping original untouched): " + _configFilePath, ex);
                throw;
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to load folders.json: " + _configFilePath, ex);
                BackupCorruptFile();

                string backupPath = _configFilePath + ".bak";
                if (File.Exists(backupPath))
                {
                    try
                    {
                        string bakJson = ReadAllTextWithRetry(backupPath);
                        FoldersConfig recovered = ParseAndNormalize(bakJson);
                        AppLogger.Warn("Recovered configuration from backup file: " + backupPath);
                        return recovered;
                    }
                    catch (Exception bakEx)
                    {
                        AppLogger.Error("Backup configuration file is also unreadable: " + backupPath, bakEx);
                    }
                }

                return new FoldersConfig();
            }
        }

        private static string ReadAllTextWithRetry(string path)
        {
            const int maxAttempts = 3;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader reader = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (IOException)
                {
                    if (attempt >= maxAttempts)
                    {
                        throw;
                    }
                    Thread.Sleep(50);
                }
            }
        }

        /// <summary>
        /// Atomically saves folders.json using a temporary file, Flush(true), and File.Replace/File.Move.
        /// </summary>
        public void SaveAtomic(FoldersConfig config)
        {
            if (config == null)
            {
                throw new ArgumentNullException("config");
            }

            string dir = Path.GetDirectoryName(_configFilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string fileName = Path.GetFileName(_configFilePath);
            string tempPath = Path.Combine(
                dir ?? AppDomain.CurrentDomain.BaseDirectory,
                fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            string backupPath = _configFilePath + ".bak";

            try
            {
                string json = Serialize(config);
                byte[] bytes = Utf8NoBom.GetBytes(json);

                using (FileStream fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }

                if (File.Exists(_configFilePath))
                {
                    File.Replace(tempPath, _configFilePath, backupPath, true);
                }
                else
                {
                    File.Move(tempPath, _configFilePath);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Atomic save failed for " + _configFilePath, ex);
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
                throw;
            }
        }

        private void BackupCorruptFile()
        {
            try
            {
                if (!File.Exists(_configFilePath))
                {
                    return;
                }
                string stamp = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                string corruptPath = _configFilePath + ".corrupt-" + stamp;
                File.Copy(_configFilePath, corruptPath, true);
                AppLogger.Warn("Saved corrupt configuration snapshot to: " + corruptPath);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to save corrupt configuration snapshot: " + ex.Message);
            }
        }

        private static FoldersConfig ParseAndNormalize(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 4 * 1024 * 1024;

            Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(json);
            if (root == null)
            {
                throw new InvalidDataException("Root JSON object is null.");
            }

            FoldersConfig config = new FoldersConfig();

            object versionObj;
            if (TryGetValueIgnoreCase(root, "version", out versionObj))
            {
                int versionVal = ToInt(versionObj, 1);
                config.Version = versionVal > 0 ? versionVal : 1;
            }

            object rootFolderObj;
            if (TryGetValueIgnoreCase(root, "rootFolder", out rootFolderObj))
            {
                string rootFolderStr = rootFolderObj as string;
                config.RootFolder = string.IsNullOrEmpty(rootFolderStr) ? null : rootFolderStr.Trim();
            }

            object excludedObj;
            if (TryGetValueIgnoreCase(root, "excludedFolders", out excludedObj))
            {
                config.ExcludedFolders = ToStringList(excludedObj);
            }

            object settingsObj;
            if (TryGetValueIgnoreCase(root, "settings", out settingsObj))
            {
                IDictionary<string, object> settingsDict = settingsObj as IDictionary<string, object>;
                if (settingsDict != null)
                {
                    config.Settings = ParseSettings(settingsDict);
                }
            }

            object foldersObj;
            if (TryGetValueIgnoreCase(root, "folders", out foldersObj))
            {
                IList rawFolders = foldersObj as IList;
                if (rawFolders != null)
                {
                    HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < rawFolders.Count; i++)
                    {
                        IDictionary<string, object> itemDict = rawFolders[i] as IDictionary<string, object>;
                        if (itemDict == null)
                        {
                            continue;
                        }

                        object nameObj;
                        string folderName = null;
                        if (TryGetValueIgnoreCase(itemDict, "folderName", out nameObj))
                        {
                            folderName = nameObj as string;
                        }
                        if (string.IsNullOrEmpty(folderName) || folderName.Trim().Length == 0)
                        {
                            continue;
                        }
                        folderName = folderName.Trim();
                        if (!seenNames.Add(folderName))
                        {
                            continue;
                        }

                        FolderConfigItem item = new FolderConfigItem();
                        item.FolderName = folderName;

                        object idObj;
                        if (TryGetValueIgnoreCase(itemDict, "id", out idObj))
                        {
                            string idStr = idObj as string;
                            if (!string.IsNullOrEmpty(idStr))
                            {
                                string trimmedId = idStr.Trim();
                                if (Regex.IsMatch(trimmedId, "^[A-Za-z0-9_-]{1,64}$") && seenIds.Add(trimmedId))
                                {
                                    item.Id = trimmedId;
                                }
                                else
                                {
                                    AppLogger.Warn("Replacing invalid or duplicate id for folder '" + folderName + "'.");
                                }
                            }
                        }
                        while (string.IsNullOrEmpty(item.Id) || !seenIds.Contains(item.Id))
                        {
                            if (!string.IsNullOrEmpty(item.Id) &&
                                Regex.IsMatch(item.Id, "^[A-Za-z0-9_-]{1,64}$") &&
                                seenIds.Add(item.Id))
                            {
                                break;
                            }
                            string freshId = Guid.NewGuid().ToString("N");
                            if (seenIds.Add(freshId))
                            {
                                item.Id = freshId;
                                break;
                            }
                        }

                        object iconObj;
                        if (TryGetValueIgnoreCase(itemDict, "iconPath", out iconObj))
                        {
                            string iconStr = iconObj as string;
                            if (!string.IsNullOrEmpty(iconStr) && iconStr.Trim().Length > 0)
                            {
                                string trimmedIcon = iconStr.Trim();
                                if (FolderConfigItem.IsSupportedIconPath(trimmedIcon))
                                {
                                    item.IconPath = trimmedIcon;
                                }
                                else
                                {
                                    AppLogger.Warn("Ignoring unsupported iconPath format for folder '" + folderName + "': " + trimmedIcon);
                                    item.IconPath = null;
                                }
                            }
                            else
                            {
                                item.IconPath = null;
                            }
                        }
                        else
                        {
                            item.IconPath = null;
                        }

                        object orderObj;
                        if (TryGetValueIgnoreCase(itemDict, "order", out orderObj))
                        {
                            item.Order = ToInt(orderObj, i);
                        }
                        else
                        {
                            item.Order = i;
                        }

                        object itemsOrderObj;
                        if (TryGetValueIgnoreCase(itemDict, "itemsOrder", out itemsOrderObj))
                        {
                            item.ItemsOrder = ToStringList(itemsOrderObj);
                        }

                        config.Folders.Add(item);
                    }
                }
            }

            return config;
        }

        private static string Serialize(FoldersConfig config)
        {
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["version"] = config.Version > 0 ? config.Version : 1;

            if (!string.IsNullOrEmpty(config.RootFolder))
            {
                root["rootFolder"] = config.RootFolder;
            }

            List<object> foldersList = new List<object>();
            if (config.Folders != null)
            {
                for (int i = 0; i < config.Folders.Count; i++)
                {
                    FolderConfigItem f = config.Folders[i];
                    if (f == null || string.IsNullOrEmpty(f.FolderName))
                    {
                        continue;
                    }

                    Dictionary<string, object> item = new Dictionary<string, object>();
                    item["id"] = string.IsNullOrEmpty(f.Id) ? Guid.NewGuid().ToString("D") : f.Id;
                    item["folderName"] = f.FolderName;
                    item["iconPath"] = string.IsNullOrEmpty(f.IconPath) ? null : f.IconPath;
                    item["order"] = f.Order;
                    item["itemsOrder"] = f.ItemsOrder ?? new List<string>();
                    foldersList.Add(item);
                }
            }
            root["folders"] = foldersList;

            if (config.ExcludedFolders != null && config.ExcludedFolders.Count > 0)
            {
                root["excludedFolders"] = config.ExcludedFolders;
            }

            if (config.Settings != null)
            {
                AppSettings s = config.Settings.Clone();
                Dictionary<string, object> settingsDict = new Dictionary<string, object>();
                settingsDict["themeMode"] = s.ThemeMode.ToString();
                settingsDict["buttonBarMode"] = s.ButtonBarMode.ToString();
                settingsDict["enableAcrylic"] = s.EnableAcrylic;
                settingsDict["enableAnimation"] = s.EnableAnimation;
                settingsDict["panelMaxHeight"] = (int)Math.Round(s.PanelMaxHeight);
                settingsDict["enableGlobalHotkey"] = s.EnableGlobalHotkey;
                settingsDict["hotkeyModifiers"] = (int)s.HotkeyModifiers;
                settingsDict["hotkeyVirtualKey"] = (int)s.HotkeyVirtualKey;
                root["settings"] = settingsDict;
            }

            SimpleJsonWriter writer = new SimpleJsonWriter();
            return writer.Serialize(root);
        }

        private static AppSettings ParseSettings(IDictionary<string, object> dict)
        {
            AppSettings s = new AppSettings();

            object themeObj;
            if (TryGetValueIgnoreCase(dict, "themeMode", out themeObj))
            {
                string modeStr = themeObj as string;
                if (!string.IsNullOrEmpty(modeStr))
                {
                    ThemeMode parsed;
                    if (Enum.TryParse<ThemeMode>(modeStr.Trim(), true, out parsed))
                    {
                        s.ThemeMode = parsed;
                    }
                }
                else
                {
                    int modeInt = ToInt(themeObj, 0);
                    if (Enum.IsDefined(typeof(ThemeMode), modeInt))
                    {
                        s.ThemeMode = (ThemeMode)modeInt;
                    }
                }
            }

            object barModeObj;
            if (TryGetValueIgnoreCase(dict, "buttonBarMode", out barModeObj))
            {
                string barStr = barModeObj as string;
                if (!string.IsNullOrEmpty(barStr))
                {
                    string trimmedBar = barStr.Trim();
                    if (string.Equals(trimmedBar, "EmbeddedInTaskbar", StringComparison.OrdinalIgnoreCase))
                    {
                        s.ButtonBarMode = ButtonBarMode.Hidden;
                    }
                    else
                    {
                        ButtonBarMode parsedBar;
                        if (Enum.TryParse<ButtonBarMode>(trimmedBar, true, out parsedBar))
                        {
                            s.ButtonBarMode = parsedBar;
                        }
                    }
                }
                else
                {
                    int barInt = ToInt(barModeObj, 0);
                    if (barInt == 1)
                    {
                        s.ButtonBarMode = ButtonBarMode.FloatingAboveTaskbar;
                    }
                    else
                    {
                        s.ButtonBarMode = ButtonBarMode.Hidden;
                    }
                }
            }

            object acrylicObj;
            if (TryGetValueIgnoreCase(dict, "enableAcrylic", out acrylicObj) && acrylicObj is bool)
            {
                s.EnableAcrylic = (bool)acrylicObj;
            }

            object animObj;
            if (TryGetValueIgnoreCase(dict, "enableAnimation", out animObj) && animObj is bool)
            {
                s.EnableAnimation = (bool)animObj;
            }

            object heightObj;
            if (TryGetValueIgnoreCase(dict, "panelMaxHeight", out heightObj))
            {
                s.PanelMaxHeight = ToInt(heightObj, (int)AppSettings.DefaultPanelMaxHeight);
            }

            object hotkeyEnabledObj;
            if (TryGetValueIgnoreCase(dict, "enableGlobalHotkey", out hotkeyEnabledObj) && hotkeyEnabledObj is bool)
            {
                s.EnableGlobalHotkey = (bool)hotkeyEnabledObj;
            }

            object hotkeyModsObj;
            if (TryGetValueIgnoreCase(dict, "hotkeyModifiers", out hotkeyModsObj))
            {
                int modsVal = ToInt(hotkeyModsObj, (int)AppSettings.DefaultHotkeyModifiers);
                s.HotkeyModifiers = modsVal >= 0 ? (uint)modsVal : AppSettings.DefaultHotkeyModifiers;
            }

            object hotkeyVkObj;
            if (TryGetValueIgnoreCase(dict, "hotkeyVirtualKey", out hotkeyVkObj))
            {
                int vkVal = ToInt(hotkeyVkObj, (int)AppSettings.DefaultHotkeyVirtualKey);
                s.HotkeyVirtualKey = vkVal > 0 ? (uint)vkVal : AppSettings.DefaultHotkeyVirtualKey;
            }

            s.Normalize();
            return s;
        }

        private static bool TryGetValueIgnoreCase(IDictionary<string, object> dict, string key, out object value)
        {
            if (dict.TryGetValue(key, out value))
            {
                return true;
            }
            foreach (KeyValuePair<string, object> kvp in dict)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    value = kvp.Value;
                    return true;
                }
            }
            value = null;
            return false;
        }

        private static int ToInt(object value, int fallback)
        {
            if (value == null)
            {
                return fallback;
            }
            if (value is int)
            {
                return (int)value;
            }
            if (value is long)
            {
                return (int)(long)value;
            }
            if (value is double)
            {
                return (int)(double)value;
            }
            int parsed;
            if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out parsed))
            {
                return parsed;
            }
            return fallback;
        }

        private static List<string> ToStringList(object raw)
        {
            List<string> result = new List<string>();
            IList list = raw as IList;
            if (list == null)
            {
                return result;
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                string s = list[i] as string;
                if (!string.IsNullOrEmpty(s))
                {
                    string trimmed = s.Trim();
                    if (trimmed.Length > 0 && seen.Add(trimmed))
                    {
                        result.Add(trimmed);
                    }
                }
            }
            return result;
        }
    }
}
