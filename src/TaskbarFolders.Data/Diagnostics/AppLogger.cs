using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using TaskbarFolders.Data.Paths;

namespace TaskbarFolders.Data.Diagnostics
{
    /// <summary>
    /// Thread-safe daily rolling file logger writing UTF-8 logs under %LOCALAPPDATA%\TaskbarFolders\logs.
    /// </summary>
    public static class AppLogger
    {
        private static readonly object SyncLock = new object();
        private static string _logDirectory;
        private static int _processId;
        private static bool _initialized;

        /// <summary>
        /// Initializes the logger directory and cleans up old log files. Never throws.
        /// </summary>
        public static void Initialize()
        {
            lock (SyncLock)
            {
                try
                {
                    _processId = Process.GetCurrentProcess().Id;
                    _logDirectory = AppPaths.LogDirectory;
                    if (!Directory.Exists(_logDirectory))
                    {
                        Directory.CreateDirectory(_logDirectory);
                    }
                    _initialized = true;
                    CleanupOldLogs(14);
                }
                catch
                {
                    _initialized = false;
                }
            }
        }

        /// <summary>
        /// Returns the active log directory path.
        /// </summary>
        public static string GetLogDirectory()
        {
            if (!string.IsNullOrEmpty(_logDirectory))
            {
                return _logDirectory;
            }
            return AppPaths.LogDirectory;
        }

        /// <summary>
        /// Returns the current daily log file path.
        /// </summary>
        public static string GetCurrentLogFilePath()
        {
            string dir = GetLogDirectory();
            string fileName = string.Format(
                CultureInfo.InvariantCulture,
                "taskbarfolders-{0}.log",
                DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            return Path.Combine(dir, fileName);
        }

        /// <summary>
        /// Writes an informational message.
        /// </summary>
        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        /// <summary>
        /// Writes a warning message.
        /// </summary>
        public static void Warn(string message)
        {
            Write("WARN", message, null);
        }

        /// <summary>
        /// Writes an error message with optional exception details.
        /// </summary>
        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message, ex);
        }

        /// <summary>
        /// Deletes log files older than the specified retention days. Never throws.
        /// </summary>
        public static void CleanupOldLogs(int retentionDays)
        {
            if (retentionDays <= 0)
            {
                return;
            }

            try
            {
                string dir = GetLogDirectory();
                if (!Directory.Exists(dir))
                {
                    return;
                }

                DateTime cutoffUtc = DateTime.UtcNow.AddDays(-retentionDays);
                string[] files = Directory.GetFiles(dir, "taskbarfolders-*.log");
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(files[i]);
                        if (fi.LastWriteTimeUtc < cutoffUtc)
                        {
                            fi.Delete();
                        }
                    }
                    catch
                    {
                        // Ignore locked or inaccessible old log files.
                    }
                }
            }
            catch
            {
                // Logging must never crash the application.
            }
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                lock (SyncLock)
                {
                    if (!_initialized)
                    {
                        _processId = Process.GetCurrentProcess().Id;
                        _logDirectory = AppPaths.LogDirectory;
                        if (!Directory.Exists(_logDirectory))
                        {
                            Directory.CreateDirectory(_logDirectory);
                        }
                        _initialized = true;
                    }

                    string filePath = GetCurrentLogFilePath();
                    string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                    int tid = Thread.CurrentThread.ManagedThreadId;

                    StringBuilder sb = new StringBuilder();
                    sb.Append('[')
                      .Append(timestamp)
                      .Append("] [")
                      .Append(level)
                      .Append("] [PID:")
                      .Append(_processId.ToString(CultureInfo.InvariantCulture))
                      .Append("] [TID:")
                      .Append(tid.ToString(CultureInfo.InvariantCulture))
                      .Append("] ")
                      .Append(message ?? string.Empty);

                    if (ex != null)
                    {
                        sb.AppendLine();
                        sb.Append(ex.ToString());
                    }
                    sb.AppendLine();

                    File.AppendAllText(filePath, sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch
            {
                // Logging must never throw.
            }
        }
    }
}
