using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace VaultLock.Core;

/// <summary>
/// Extracts the user's native Windows Explorer Folder icon (16x16, 32x32, 48x48, 256x256 with full 32-bit alpha)
/// and composites a small padlock badge at the bottom-right corner so locked folders keep their natural
/// Windows folder appearance with a subtle lock indicator.
/// </summary>
public static class LockedFolderIconGenerator
{
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint SHGFI_SYSICONINDEX = 0x00004000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x00000010;

    private const int SHIL_LARGE = 0x0;      // 32x32
    private const int SHIL_SMALL = 0x1;      // 16x16
    private const int SHIL_EXTRALARGE = 0x2; // 48x48
    private const int SHIL_JUMBO = 0x4;      // 256x256
    private const int ILD_TRANSPARENT = 0x00000001;

    private static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    /// <summary>
    /// Generates a multi-resolution .ico file containing the native Windows folder icon
    /// with a small bottom-right padlock overlay.
    /// </summary>
    public static string EnsureLockedFolderIconCreated(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        // Use a versioned filename so Windows Explorer's icon cache immediately picks up updates without stale caching
        string icoPath = Path.Combine(outputDirectory, "folder_lock_badge_v1.ico");

        int sysFolderIconIndex = GetSystemFolderIconIndex();

        (int Size, int ShilFlag)[] targets =
        {
            (16, SHIL_SMALL),
            (32, SHIL_LARGE),
            (48, SHIL_EXTRALARGE),
            (256, SHIL_JUMBO)
        };

        var pngFrames = new List<(int Size, byte[] PngBytes)>(targets.Length);

        // Extract jumbo 256x256 first as high-res master fallback if any smaller list fails
        using Bitmap? masterJumbo = TryExtractSystemIconBitmap(sysFolderIconIndex, SHIL_JUMBO);

        foreach (var (size, shil) in targets)
        {
            using Bitmap baseFolder = TryExtractSystemIconBitmap(sysFolderIconIndex, shil)
                ?? ResizeOrDrawFallbackFolder(masterJumbo, size);

            using Bitmap composited = new(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(composited))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                g.DrawImage(baseFolder, new Rectangle(0, 0, size, size));
                DrawBottomRightLockBadge(g, size);
            }

            using var ms = new MemoryStream();
            composited.Save(ms, ImageFormat.Png);
            pngFrames.Add((size, ms.ToArray()));
        }

        WriteMultiSizeIco(icoPath, pngFrames);
        return icoPath;
    }

    private static void DrawBottomRightLockBadge(Graphics g, int iconSize)
    {
        // Position a compact circular/shield padlock badge in the bottom-right corner (~40% of icon size)
        float badgeDiam = Math.Max(7f, iconSize * 0.42f);
        float margin = Math.Max(0.5f, iconSize * 0.02f);
        float bx = iconSize - badgeDiam - margin;
        float by = iconSize - badgeDiam - margin;
        var badgeRect = new RectangleF(bx, by, badgeDiam, badgeDiam);

        // Subtle dark circular backing pill with crisp light rim for high contrast on both light & dark Explorer themes
        using (var shadowBrush = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, bx, by + Math.Max(0.5f, iconSize * 0.012f), badgeDiam, badgeDiam);
        }

        using (var bgBrush = new LinearGradientBrush(
                   badgeRect,
                   Color.FromArgb(250, 22, 31, 48),
                   Color.FromArgb(250, 13, 18, 30),
                   45f))
        {
            g.FillEllipse(bgBrush, badgeRect);
        }

        float rimWidth = Math.Max(1f, iconSize * 0.022f);
        using (var rimPen = new Pen(Color.FromArgb(220, 255, 255, 255), rimWidth))
        {
            g.DrawEllipse(rimPen, badgeRect.X + rimWidth * 0.5f, badgeRect.Y + rimWidth * 0.5f,
                badgeRect.Width - rimWidth, badgeRect.Height - rimWidth);
        }

        // Padlock shackle inside badge
        float centerX = bx + badgeDiam * 0.5f;
        float shackleW = badgeDiam * 0.36f;
        float shackleH = badgeDiam * 0.30f;
        float shackleX = centerX - shackleW * 0.5f;
        float shackleY = by + badgeDiam * 0.19f;

        float shackleStroke = Math.Max(1.1f, badgeDiam * 0.095f);
        using (var shacklePen = new Pen(Color.FromArgb(255, 250, 204, 21), shackleStroke))
        {
            shacklePen.StartCap = LineCap.Round;
            shacklePen.EndCap = LineCap.Round;
            g.DrawArc(shacklePen, shackleX, shackleY, shackleW, shackleH, 180f, 180f);
            float legTop = shackleY + shackleH * 0.5f;
            float legBottom = by + badgeDiam * 0.48f;
            g.DrawLine(shacklePen, shackleX, legTop, shackleX, legBottom);
            g.DrawLine(shacklePen, shackleX + shackleW, legTop, shackleX + shackleW, legBottom);
        }

        // Padlock body (warm golden-amber matching Windows iconography)
        float bodyW = badgeDiam * 0.52f;
        float bodyH = badgeDiam * 0.37f;
        float bodyX = centerX - bodyW * 0.5f;
        float bodyY = by + badgeDiam * 0.44f;
        var bodyRect = new RectangleF(bodyX, bodyY, bodyW, bodyH);

        using (var bodyBrush = new LinearGradientBrush(
                   bodyRect,
                   Color.FromArgb(255, 253, 224, 71),
                   Color.FromArgb(255, 234, 179, 8),
                   90f))
        {
            float cornerRadius = Math.Max(1f, bodyW * 0.18f);
            using GraphicsPath bodyPath = CreateRoundedRect(bodyRect, cornerRadius);
            g.FillPath(bodyBrush, bodyPath);
        }

        // Keyhole dot on larger sizes
        if (iconSize >= 24)
        {
            float khR = Math.Max(1f, badgeDiam * 0.055f);
            using var khBrush = new SolidBrush(Color.FromArgb(235, 15, 23, 42));
            g.FillEllipse(khBrush, centerX - khR, bodyY + bodyH * 0.30f, khR * 2f, khR * 2f);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2f;
        if (d > rect.Width) d = rect.Width;
        if (d > rect.Height) d = rect.Height;

        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int GetSystemFolderIconIndex()
    {
        var shfi = new SHFILEINFO();
        IntPtr res = SHGetFileInfo(
            @"C:\Directory",
            FILE_ATTRIBUTE_DIRECTORY,
            ref shfi,
            (uint)Marshal.SizeOf<SHFILEINFO>(),
            SHGFI_SYSICONINDEX | SHGFI_USEFILEATTRIBUTES);

        return res != IntPtr.Zero ? shfi.iIcon : 3;
    }

    private static Bitmap? TryExtractSystemIconBitmap(int iconIndex, int shilSize)
    {
        Guid iid = IID_IImageList;
        int hr = SHGetImageList(shilSize, ref iid, out IImageList? imageList);
        if (hr != 0 || imageList is null)
        {
            return null;
        }

        IntPtr hIcon = IntPtr.Zero;
        try
        {
            int hrIcon = imageList.GetIcon(iconIndex, ILD_TRANSPARENT, out hIcon);
            if (hrIcon != 0 || hIcon == IntPtr.Zero)
            {
                return null;
            }

            return ConvertHIconToArgbBitmap(hIcon);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero)
            {
                DestroyIcon(hIcon);
            }
            if (Marshal.IsComObject(imageList))
            {
                Marshal.FinalReleaseComObject(imageList);
            }
        }
    }

    private static Bitmap? ConvertHIconToArgbBitmap(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out ICONINFO iconInfo))
        {
            return null;
        }

        try
        {
            if (iconInfo.hbmColor == IntPtr.Zero)
            {
                return null;
            }

            if (GetObject(iconInfo.hbmColor, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0 ||
                bm.bmWidth <= 0 || bm.bmHeight <= 0)
            {
                return null;
            }

            int width = bm.bmWidth;
            int height = bm.bmHeight;

            if (bm.bmBitsPixel == 32)
            {
                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
                bmi.bmiHeader.biWidth = width;
                bmi.bmiHeader.biHeight = -height; // Top-down DIB
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                byte[] pixels = new byte[width * height * 4];
                IntPtr hdc = GetDC(IntPtr.Zero);
                try
                {
                    int scanLines = GetDIBits(hdc, iconInfo.hbmColor, 0, (uint)height, pixels, ref bmi, 0);
                    if (scanLines > 0)
                    {
                        bool hasAlpha = false;
                        for (int i = 3; i < pixels.Length; i += 4)
                        {
                            if (pixels[i] != 0)
                            {
                                hasAlpha = true;
                                break;
                            }
                        }

                        if (hasAlpha)
                        {
                            var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                            BitmapData data = result.LockBits(
                                new Rectangle(0, 0, width, height),
                                ImageLockMode.WriteOnly,
                                PixelFormat.Format32bppArgb);
                            try
                            {
                                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                            }
                            finally
                            {
                                result.UnlockBits(data);
                            }
                            return result;
                        }
                    }
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdc);
                }
            }

            using Icon fallbackIcon = Icon.FromHandle(hIcon);
            return fallbackIcon.ToBitmap();
        }
        finally
        {
            if (iconInfo.hbmColor != IntPtr.Zero)
            {
                DeleteObject(iconInfo.hbmColor);
            }
            if (iconInfo.hbmMask != IntPtr.Zero)
            {
                DeleteObject(iconInfo.hbmMask);
            }
        }
    }

    private static Bitmap ResizeOrDrawFallbackFolder(Bitmap? masterJumbo, int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.Transparent);

        if (masterJumbo is not null)
        {
            g.DrawImage(masterJumbo, new Rectangle(0, 0, size, size));
            return bmp;
        }

        // Clean Windows-yellow folder fallback if running on a minimal server core SKU
        using var tabBrush = new SolidBrush(Color.FromArgb(255, 234, 179, 8));
        using var frontBrush = new SolidBrush(Color.FromArgb(255, 250, 204, 21));
        g.FillRectangle(tabBrush, size * 0.08f, size * 0.16f, size * 0.36f, size * 0.16f);
        g.FillRectangle(frontBrush, size * 0.08f, size * 0.26f, size * 0.84f, size * 0.58f);
        return bmp;
    }

    private static void WriteMultiSizeIco(string icoPath, List<(int Size, byte[] PngBytes)> frames)
    {
        using FileStream fs = File.Create(icoPath);
        using var bw = new BinaryWriter(fs);

        bw.Write((ushort)0);
        bw.Write((ushort)1);
        bw.Write((ushort)frames.Count);

        int dataOffset = 6 + (16 * frames.Count);
        foreach (var (size, png) in frames)
        {
            byte dim = size >= 256 ? (byte)0 : (byte)size;
            bw.Write(dim);
            bw.Write(dim);
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((ushort)1);
            bw.Write((ushort)32);
            bw.Write((uint)png.Length);
            bw.Write((uint)dataOffset);
            dataOffset += png.Length;
        }

        foreach (var (_, png) in frames)
        {
            bw.Write(png);
        }
    }

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
        [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        [PreserveSig] int Draw(IntPtr pimldp);
        [PreserveSig] int Remove(int i);
        [PreserveSig] int GetIcon(int i, int flags, out IntPtr picon);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList? ppv);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hObject, int nCount, out BITMAP lpObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbmp,
        uint uStartScan,
        uint cScanLines,
        [Out] byte[] lpvBits,
        ref BITMAPINFO lpbmi,
        uint uUsage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
