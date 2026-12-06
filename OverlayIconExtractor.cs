using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShellIconOverlayIdentifierSorter
{
    /// <summary>
    ///     Asks an overlay handler itself which icon it draws (IShellIconOverlayIdentifier.GetOverlayInfo),
    ///     the same way Explorer does, so the icons always match the installed version of each program.
    /// </summary>
    internal static class OverlayIconExtractor
    {
        private const int ISIOI_ICONFILE = 0x1;
        private const int ISIOI_ICONINDEX = 0x2;

        [ComImport]
        [Guid("0C6C4200-C589-11D0-999A-00C04FD655E1")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellIconOverlayIdentifier
        {
            [PreserveSig]
            int IsMemberOf([MarshalAs(UnmanagedType.LPWStr)] string path, uint attrib);

            [PreserveSig]
            int GetOverlayInfo([MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconFile, int cchMax,
                out int index, out uint flags);

            [PreserveSig]
            int GetPriority(out int priority);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy,
            IntPtr[] icons, uint[] ids, uint count, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExpandEnvironmentStrings(string src, StringBuilder dst, int size);

        /// <summary>
        ///     The overlay icon of the handler with this CLSID, or null if it can't be had.
        /// </summary>
        public static ImageSource Get(string clsid, int size = 48)
        {
            if (string.IsNullOrWhiteSpace(clsid) || !Guid.TryParse(clsid, out var guid)) return null;

            object instance = null;
            try
            {
                var type = Type.GetTypeFromCLSID(guid, false);
                if (type == null) return null;
                instance = Activator.CreateInstance(type);
                if (!(instance is IShellIconOverlayIdentifier handler)) return null;

                var file = new StringBuilder(1024);
                if (handler.GetOverlayInfo(file, file.Capacity, out var index, out var flags) != 0) return null;
                if ((flags & ISIOI_ICONFILE) == 0 || file.Length == 0) return null;
                if ((flags & ISIOI_ICONINDEX) == 0) index = 0;

                var expanded = new StringBuilder(1024);
                ExpandEnvironmentStrings(file.ToString(), expanded, expanded.Capacity);

                return LoadIcon(expanded.ToString(), index, size);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (instance != null && Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance);
            }
        }

        private static ImageSource LoadIcon(string file, int index, int size)
        {
            var icons = new IntPtr[1];
            var ids = new uint[1];
            if (PrivateExtractIcons(file, index, size, size, icons, ids, 1, 0) != 1 || icons[0] == IntPtr.Zero)
                return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(icons[0], Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                var cropped = CropTransparent(source);
                cropped.Freeze();
                return cropped;
            }
            finally
            {
                DestroyIcon(icons[0]);
            }
        }

        /// <summary>
        ///     Overlay icons are full-size icons with the badge in a corner: cut away the transparent rest
        /// </summary>
        private static BitmapSource CropTransparent(BitmapSource source)
        {
            var bmp = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            int w = bmp.PixelWidth, h = bmp.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            bmp.CopyPixels(pixels, stride, 0);

            int left = w, top = h, right = -1, bottom = -1;
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                if (pixels[y * stride + x * 4 + 3] == 0) continue; // alpha
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }

            if (right < 0) return source;
            return new CroppedBitmap(bmp, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        }
    }
}
