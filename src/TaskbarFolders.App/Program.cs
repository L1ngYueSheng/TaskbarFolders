using System;
using System.Reflection;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.App
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.POINT cursorPt;
            bool hasCursor = NativeMethods.GetCursorPos(out cursorPt);
            string openFolderId = ParseOpenFolderArg(args);

            AppLogger.Initialize();

            Version ver = Assembly.GetExecutingAssembly().GetName().Version;
            AppLogger.Info(string.Format(
                "TaskbarFolders starting (Version={0}, OS={1}, 64BitProcess={2}, OpenFolderArg={3}).",
                ver,
                Environment.OSVersion,
                Environment.Is64BitProcess,
                openFolderId ?? "<none>"));

            SingleInstanceGuard guard = new SingleInstanceGuard();
            try
            {
                if (!guard.TryAcquire())
                {
                    if (!string.IsNullOrEmpty(openFolderId))
                    {
                        AppLogger.Info("Primary instance running; forwarding --open-folder '" + openFolderId + "'.");
                        guard.NotifyOpenFolder(openFolderId, hasCursor ? cursorPt.X : 0, hasCursor ? cursorPt.Y : 0);
                    }
                    else
                    {
                        AppLogger.Info("Another instance is already running. Notifying existing instance and exiting.");
                        guard.NotifyExistingInstance();
                    }
                    return 0;
                }

                AppHost host = new AppHost(openFolderId, hasCursor ? cursorPt.X : 0, hasCursor ? cursorPt.Y : 0, hasCursor);
                return host.Run();
            }
            catch (Exception ex)
            {
                AppLogger.Error("Fatal unhandled exception in Main.", ex);
                return 1;
            }
            finally
            {
                guard.Dispose();
            }
        }

        private static string ParseOpenFolderArg(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return null;
            }
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a))
                {
                    continue;
                }
                if (string.Equals(a, "--open-folder", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    return args[i + 1] != null ? args[i + 1].Trim() : null;
                }
                const string eqPrefix = "--open-folder=";
                if (a.StartsWith(eqPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return a.Substring(eqPrefix.Length).Trim();
                }
            }
            return null;
        }
    }
}
