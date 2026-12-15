using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskbarFolders.Data.Diagnostics;
using TaskbarFolders.Shell.Interop;

namespace TaskbarFolders.Shell.Rendering
{
    /// <summary>
    /// Loads and caches frozen WPF ImageSource icons for taskbar folders (.ico, .png, .exe, .dll, or default folder).
    /// </summary>
    public sealed class FolderIconLoader
    {
        private readonly object _cacheLock = new object();
        private readonly Dictionary<string, ImageSource> _cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private ImageSource _defaultFolderIcon;

        /// <summary>
        /// Clears all cached icons so modified icon files are reloaded from disk.
        /// </summary>
        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _cache.Clear();
                _defaultFolderIcon = null;
            }
        }

        /// <summary>
        /// Loads the folder icon for iconPath, falling back cleanly to the native Windows folder icon.
        /// </summary>
        public ImageSource LoadFolderIcon(string iconPath)
        {
            if (string.IsNullOrEmpty(iconPath) || iconPath.Trim().Length == 0)
            {
                return GetDefaultFolderIcon();
            }

            string trimmed = iconPath.Trim();
            string filePath;
            int iconIndex;
            ParseIconPathAndIndex(trimmed, out filePath, out iconIndex);

            if (!File.Exists(filePath))
            {
                return GetDefaultFolderIcon();
            }

            long lastWriteTicks = 0;
            try
            {
                lastWriteTicks = File.GetLastWriteTimeUtc(filePath).Ticks;
            }
            catch
            {
                lastWriteTicks = 0;
            }

            string cacheKey = trimmed + "|" + lastWriteTicks.ToString(CultureInfo.InvariantCulture);
            lock (_cacheLock)
            {
                ImageSource cached;
                if (_cache.TryGetValue(cacheKey, out cached))
                {
                    return cached;
                }
            }

            ImageSource loaded = TryLoadFromFile(filePath, iconIndex);
            if (loaded == null)
            {
                return GetDefaultFolderIcon();
            }

            lock (_cacheLock)
            {
                _cache[cacheKey] = loaded;
            }
            return loaded;
        }

        public ImageSource GetDefaultFolderIcon()
        {
            lock (_cacheLock)
            {
                if (_defaultFolderIcon != null)
                {
                    return _defaultFolderIcon;
                }
            }

            ImageSource icon = TryLoadShellFolderIcon();
            if (icon == null)
            {
                icon = TryLoadFallbackAssemblyIcon();
            }

            if (icon != null)
            {
                lock (_cacheLock)
                {
                    _defaultFolderIcon = icon;
                }
            }
            return icon;
        }

        private static ImageSource TryLoadFromFile(string filePath, int iconIndex)
        {
            try
            {
                string ext = Path.GetExtension(filePath);
                if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
                {
                    return LoadPng(filePath);
                }
                if (string.Equals(ext, ".ico", StringComparison.OrdinalIgnoreCase))
                {
                    return LoadIco(filePath);
                }
                if (string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase))
                {
                    return LoadExecutableIcon(filePath, iconIndex);
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Failed to load folder icon '" + filePath + "': " + ex.Message);
            }
            return null;
        }

        private static ImageSource LoadPng(string filePath)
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

        private static ImageSource LoadIco(string filePath)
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
                // Fallback to System.Drawing.Icon if WPF IconBitmapDecoder rejects an unusual .ico stream.
            }

            using (MemoryStream msFallback = new MemoryStream(bytes))
            using (Icon icon = new Icon(msFallback, 48, 48))
            using (Bitmap bmp = icon.ToBitmap())
            {
                return ConvertBitmapToFrozenSource(bmp);
            }
        }

        private static ImageSource LoadExecutableIcon(string filePath, int iconIndex)
        {
            IntPtr[] hiRes = new IntPtr[1];
            uint[] hiIds = new uint[1];
            try
            {
                uint got = NativeMethods.PrivateExtractIcons(filePath, iconIndex, 64, 64, hiRes, hiIds, 1, 0);
                if (got > 0 && hiRes[0] != IntPtr.Zero)
                {
                    return ConvertHIconToFrozenSource(hiRes[0]);
                }
            }
            catch
            {
                // Fallback to ExtractIconEx below.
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
            uint extracted = NativeMethods.ExtractIconEx(filePath, iconIndex, large, small, 1);

            IntPtr hIcon = IntPtr.Zero;
            if (extracted > 0)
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

            if (iconIndex == 0)
            {
                using (Icon assoc = Icon.ExtractAssociatedIcon(filePath))
                {
                    if (assoc != null)
                    {
                        using (Bitmap bmp = assoc.ToBitmap())
                        {
                            return ConvertBitmapToFrozenSource(bmp);
                        }
                    }
                }
            }

            return null;
        }

        private static ImageSource TryLoadShellFolderIcon()
        {
            NativeMethods.SHFILEINFO shfi = new NativeMethods.SHFILEINFO();
            uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | NativeMethods.SHGFI_USEFILEATTRIBUTES;
            IntPtr res = NativeMethods.SHGetFileInfo(
                "folder",
                NativeMethods.FILE_ATTRIBUTE_DIRECTORY,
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

        private static ImageSource TryLoadFallbackAssemblyIcon()
        {
            try
            {
                Assembly entry = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
                if (entry != null && !string.IsNullOrEmpty(entry.Location) && File.Exists(entry.Location))
                {
                    using (Icon assoc = Icon.ExtractAssociatedIcon(entry.Location))
                    {
                        if (assoc != null)
                        {
                            using (Bitmap bmp = assoc.ToBitmap())
                            {
                                return ConvertBitmapToFrozenSource(bmp);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Ignore fallback failure.
            }
            return null;
        }

        private static ImageSource ConvertHIconToFrozenSource(IntPtr hIcon)
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }

        private static ImageSource ConvertBitmapToFrozenSource(Bitmap bmp)
        {
            IntPtr hBitmap = bmp.GetHbitmap();
            try
            {
                BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }

        private static void ParseIconPathAndIndex(string raw, out string filePath, out int iconIndex)
        {
            filePath = raw;
            iconIndex = 0;

            int commaIdx = raw.LastIndexOf(',');
            if (commaIdx > 0)
            {
                string suffix = raw.Substring(commaIdx + 1).Trim();
                int parsedIndex;
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedIndex))
                {
                    filePath = raw.Substring(0, commaIdx).Trim();
                    iconIndex = parsedIndex;
                }
            }

            filePath = Environment.ExpandEnvironmentVariables(filePath);
        }
    }
}
