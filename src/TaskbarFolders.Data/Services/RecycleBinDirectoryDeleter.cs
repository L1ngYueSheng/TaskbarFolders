using System;
using System.IO;
using System.Runtime.InteropServices;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Data.Models;

namespace TaskbarFolders.Data.Services
{
    /// <summary>
    /// Moves deleted folders to the Windows Recycle Bin via Win32 SHFileOperation.
    /// </summary>
    public sealed class RecycleBinDirectoryDeleter : IDirectoryDeleter
    {
        private const uint FO_DELETE = 0x0003;
        private const ushort FOF_SILENT = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO = 0x0040;
        private const ushort FOF_NOERRORUI = 0x0400;
        private const ushort FOF_WANTNUKEWARNING = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public IntPtr pFrom;
            public IntPtr pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        public FolderOperationResult DeleteDirectory(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return FolderOperationResult.Fail("目录路径无效。");
            }

            string normalized = Path.GetFullPath(fullPath).TrimEnd('\\');
            if (normalized.Length <= 3 || normalized.Length >= 260 ||
                normalized.IndexOf('*') >= 0 || normalized.IndexOf('?') >= 0)
            {
                return FolderOperationResult.Fail("目录路径不受支持或过长。");
            }
            if (!Directory.Exists(normalized))
            {
                return FolderOperationResult.Ok(null);
            }

            IntPtr pFrom = IntPtr.Zero;
            try
            {
                // Double-null-terminated string required by SHFileOperation.
                pFrom = Marshal.StringToHGlobalUni(normalized + "\0\0");

                SHFILEOPSTRUCT op = new SHFILEOPSTRUCT();
                op.hwnd = IntPtr.Zero;
                op.wFunc = FO_DELETE;
                op.pFrom = pFrom;
                op.pTo = IntPtr.Zero;
                op.fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING);
                op.fAnyOperationsAborted = false;
                op.hNameMappings = IntPtr.Zero;
                op.lpszProgressTitle = null;

                int ret = SHFileOperation(ref op);
                if (ret != 0 || op.fAnyOperationsAborted || Directory.Exists(normalized))
                {
                    string msg = string.Format(
                        "无法将文件夹移入回收站（错误码 {0}，可能目录或内部文件正在被占用或权限不足）。",
                        ret);
                    AppLogger.Warn("SHFileOperation recycle failed for '" + normalized + "': " + msg);
                    return FolderOperationResult.Fail(msg);
                }

                AppLogger.Info("Moved folder to Recycle Bin: " + normalized);
                return FolderOperationResult.Ok(null);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Exception moving folder to Recycle Bin: " + normalized, ex);
                return FolderOperationResult.Fail("删除文件夹失败：" + ex.Message);
            }
            finally
            {
                if (pFrom != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(pFrom);
                }
            }
        }
    }
}
