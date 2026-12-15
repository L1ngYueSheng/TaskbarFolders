using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Launcher.Models;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.Panel.Rendering
{
    /// <summary>
    /// Extracts and caches frozen WPF ImageSource icons for shortcut items (.lnk, .url, .exe)
    /// following priority: IconLocation -> TargetPath -> Shortcut shell icon -> generic fallback.
    /// </summary>
    public sealed class ShellItemIconLoader
    {
        private const uint FileAttributeNormal = 0x00000080;

        private readonly object _cacheLock = new object();
        private readonly Dictionary<string, ImageSource> _cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _cache.Clear();
            }
        }

        public ImageSource LoadItemIcon(string fullPath, long lastWriteTicks)
        {
            ResolvedShortcut stub = new ResolvedShortcut();
            stub.ShortcutPath = fullPath;
            return LoadItemIcon(stub, lastWriteTicks);
        }

        public ImageSource LoadItemIcon(ResolvedShortcut resolved, long lastWriteTicks)
        {
            string shortcutPath = resolved != null ? (resolved.ShortcutPath ?? string.Empty) : string.Empty;
            string iconLoc = resolved != null ? (resolved.IconLocation ?? string.Empty) : string.Empty;
            int iconIdx = resolved != null ? resolved.IconIndex : 0;
            string targetPath = resolved != null ? (resolved.TargetPath ?? string.Empty) : string.Empty;

            string cacheKey = string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}",
                shortcutPath,
                iconLoc,
                iconIdx,
                targetPath,
                lastWriteTicks);

            lock (_cacheLock)
            {
                ImageSource cached;
                if (_cache.TryGetValue(cacheKey, out cached))
                {
                    return cached;
                }
            }

            ImageSource loaded = null;
            try
            {
                // 1. Explicit IconLocation from .lnk or .url
                if (!string.IsNullOrEmpty(iconLoc))
                {
                    loaded = TryLoadFromIconLocation(iconLoc, iconIdx);
                }

                // 2. Target program icon (.lnk target or .exe)
                if (loaded == null && !string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                {
                    loaded = TryExtractFromExecutable(targetPath, 0);
                    if (loaded == null)
                    {
                        loaded = TryExtractViaShellInfo(targetPath, false);
                    }
                }

                // 3. Shortcut file itself
                if (loaded == null && !string.IsNullOrEmpty(shortcutPath) && File.Exists(shortcutPath))
                {
                    loaded = TryExtractViaShellInfo(shortcutPath, false);
                }

                // 4. Generic fallback by extension
                if (loaded == null)
                {
                    string ext = Path.GetExtension(shortcutPath);
                    loaded = TryExtractViaShellInfo(string.IsNullOrEmpty(ext) ? ".exe" : ext, true);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to extract shortcut icon for '" + shortcutPath + "': " + ex.Message);
            }

            if (loaded != null)
            {
                lock (_cacheLock)
                {
                    _cache[cacheKey] = loaded;
                }
            }
            return loaded;
        }

        private static ImageSource TryLoadFromIconLocation(string iconLocation, int iconIndex)
        {
            string filePath = Environment.ExpandEnvironmentVariables(iconLocation.Trim());
            if (!File.Exists(filePath))
            {
                return null;
            }

            string ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }

            if (string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase))
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                try
                {
                    using (MemoryStream ms = new MemoryStream(bytes))
                    {
                        IconBitmapDecoder decoder = new IconBitmapDecoder(
                            ms,
                            BitmapCreateOptions.PreservePixelFormat,
                            BitmapCacheOption.OnLoad);
                        if (decoder.Frames != null && decoder.Frames.Count > 0)
                        {
                            BitmapFrame best = decoder.Frames[0];
                            for (int i = 1; i < decoder.Frames.Count; i++)
                            {
                                BitmapFrame candidate = decoder.Frames[i];
                                if (candidate.PixelWidth > best.PixelWidth ||
                                    (candidate.PixelWidth == best.PixelWidth && candidate.PixelHeight > best.PixelHeight))
                                {
                                    best = candidate;
                                }
                            }
                            if (best != null && best.PixelWidth > 0)
                            {
                                WriteableBitmap copy = new WriteableBitmap(best);
                                copy.Freeze();
                                return copy;
                            }
                        }
                    }
                }
                catch
                {
                    // Fallback to System.Drawing.Icon.
                }

                using (MemoryStream msFallback = new MemoryStream(bytes))
                using (Icon icon = new Icon(msFallback, 64, 64))
                using (Bitmap bmp = icon.ToBitmap())
                {
                    return ConvertBitmapToFrozenSource(bmp);
                }
            }

            if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
            {
                return TryExtractFromExecutable(filePath, iconIndex);
            }

            return null;
        }

        private static ImageSource TryExtractFromExecutable(string filePath, int iconIndex)
        {
            IntPtr[] hiRes = new IntPtr[1];
            uint[] hiIds = new uint[1];
            try
            {
                uint got = NativeMethods.PrivateExtractIcons(filePath, iconIndex, 96, 96, hiRes, hiIds, 1, 0);
                if (got > 0 && hiRes[0] != IntPtr.Zero)
                {
                    return ConvertHIconToFrozenSource(hiRes[0]);
                }
            }
            catch
            {
                // Fallback to ExtractIconEx.
            }
            finally
            {
                if (hiRes[0] != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(hiRes[0]);
                }
            }

            IntPtr[] large = new IntPtr[1];
            IntPtr[] small = new IntPtr[1];
            uint count = NativeMethods.ExtractIconEx(filePath, iconIndex, large, small, 1);

            IntPtr hIcon = IntPtr.Zero;
            if (count > 0)
            {
                hIcon = large[0] != IntPtr.Zero ? large[0] : small[0];
            }

            try
            {
                if (hIcon != IntPtr.Zero)
                {
                    return ConvertHIconToFrozenSource(hIcon);
                }
            }
            finally
            {
                if (large[0] != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(large[0]);
                }
                if (small[0] != IntPtr.Zero && small[0] != large[0])
                {
                    NativeMethods.DestroyIcon(small[0]);
                }
            }
            return null;
        }

        private static ImageSource TryExtractViaShellInfo(string pathOrExt, bool useFileAttributes)
        {
            NativeMethods.SHFILEINFO shfi = new NativeMethods.SHFILEINFO();
            uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
            uint attrs = 0;
            if (useFileAttributes)
            {
                flags |= NativeMethods.SHGFI_USEFILEATTRIBUTES;
                attrs = FileAttributeNormal;
            }

            IntPtr res = NativeMethods.SHGetFileInfo(
                pathOrExt,
                attrs,
                ref shfi,
                (uint)Marshal.SizeOf(typeof(NativeMethods.SHFILEINFO)),
                flags);

            if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return ConvertHIconToFrozenSource(shfi.hIcon);
            }
            finally
            {
                NativeMethods.DestroyIcon(shfi.hIcon);
            }
        }

        private static ImageSource ConvertHIconToFrozenSource(IntPtr hIcon)
        {
            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }

        private static ImageSource ConvertBitmapToFrozenSource(Bitmap bmp)
        {
            IntPtr hBitmap = bmp.GetHbitmap();
            try
            {
                BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }
    }
}
