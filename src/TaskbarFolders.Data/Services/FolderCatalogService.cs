using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;
using TaskbarFolders.Data.Paths;
using TaskbarFolders.Data.Storage;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Manages the folder catalog model, reconciles first-level folders with folders.json,
    /// and watches the root directory for real-time filesystem changes.
    /// </summary>
    public sealed class FolderCatalogService : IDisposable
    {
        private const int DebounceDelayMs = 150;
        private const int MaxSubFolderDepth = 8;

        private readonly object _syncLock = new object();
        private readonly FoldersConfigStore _store;
        private readonly string _defaultRootFolder;

        private FoldersConfig _config;
        private string _rootFolder;
        private string _normalizedRootPrefix;
        private List<FolderSnapshot> _snapshots = new List<FolderSnapshot>();
        private string _lastFingerprint = string.Empty;
        private bool _configDirty;
        private bool _initialized;
        private bool _disposed;

        private FileSystemWatcher _watcher;
        private Timer _debounceTimer;
        private string _pendingReason = "FileSystemChange";

        public event EventHandler<CatalogChangedEventArgs> CatalogChanged;
        public event EventHandler<AppSettings> SettingsChanged;

        public FolderCatalogService()
            : this(AppPaths.FoldersConfigFilePath, AppPaths.DefaultRootFolder)
        {
        }

        public FolderCatalogService(string configFilePath, string overrideDefaultRootFolder)
        {
            _store = new FoldersConfigStore(configFilePath);
            _defaultRootFolder = string.IsNullOrEmpty(overrideDefaultRootFolder)
                ? AppPaths.DefaultRootFolder
                : Path.GetFullPath(overrideDefaultRootFolder);
            _config = new FoldersConfig();
            _rootFolder = _defaultRootFolder;
            _normalizedRootPrefix = EnsureTrailingSeparator(_rootFolder);
        }

        public string RootFolder
        {
            get
            {
                lock (_syncLock)
                {
                    return _rootFolder;
                }
            }
        }

        public string ConfigFilePath
        {
            get { return _store.ConfigFilePath; }
        }

        /// <summary>
        /// Loads folders.json, creates the root folder if missing, reconciles disk state,
        /// persists initial configuration if needed, and starts file system watching.
        /// </summary>
        public void Initialize()
        {
            IList<FolderSnapshot> initialSnapshots;
            FileSystemWatcher oldWatcher = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                _config = _store.Load();
                _rootFolder = ResolveRootFolder(_config.RootFolder);
                _normalizedRootPrefix = EnsureTrailingSeparator(_rootFolder);

                if (!Directory.Exists(_rootFolder))
                {
                    Directory.CreateDirectory(_rootFolder);
                    AppLogger.Info("Created taskbar folders root directory: " + _rootFolder);
                }

                bool configExisted = File.Exists(_store.ConfigFilePath);
                bool reconcileChanged = ReconcileLocked();
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);

                if (!configExisted || reconcileChanged || _configDirty)
                {
                    TrySaveLocked();
                }

                oldWatcher = DetachWatcherLocked();
                StartWatcherLocked();
                _initialized = true;
                initialSnapshots = CloneSnapshots(_snapshots);
            }
            DisposeWatcherInstance(oldWatcher);

            AppLogger.Info(string.Format(
                "FolderCatalogService initialized. Root={0}, Folders={1}",
                _rootFolder,
                initialSnapshots.Count));
        }

        /// <summary>
        /// Returns a thread-safe snapshot copy of the ordered folder list.
        /// </summary>
        public IList<FolderSnapshot> GetFolders()
        {
            lock (_syncLock)
            {
                return CloneSnapshots(_snapshots);
            }
        }

        /// <summary>
        /// Returns a thread-safe clone of the persisted appearance settings.
        /// </summary>
        public AppSettings GetSettings()
        {
            lock (_syncLock)
            {
                if (_config == null || _config.Settings == null)
                {
                    return new AppSettings();
                }
                return _config.Settings.Clone();
            }
        }

        /// <summary>
        /// Updates appearance settings, saves folders.json atomically, and notifies subscribers.
        /// </summary>
        public void UpdateSettings(AppSettings nextSettings)
        {
            AppSettings normalized = nextSettings != null ? nextSettings.Clone() : new AppSettings();
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }
                if (_config == null)
                {
                    _config = new FoldersConfig();
                }
                _config.Settings = normalized;
                _configDirty = true;
                TrySaveLocked();
            }

            EventHandler<AppSettings> handler = SettingsChanged;
            if (handler != null)
            {
                handler(this, normalized.Clone());
            }
        }

        /// <summary>
        /// Synchronously reconciles disk state with configuration and raises CatalogChanged if changed.
        /// </summary>
        public void RefreshNow(string reason)
        {
            IList<FolderSnapshot> changedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (!Directory.Exists(_rootFolder))
                {
                    Directory.CreateDirectory(_rootFolder);
                }
                if (_initialized && _watcher == null)
                {
                    StartWatcherLocked();
                }

                bool reconcileChanged = ReconcileLocked();
                List<FolderSnapshot> nextSnapshots = BuildSnapshotsLocked();
                string nextFingerprint = ComputeFingerprint(nextSnapshots);

                if (reconcileChanged || _configDirty)
                {
                    TrySaveLocked();
                }

                if (!string.Equals(_lastFingerprint, nextFingerprint, StringComparison.Ordinal))
                {
                    _snapshots = nextSnapshots;
                    _lastFingerprint = nextFingerprint;
                    changedSnapshots = CloneSnapshots(_snapshots);
                }
            }

            if (changedSnapshots != null)
            {
                RaiseCatalogChanged(changedSnapshots, reason ?? "Refresh");
            }
        }

        /// <summary>
        /// Changes the root folder path, restarts watching, and rescans immediately.
        /// Existing folders in the previous root are not moved automatically.
        /// </summary>
        public void SetRootFolder(string newRootPath)
        {
            if (string.IsNullOrEmpty(newRootPath) || newRootPath.Trim().Length == 0)
            {
                throw new ArgumentException("根目录路径不能为空。", "newRootPath");
            }

            string normalized = Path.GetFullPath(newRootPath.Trim());
            if (File.Exists(normalized))
            {
                throw new ArgumentException("所选路径是一个文件而非文件夹：" + normalized, "newRootPath");
            }

            IList<FolderSnapshot> updatedSnapshots;
            FileSystemWatcher oldWatcher = null;

            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                bool rootChanged = !string.Equals(normalized, _rootFolder, StringComparison.OrdinalIgnoreCase);

                if (!Directory.Exists(normalized))
                {
                    Directory.CreateDirectory(normalized);
                }

                _rootFolder = normalized;
                _normalizedRootPrefix = EnsureTrailingSeparator(_rootFolder);
                if (_config == null)
                {
                    _config = new FoldersConfig();
                }
                _config.RootFolder = string.Equals(normalized, _defaultRootFolder, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : normalized;
                if (rootChanged && _config.ExcludedFolders != null && _config.ExcludedFolders.Count > 0)
                {
                    _config.ExcludedFolders.Clear();
                }
                _configDirty = true;

                ReconcileLocked();
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                oldWatcher = DetachWatcherLocked();
                StartWatcherLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }
            DisposeWatcherInstance(oldWatcher);

            AppLogger.Info("Root folder changed to: " + normalized);
            RaiseCatalogChanged(updatedSnapshots, "RootFolderChanged");
        }

        /// <summary>
        /// Reloads folders.json from disk and reconciles with the filesystem.
        /// </summary>
        public void ReloadFromDisk()
        {
            IList<FolderSnapshot> changedSnapshots = null;
            FileSystemWatcher oldWatcher = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                _config = _store.Load();
                string nextRoot = ResolveRootFolder(_config.RootFolder);
                bool rootChanged = !string.Equals(nextRoot, _rootFolder, StringComparison.OrdinalIgnoreCase);

                _rootFolder = nextRoot;
                _normalizedRootPrefix = EnsureTrailingSeparator(_rootFolder);
                if (!Directory.Exists(_rootFolder))
                {
                    Directory.CreateDirectory(_rootFolder);
                }
                if (_initialized && _watcher == null)
                {
                    StartWatcherLocked();
                }

                if (rootChanged)
                {
                    oldWatcher = DetachWatcherLocked();
                    StartWatcherLocked();
                }

                bool reconcileChanged = ReconcileLocked();
                List<FolderSnapshot> nextSnapshots = BuildSnapshotsLocked();
                string nextFingerprint = ComputeFingerprint(nextSnapshots);

                if (reconcileChanged || _configDirty)
                {
                    TrySaveLocked();
                }

                if (!string.Equals(_lastFingerprint, nextFingerprint, StringComparison.Ordinal) || rootChanged)
                {
                    _snapshots = nextSnapshots;
                    _lastFingerprint = nextFingerprint;
                    changedSnapshots = CloneSnapshots(_snapshots);
                }
            }
            DisposeWatcherInstance(oldWatcher);

            if (changedSnapshots != null)
            {
                RaiseCatalogChanged(changedSnapshots, "ReloadFromDisk");
            }
        }

        /// <summary>
        /// Updates the custom icon path for a folder by Id and persists atomically.
        /// </summary>
        public bool UpdateFolderIcon(string folderId, string iconPath)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return false;
            }
            if (!FolderConfigItem.IsSupportedIconPath(iconPath))
            {
                throw new ArgumentException("Unsupported icon format. Supported: .ico, .png, .exe, .dll", "iconPath");
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                string normalizedIcon = string.IsNullOrEmpty(iconPath) || iconPath.Trim().Length == 0
                    ? null
                    : iconPath.Trim();

                target.IconPath = normalizedIcon;
                _configDirty = true;
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "FolderIconUpdated");
            return true;
        }

        /// <summary>
        /// Reorders taskbar folders according to the specified list of folder Ids.
        /// </summary>
        public void ReorderFolders(IList<string> orderedIds)
        {
            if (orderedIds == null)
            {
                return;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                Dictionary<string, int> rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < orderedIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(orderedIds[i]) && !rank.ContainsKey(orderedIds[i]))
                    {
                        rank[orderedIds[i]] = rank.Count;
                    }
                }

                _config.Folders.Sort(delegate(FolderConfigItem a, FolderConfigItem b)
                {
                    int ra;
                    int rb;
                    bool ha = rank.TryGetValue(a.Id ?? string.Empty, out ra);
                    bool hb = rank.TryGetValue(b.Id ?? string.Empty, out rb);
                    if (ha && hb)
                    {
                        return ra.CompareTo(rb);
                    }
                    if (ha)
                    {
                        return -1;
                    }
                    if (hb)
                    {
                        return 1;
                    }
                    int orderCmp = a.Order.CompareTo(b.Order);
                    if (orderCmp != 0)
                    {
                        return orderCmp;
                    }
                    return string.Compare(a.FolderName, b.FolderName, StringComparison.OrdinalIgnoreCase);
                });

                for (int i = 0; i < _config.Folders.Count; i++)
                {
                    _config.Folders[i].Order = i;
                }

                _configDirty = true;
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "FoldersReordered");
        }

        /// <summary>
        /// Updates the custom item order for a specific folder by Id and persists atomically.
        /// </summary>
        public bool UpdateItemsOrder(string folderId, IList<string> orderedFileNames)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                List<string> nextOrder = new List<string>();
                if (orderedFileNames != null)
                {
                    HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < orderedFileNames.Count; i++)
                    {
                        string name = orderedFileNames[i];
                        if (!string.IsNullOrEmpty(name) && seen.Add(name))
                        {
                            nextOrder.Add(name);
                        }
                    }
                }

                target.ItemsOrder = nextOrder;
                _configDirty = true;
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "ItemsOrderUpdated");
            return true;
        }

        /// <summary>
        /// Removes a folder from taskbar configuration without deleting the directory on disk.
        /// </summary>
        public bool ExcludeFolder(string folderId)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                _config.Folders.Remove(target);
                if (!ContainsIgnoreCase(_config.ExcludedFolders, target.FolderName))
                {
                    _config.ExcludedFolders.Add(target.FolderName);
                }

                for (int i = 0; i < _config.Folders.Count; i++)
                {
                    _config.Folders[i].Order = i;
                }

                _configDirty = true;
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "FolderExcluded");
            return true;
        }

        /// <summary>
        /// Removes a folder name from ExcludedFolders (used when the user explicitly creates a folder with that name).
        /// </summary>
        public void UnexcludeFolderName(string folderName)
        {
            if (string.IsNullOrEmpty(folderName))
            {
                return;
            }

            lock (_syncLock)
            {
                if (_disposed || _config.ExcludedFolders == null)
                {
                    return;
                }

                bool removed = false;
                for (int i = _config.ExcludedFolders.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_config.ExcludedFolders[i], folderName, StringComparison.OrdinalIgnoreCase))
                    {
                        _config.ExcludedFolders.RemoveAt(i);
                        removed = true;
                    }
                }

                if (removed)
                {
                    _configDirty = true;
                    TrySaveLocked();
                }
            }
        }

        /// <summary>
        /// Synchronously updates a folder's configured FolderName while preserving Id, IconPath, Order, and ItemsOrder.
        /// </summary>
        public bool RenameFolderEntry(string folderId, string newFolderName)
        {
            if (string.IsNullOrEmpty(folderId) || string.IsNullOrEmpty(newFolderName))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                target.FolderName = newFolderName;
                _configDirty = true;
                ReconcileLocked();
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "FolderRenamed");
            return true;
        }

        /// <summary>
        /// Removes a folder entry from configuration without adding it to ExcludedFolders (used after disk deletion).
        /// </summary>
        public bool RemoveFolderEntry(string folderId)
        {
            if (string.IsNullOrEmpty(folderId))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                _config.Folders.Remove(target);
                for (int i = 0; i < _config.Folders.Count; i++)
                {
                    _config.Folders[i].Order = i;
                }

                _configDirty = true;
                ReconcileLocked();
                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                TrySaveLocked();
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "FolderDeleted");
            return true;
        }

        /// <summary>
        /// Synchronously updates an item entry in ItemsOrder after renaming a shortcut file,
        /// preserving its grid position.
        /// </summary>
        public bool RenameItemOrderEntry(string folderId, string oldFileName, string newFileName)
        {
            if (string.IsNullOrEmpty(folderId) || string.IsNullOrEmpty(oldFileName) || string.IsNullOrEmpty(newFileName))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                if (target.ItemsOrder != null)
                {
                    for (int i = 0; i < target.ItemsOrder.Count; i++)
                    {
                        if (string.Equals(target.ItemsOrder[i], oldFileName, StringComparison.OrdinalIgnoreCase))
                        {
                            target.ItemsOrder[i] = newFileName;
                            _configDirty = true;
                            break;
                        }
                    }
                }

                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                if (_configDirty)
                {
                    TrySaveLocked();
                }
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "ItemRenamed");
            return true;
        }

        /// <summary>
        /// Synchronously removes a deleted item entry from ItemsOrder and refreshes snapshots.
        /// </summary>
        public bool RemoveItemOrderEntry(string folderId, string fileName)
        {
            if (string.IsNullOrEmpty(folderId) || string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            IList<FolderSnapshot> updatedSnapshots = null;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return false;
                }

                FolderConfigItem target = FindConfigItemByIdLocked(folderId);
                if (target == null)
                {
                    return false;
                }

                if (target.ItemsOrder != null)
                {
                    for (int i = target.ItemsOrder.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(target.ItemsOrder[i], fileName, StringComparison.OrdinalIgnoreCase))
                        {
                            target.ItemsOrder.RemoveAt(i);
                            _configDirty = true;
                        }
                    }
                }

                _snapshots = BuildSnapshotsLocked();
                _lastFingerprint = ComputeFingerprint(_snapshots);
                if (_configDirty)
                {
                    TrySaveLocked();
                }
                updatedSnapshots = CloneSnapshots(_snapshots);
            }

            RaiseCatalogChanged(updatedSnapshots, "ItemRemoved");
            return true;
        }

        private string ResolveRootFolder(string configuredRoot)
        {
            if (string.IsNullOrEmpty(configuredRoot) || configuredRoot.Trim().Length == 0)
            {
                return _defaultRootFolder;
            }
            try
            {
                return Path.GetFullPath(configuredRoot.Trim());
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Invalid configured rootFolder '" + configuredRoot + "'; falling back to default. " + ex.Message);
                return _defaultRootFolder;
            }
        }

        private bool ReconcileLocked()
        {
            bool changed = false;
            Dictionary<string, string> diskDirsByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (Directory.Exists(_rootFolder))
                {
                    string[] dirs = Directory.GetDirectories(_rootFolder, "*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string dirName = Path.GetFileName(dirs[i]);
                        if (string.IsNullOrEmpty(dirName))
                        {
                            continue;
                        }
                        if (ContainsIgnoreCase(_config.ExcludedFolders, dirName))
                        {
                            continue;
                        }
                        if (!diskDirsByName.ContainsKey(dirName))
                        {
                            diskDirsByName[dirName] = dirs[i];
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to enumerate root directory: " + _rootFolder, ex);
                return false;
            }

            List<FolderConfigItem> kept = new List<FolderConfigItem>();
            HashSet<string> matchedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int maxOrder = -1;

            for (int i = 0; i < _config.Folders.Count; i++)
            {
                FolderConfigItem item = _config.Folders[i];
                if (item == null || string.IsNullOrEmpty(item.FolderName))
                {
                    changed = true;
                    continue;
                }

                if (ContainsIgnoreCase(_config.ExcludedFolders, item.FolderName))
                {
                    changed = true;
                    continue;
                }

                string diskPath;
                if (diskDirsByName.TryGetValue(item.FolderName, out diskPath))
                {
                    string exactDiskName = Path.GetFileName(diskPath);
                    if (!string.Equals(item.FolderName, exactDiskName, StringComparison.Ordinal))
                    {
                        item.FolderName = exactDiskName;
                        changed = true;
                    }
                    if (string.IsNullOrEmpty(item.Id))
                    {
                        item.Id = Guid.NewGuid().ToString("D");
                        changed = true;
                    }
                    if (item.ItemsOrder == null)
                    {
                        item.ItemsOrder = new List<string>();
                        changed = true;
                    }
                    if (item.Order > maxOrder)
                    {
                        maxOrder = item.Order;
                    }
                    matchedNames.Add(exactDiskName);
                    kept.Add(item);
                }
                else
                {
                    changed = true;
                }
            }

            List<string> newFolderNames = new List<string>();
            foreach (KeyValuePair<string, string> kvp in diskDirsByName)
            {
                if (!matchedNames.Contains(kvp.Key))
                {
                    newFolderNames.Add(Path.GetFileName(kvp.Value));
                }
            }

            newFolderNames.Sort(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < newFolderNames.Count; i++)
            {
                maxOrder++;
                FolderConfigItem added = new FolderConfigItem();
                added.FolderName = newFolderNames[i];
                added.IconPath = null;
                added.Order = maxOrder;
                kept.Add(added);
                changed = true;
            }

            kept.Sort(delegate(FolderConfigItem a, FolderConfigItem b)
            {
                int cmp = a.Order.CompareTo(b.Order);
                if (cmp != 0)
                {
                    return cmp;
                }
                return string.Compare(a.FolderName, b.FolderName, StringComparison.OrdinalIgnoreCase);
            });

            _config.Folders = kept;
            return changed;
        }

        private List<FolderSnapshot> BuildSnapshotsLocked()
        {
            List<FolderSnapshot> result = new List<FolderSnapshot>(_config.Folders.Count);

            for (int i = 0; i < _config.Folders.Count; i++)
            {
                FolderConfigItem cfg = _config.Folders[i];
                string fullPath = Path.Combine(_rootFolder, cfg.FolderName);
                if (!Directory.Exists(fullPath))
                {
                    continue;
                }

                FolderSnapshot snap = new FolderSnapshot();
                snap.Id = cfg.Id;
                snap.FolderName = cfg.FolderName;
                snap.FullPath = fullPath;
                snap.IconPath = cfg.IconPath;
                snap.Order = cfg.Order;
                snap.ItemsOrder = cfg.ItemsOrder != null ? new List<string>(cfg.ItemsOrder) : new List<string>();
                snap.Items = ScanFolderItems(fullPath, cfg.ItemsOrder);
                snap.SubFolders = ScanSubFolders(fullPath, cfg.Id, 1);
                result.Add(snap);
            }

            return result;
        }

        private static IList<FolderSnapshot> ScanSubFolders(string parentPath, string parentId, int depth)
        {
            List<FolderSnapshot> result = new List<FolderSnapshot>();
            if (depth > MaxSubFolderDepth || string.IsNullOrEmpty(parentPath) || !Directory.Exists(parentPath))
            {
                return result;
            }

            try
            {
                string[] dirs = Directory.GetDirectories(parentPath, "*", SearchOption.TopDirectoryOnly);
                Array.Sort(dirs, delegate(string a, string b)
                {
                    return string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
                });

                int order = 0;
                for (int i = 0; i < dirs.Length; i++)
                {
                    string dirPath = dirs[i];
                    string dirName = Path.GetFileName(dirPath);
                    if (string.IsNullOrEmpty(dirName))
                    {
                        continue;
                    }

                    try
                    {
                        FileAttributes attrs = File.GetAttributes(dirPath);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }
                    }
                    catch
                    {
                        continue;
                    }

                    string subId = string.IsNullOrEmpty(parentId)
                        ? dirName
                        : (parentId + "\\" + dirName);

                    FolderSnapshot sub = new FolderSnapshot();
                    sub.Id = subId;
                    sub.FolderName = dirName;
                    sub.FullPath = dirPath;
                    sub.IconPath = null;
                    sub.Order = order++;
                    sub.ItemsOrder = new List<string>();
                    sub.Items = ScanFolderItems(dirPath, null);
                    sub.SubFolders = ScanSubFolders(dirPath, subId, depth + 1);
                    result.Add(sub);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to scan nested subfolders in '" + parentPath + "': " + ex.Message);
            }

            return result;
        }

        private static IList<AppShortcutItem> ScanFolderItems(string folderPath, IList<string> itemsOrder)
        {
            Dictionary<string, AppShortcutItem> byFileName = new Dictionary<string, AppShortcutItem>(StringComparer.OrdinalIgnoreCase);

            try
            {
                string[] files = Directory.GetFiles(folderPath, "*", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < files.Length; i++)
                {
                    string filePath = files[i];
                    if (!AppShortcutItem.IsSupportedShortcutFile(filePath))
                    {
                        continue;
                    }

                    string fileName = Path.GetFileName(filePath);
                    if (string.IsNullOrEmpty(fileName) || byFileName.ContainsKey(fileName))
                    {
                        continue;
                    }

                    DateTime lastWriteUtc = DateTime.MinValue;
                    try
                    {
                        lastWriteUtc = File.GetLastWriteTimeUtc(filePath);
                    }
                    catch
                    {
                        // Ignore timestamp query failures on transient files.
                    }

                    AppShortcutItem item = new AppShortcutItem();
                    item.FileName = fileName;
                    item.DisplayName = Path.GetFileNameWithoutExtension(fileName);
                    item.FullPath = filePath;
                    item.Extension = Path.GetExtension(fileName);
                    item.LastWriteTimeUtc = lastWriteUtc;
                    byFileName[fileName] = item;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to scan shortcut items in '" + folderPath + "': " + ex.Message);
            }

            List<AppShortcutItem> ordered = new List<AppShortcutItem>(byFileName.Count);
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (itemsOrder != null)
            {
                for (int i = 0; i < itemsOrder.Count; i++)
                {
                    string orderedName = itemsOrder[i];
                    AppShortcutItem found;
                    if (!string.IsNullOrEmpty(orderedName) && byFileName.TryGetValue(orderedName, out found) && used.Add(found.FileName))
                    {
                        ordered.Add(found);
                    }
                }
            }

            List<AppShortcutItem> remaining = new List<AppShortcutItem>();
            foreach (KeyValuePair<string, AppShortcutItem> kvp in byFileName)
            {
                if (!used.Contains(kvp.Key))
                {
                    remaining.Add(kvp.Value);
                }
            }

            remaining.Sort(delegate(AppShortcutItem a, AppShortcutItem b)
            {
                return string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
            });

            ordered.AddRange(remaining);
            return ordered;
        }

        private void StartWatcherLocked()
        {
            if (!Directory.Exists(_rootFolder))
            {
                return;
            }

            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(_rootFolder);
                watcher.IncludeSubdirectories = true;
                watcher.InternalBufferSize = 32768;
                watcher.NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite;

                watcher.Created += OnWatcherFileEvent;
                watcher.Deleted += OnWatcherFileEvent;
                watcher.Changed += OnWatcherFileEvent;
                watcher.Renamed += OnWatcherRenamed;
                watcher.Error += OnWatcherError;

                watcher.EnableRaisingEvents = true;
                _watcher = watcher;
            }
            catch (Exception ex)
            {
                DisposeWatcherInstance(watcher);
                AppLogger.Error("Failed to start FileSystemWatcher on " + _rootFolder, ex);
            }
        }

        private FileSystemWatcher DetachWatcherLocked()
        {
            FileSystemWatcher w = _watcher;
            _watcher = null;
            return w;
        }

        private void DisposeWatcherInstance(FileSystemWatcher watcher)
        {
            if (watcher == null)
            {
                return;
            }
            try
            {
                watcher.EnableRaisingEvents = false;
                watcher.Created -= OnWatcherFileEvent;
                watcher.Deleted -= OnWatcherFileEvent;
                watcher.Changed -= OnWatcherFileEvent;
                watcher.Renamed -= OnWatcherRenamed;
                watcher.Error -= OnWatcherError;
                watcher.Dispose();
            }
            catch
            {
                // Ignore watcher teardown errors.
            }
        }

        private void OnWatcherFileEvent(object sender, FileSystemEventArgs e)
        {
            string[] parts = GetRelativeParts(e.FullPath);
            if (parts.Length == 0 || parts.Length > MaxSubFolderDepth + 2)
            {
                return;
            }

            if (parts.Length == 1)
            {
                // Ignore directory mtime 'Changed' notifications caused by nested items/subdirectories.
                if (e.ChangeType == WatcherChangeTypes.Changed)
                {
                    return;
                }
                ScheduleDebounce("Folder" + e.ChangeType);
                return;
            }

            string leaf = parts[parts.Length - 1];
            if (AppShortcutItem.IsSupportedShortcutFile(leaf))
            {
                ScheduleDebounce("Item" + e.ChangeType);
                return;
            }

            if ((e.ChangeType == WatcherChangeTypes.Created && Directory.Exists(e.FullPath)) ||
                e.ChangeType == WatcherChangeTypes.Deleted)
            {
                ScheduleDebounce("SubFolder" + e.ChangeType);
            }
        }

        private void OnWatcherRenamed(object sender, RenamedEventArgs e)
        {
            string[] oldParts = GetRelativeParts(e.OldFullPath);
            string[] newParts = GetRelativeParts(e.FullPath);

            if (oldParts.Length == 1 && newParts.Length == 1)
            {
                lock (_syncLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    string oldName = oldParts[0];
                    string newName = newParts[0];
                    if (oldName.StartsWith(".tf_rename_", StringComparison.OrdinalIgnoreCase) ||
                        newName.StartsWith(".tf_rename_", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    for (int i = 0; i < _config.Folders.Count; i++)
                    {
                        if (string.Equals(_config.Folders[i].FolderName, oldName, StringComparison.OrdinalIgnoreCase))
                        {
                            _config.Folders[i].FolderName = newName;
                            _configDirty = true;
                            break;
                        }
                    }
                    for (int i = 0; i < _config.ExcludedFolders.Count; i++)
                    {
                        if (string.Equals(_config.ExcludedFolders[i], oldName, StringComparison.OrdinalIgnoreCase))
                        {
                            _config.ExcludedFolders[i] = newName;
                            _configDirty = true;
                            break;
                        }
                    }
                }

                ScheduleDebounce("FolderRenamed");
                return;
            }

            string oldLeaf = oldParts.Length > 0 ? oldParts[oldParts.Length - 1] : string.Empty;
            string newLeaf = newParts.Length > 0 ? newParts[newParts.Length - 1] : string.Empty;
            bool oldSupported = oldParts.Length >= 2 && AppShortcutItem.IsSupportedShortcutFile(oldLeaf);
            bool newSupported = newParts.Length >= 2 && AppShortcutItem.IsSupportedShortcutFile(newLeaf);
            bool dirRenamed = (oldParts.Length >= 2 || newParts.Length >= 2) && Directory.Exists(e.FullPath);
            if (!oldSupported && !newSupported && !dirRenamed)
            {
                return;
            }

            if (oldParts.Length == 2 && newParts.Length == 2 &&
                (oldSupported || newSupported) &&
                string.Equals(oldParts[0], newParts[0], StringComparison.OrdinalIgnoreCase))
            {
                lock (_syncLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    FolderConfigItem folderCfg = FindConfigItemByNameLocked(oldParts[0]);
                    if (folderCfg != null && folderCfg.ItemsOrder != null)
                    {
                        for (int i = 0; i < folderCfg.ItemsOrder.Count; i++)
                        {
                            if (string.Equals(folderCfg.ItemsOrder[i], oldParts[1], StringComparison.OrdinalIgnoreCase))
                            {
                                if (newSupported)
                                {
                                    folderCfg.ItemsOrder[i] = newParts[1];
                                }
                                else
                                {
                                    folderCfg.ItemsOrder.RemoveAt(i);
                                }
                                _configDirty = true;
                                break;
                            }
                        }
                    }
                }
            }

            ScheduleDebounce(dirRenamed ? "SubFolderRenamed" : "ItemRenamed");
        }

        private void OnWatcherError(object sender, ErrorEventArgs e)
        {
            Exception ex = e != null ? e.GetException() : null;
            AppLogger.Warn("FileSystemWatcher error detected; restarting watcher. " + (ex != null ? ex.Message : string.Empty));

            FileSystemWatcher oldWatcher = null;
            lock (_syncLock)
            {
                if (_disposed || !_initialized || !ReferenceEquals(sender, _watcher))
                {
                    return;
                }
                oldWatcher = DetachWatcherLocked();
                StartWatcherLocked();
            }
            DisposeWatcherInstance(oldWatcher);
            ScheduleDebounce("WatcherRecovered");
        }

        private void ScheduleDebounce(string reason)
        {
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }
                _pendingReason = reason ?? "FileSystemChange";
                if (_debounceTimer == null)
                {
                    _debounceTimer = new Timer(OnDebounceTimerTick, null, DebounceDelayMs, Timeout.Infinite);
                }
                else
                {
                    _debounceTimer.Change(DebounceDelayMs, Timeout.Infinite);
                }
            }
        }

        private void OnDebounceTimerTick(object state)
        {
            string reason;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }
                reason = _pendingReason;
            }
            RefreshNow(reason);
        }

        private string[] GetRelativeParts(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return new string[0];
            }

            string prefix;
            lock (_syncLock)
            {
                prefix = _normalizedRootPrefix;
            }

            if (string.IsNullOrEmpty(prefix) || !fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return new string[0];
            }

            string relative = fullPath.Substring(prefix.Length);
            if (relative.Length == 0)
            {
                return new string[0];
            }

            return relative.Split(
                new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                StringSplitOptions.RemoveEmptyEntries);
        }

        private void TrySaveLocked()
        {
            try
            {
                _store.SaveAtomic(_config);
                _configDirty = false;
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to persist folders.json during catalog update.", ex);
            }
        }

        private FolderConfigItem FindConfigItemByIdLocked(string folderId)
        {
            for (int i = 0; i < _config.Folders.Count; i++)
            {
                if (string.Equals(_config.Folders[i].Id, folderId, StringComparison.OrdinalIgnoreCase))
                {
                    return _config.Folders[i];
                }
            }
            return null;
        }

        private FolderConfigItem FindConfigItemByNameLocked(string folderName)
        {
            for (int i = 0; i < _config.Folders.Count; i++)
            {
                if (string.Equals(_config.Folders[i].FolderName, folderName, StringComparison.OrdinalIgnoreCase))
                {
                    return _config.Folders[i];
                }
            }
            return null;
        }

        private static bool ContainsIgnoreCase(IList<string> list, string target)
        {
            if (list == null || string.IsNullOrEmpty(target))
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static string EnsureTrailingSeparator(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }
            if (path.EndsWith("\\", StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal))
            {
                return path;
            }
            return path + Path.DirectorySeparatorChar;
        }

        private static string ComputeFingerprint(IList<FolderSnapshot> snapshots)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < snapshots.Count; i++)
            {
                AppendFolderFingerprint(sb, snapshots[i], 0);
            }
            return sb.ToString();
        }

        private static void AppendFolderFingerprint(StringBuilder sb, FolderSnapshot f, int depth)
        {
            if (f == null || depth > MaxSubFolderDepth)
            {
                return;
            }

            sb.Append(depth.ToString(CultureInfo.InvariantCulture)).Append(':')
              .Append(f.Id ?? string.Empty).Append('|')
              .Append(f.FolderName ?? string.Empty).Append('|')
              .Append(f.IconPath ?? string.Empty).Append('|')
              .Append(f.Order.ToString(CultureInfo.InvariantCulture)).Append('|');
            if (f.Items != null)
            {
                for (int j = 0; j < f.Items.Count; j++)
                {
                    AppShortcutItem item = f.Items[j];
                    sb.Append(item.FileName ?? string.Empty).Append(':')
                      .Append(item.DisplayName ?? string.Empty).Append(':')
                      .Append(item.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)).Append(';');
                }
            }
            sb.AppendLine();

            if (f.SubFolders != null)
            {
                for (int k = 0; k < f.SubFolders.Count; k++)
                {
                    AppendFolderFingerprint(sb, f.SubFolders[k], depth + 1);
                }
            }
        }

        private static IList<FolderSnapshot> CloneSnapshots(IList<FolderSnapshot> source)
        {
            List<FolderSnapshot> copy = new List<FolderSnapshot>(source != null ? source.Count : 0);
            if (source == null)
            {
                return copy;
            }
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] != null)
                {
                    copy.Add(CloneSingleSnapshot(source[i]));
                }
            }
            return copy;
        }

        private static FolderSnapshot CloneSingleSnapshot(FolderSnapshot s)
        {
            FolderSnapshot snap = new FolderSnapshot();
            snap.Id = s.Id;
            snap.FolderName = s.FolderName;
            snap.FullPath = s.FullPath;
            snap.IconPath = s.IconPath;
            snap.Order = s.Order;
            snap.ItemsOrder = s.ItemsOrder != null ? new List<string>(s.ItemsOrder) : new List<string>();

            List<AppShortcutItem> itemsCopy = new List<AppShortcutItem>(s.Items != null ? s.Items.Count : 0);
            if (s.Items != null)
            {
                for (int j = 0; j < s.Items.Count; j++)
                {
                    AppShortcutItem srcItem = s.Items[j];
                    AppShortcutItem itemCopy = new AppShortcutItem();
                    itemCopy.FileName = srcItem.FileName;
                    itemCopy.DisplayName = srcItem.DisplayName;
                    itemCopy.FullPath = srcItem.FullPath;
                    itemCopy.Extension = srcItem.Extension;
                    itemCopy.LastWriteTimeUtc = srcItem.LastWriteTimeUtc;
                    itemsCopy.Add(itemCopy);
                }
            }
            snap.Items = itemsCopy;
            snap.SubFolders = CloneSnapshots(s.SubFolders);
            return snap;
        }

        private void RaiseCatalogChanged(IList<FolderSnapshot> snapshots, string reason)
        {
            EventHandler<CatalogChangedEventArgs> handler = CatalogChanged;
            if (handler != null)
            {
                handler(this, new CatalogChangedEventArgs(snapshots, reason, DateTime.UtcNow));
            }
        }

        public void Dispose()
        {
            FileSystemWatcher watcherToDispose;
            Timer timerToDispose;
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;

                watcherToDispose = DetachWatcherLocked();
                timerToDispose = _debounceTimer;
                _debounceTimer = null;
            }

            DisposeWatcherInstance(watcherToDispose);
            if (timerToDispose != null)
            {
                try
                {
                    timerToDispose.Dispose();
                }
                catch
                {
                    // Ignore timer teardown errors.
                }
            }
        }
    }
}
