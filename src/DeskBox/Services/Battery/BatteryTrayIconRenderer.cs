using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskBox.Services.Battery;

/// <summary>
/// 纯 WPF 渲染高 DPI 32-bit ARGB 原生风格电池托盘图标（无需 System.Drawing / WinForms），
/// 随 Windows 任务栏深浅色自动切换前景色，支持按比例填充、低电警示与充电闪电。
/// </summary>
public static class BatteryTrayIconRenderer
{
    /// <summary>生成新的 Win32 HICON，调用方负责在不再使用时调用 DestroyIcon 释放。</summary>
    public static IntPtr CreateIcon(
        PeripheralBattery? primary,
        bool darkTaskbar,
        double dpiScale)
    {
        var scale = dpiScale <= 0 ? 1.0 : Math.Clamp(dpiScale, 1.0, 3.0);
        var size = Math.Clamp((int)Math.Round(16 * scale), 16, 64);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            RenderBatteryGlyph(dc, size, primary, darkTaskbar);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var stride = size * 4;
        var pixels = new byte[stride * size];
        rtb.CopyPixels(pixels, stride, 0);

        return CreateIconFromPbgra32(pixels, size);
    }

    private static void RenderBatteryGlyph(
        DrawingContext dc,
        int size,
        PeripheralBattery? device,
        bool darkTaskbar)
    {
        var hasBattery = device is { HasBattery: true };
        var isLow = device is { IsLow: true };
        var isCharging = device is { IsCharging: true };

        var primaryColor = isLow
            ? (darkTaskbar ? Color.FromRgb(0xFF, 0x5A, 0x5A) : Color.FromRgb(0xC4, 0x2B, 0x1C))
            : (darkTaskbar ? Color.FromRgb(0xFF, 0xFF, 0xFF) : Color.FromRgb(0x1A, 0x1A, 0x1A));

        var secondaryColor = darkTaskbar
            ? Color.FromRgb(0xC8, 0xC8, 0xC8)
            : Color.FromRgb(0x52, 0x52, 0x52);

        var accentColor = darkTaskbar
            ? Color.FromRgb(0x60, 0xCD, 0xFF)
            : Color.FromRgb(0x00, 0x5F, 0xB8);

        var primaryBrush = CreateBrush(hasBattery ? primaryColor : secondaryColor);
        var accentBrush = CreateBrush(accentColor);

        var stroke = Math.Max(1.2, Math.Round(size / 14.0));
        var nubWidth = Math.Max(1.5, Math.Round(size * 0.10));
        var marginX = Math.Max(1.0, Math.Round(size * 0.06));
        var bodyWidth = size - marginX * 2 - nubWidth - stroke * 0.5;
        var bodyHeight = Math.Round(size * 0.56);
        var bodyTop = (size - bodyHeight) / 2.0;
        var radius = Math.Max(1.5, size * 0.09);

        var outlinePen = new Pen(primaryBrush, stroke);
        outlinePen.Freeze();

        var bodyRect = new Rect(
            marginX + stroke / 2.0,
            bodyTop + stroke / 2.0,
            bodyWidth - stroke,
            bodyHeight - stroke);
        dc.DrawRoundedRectangle(null, outlinePen, bodyRect, radius, radius);

        // 电池正极凸起
        var nubHeight = Math.Round(bodyHeight * 0.42);
        var nubRect = new Rect(
            marginX + bodyWidth + stroke * 0.25,
            (size - nubHeight) / 2.0,
            nubWidth,
            nubHeight);
        dc.DrawRoundedRectangle(primaryBrush, null, nubRect, nubWidth * 0.35, nubWidth * 0.35);

        // 内部填充区
        var pad = Math.Max(1.5, stroke * 1.1);
        var innerLeft = bodyRect.Left + pad;
        var innerTop = bodyRect.Top + pad;
        var innerMaxW = Math.Max(1.0, bodyRect.Width - pad * 2);
        var innerH = Math.Max(2.0, bodyRect.Height - pad * 2);

        if (hasBattery)
        {
            var ratio = Math.Clamp(device!.Percent / 100.0, 0.0, 1.0);
            var fillW = ratio <= 0 ? 0 : Math.Max(Math.Max(1.5, size * 0.08), innerMaxW * ratio);
            var fillBrush = isCharging ? accentBrush : primaryBrush;

            if (fillW > 0)
            {
                dc.DrawRoundedRectangle(
                    fillBrush,
                    null,
                    new Rect(innerLeft, innerTop, fillW, innerH),
                    Math.Max(0.8, radius * 0.35),
                    Math.Max(0.8, radius * 0.35));
            }

            if (isCharging)
            {
                var boltBrush = CreateBrush(darkTaskbar
                    ? Color.FromRgb(0x14, 0x14, 0x14)
                    : Color.FromRgb(0xFF, 0xFF, 0xFF));
                var cx = bodyRect.Left + bodyRect.Width / 2.0;
                var cy = bodyRect.Top + bodyRect.Height / 2.0;
                var bh = bodyRect.Height * 0.56;
                var bw = bh * 0.55;
                var fig = new PathFigure(new Point(cx + bw * 0.1, cy - bh * 0.5),
                    new PathSegment[]
                    {
                        new LineSegment(new Point(cx - bw * 0.45, cy + bh * 0.06), true),
                        new LineSegment(new Point(cx - bw * 0.02, cy + bh * 0.06), true),
                        new LineSegment(new Point(cx - bw * 0.15, cy + bh * 0.5), true),
                        new LineSegment(new Point(cx + bw * 0.45, cy - bh * 0.06), true),
                        new LineSegment(new Point(cx + bw * 0.02, cy - bh * 0.06), true),
                    }, closed: true);
                var boltGeo = new PathGeometry(new[] { fig });
                boltGeo.Freeze();
                dc.DrawGeometry(boltBrush, null, boltGeo);
            }
        }
        else
        {
            // 无可读电量设备：居中短横杠
            var dashW = innerMaxW * 0.5;
            var dashH = Math.Max(1.5, stroke);
            dc.DrawRoundedRectangle(
                primaryBrush,
                null,
                new Rect(
                    bodyRect.Left + (bodyRect.Width - dashW) / 2.0,
                    bodyRect.Top + (bodyRect.Height - dashH) / 2.0,
                    dashW,
                    dashH),
                dashH / 2.0,
                dashH / 2.0);
        }
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static IntPtr CreateIconFromPbgra32(byte[] pixels, int size)
    {
        var bmi = new BITMAPV5HEADER
        {
            bV5Size = Marshal.SizeOf<BITMAPV5HEADER>(),
            bV5Width = size,
            bV5Height = -size, // top-down DIB
            bV5Planes = 1,
            bV5BitCount = 32,
            bV5Compression = 3, // BI_BITFIELDS
            bV5RedMask = 0x00FF0000,
            bV5GreenMask = 0x0000FF00,
            bV5BlueMask = 0x000000FF,
            bV5AlphaMask = 0xFF000000,
        };

        var hdc = GetDC(IntPtr.Zero);
        var colorBitmap = IntPtr.Zero;
        var maskBitmap = IntPtr.Zero;
        try
        {
            colorBitmap = CreateDIBSection(hdc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (colorBitmap == IntPtr.Zero || bits == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            Marshal.Copy(pixels, 0, bits, pixels.Length);

            maskBitmap = CreateBitmap(size, size, 1, 1, IntPtr.Zero);
            if (maskBitmap == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            var info = new ICONINFO
            {
                fIcon = true,
                xHotspot = 0,
                yHotspot = 0,
                hbmMask = maskBitmap,
                hbmColor = colorBitmap,
            };

            return CreateIconIndirect(ref info);
        }
        finally
        {
            if (colorBitmap != IntPtr.Zero)
            {
                DeleteObject(colorBitmap);
            }

            if (maskBitmap != IntPtr.Zero)
            {
                DeleteObject(maskBitmap);
            }

            if (hdc != IntPtr.Zero)
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPV5HEADER
    {
        public int bV5Size;
        public int bV5Width;
        public int bV5Height;
        public short bV5Planes;
        public short bV5BitCount;
        public int bV5Compression;
        public int bV5SizeImage;
        public int bV5XPelsPerMeter;
        public int bV5YPelsPerMeter;
        public int bV5ClrUsed;
        public int bV5ClrImportant;
        public uint bV5RedMask;
        public uint bV5GreenMask;
        public uint bV5BlueMask;
        public uint bV5AlphaMask;
        public uint bV5CSType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)]
        public int[]? bV5Endpoints;
        public uint bV5GammaRed;
        public uint bV5GammaGreen;
        public uint bV5GammaBlue;
        public uint bV5Intent;
        public uint bV5ProfileData;
        public uint bV5ProfileSize;
        public uint bV5Reserved;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPV5HEADER pbmi, uint usage, out IntPtr ppvBits,
        IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(
        int width, int height, uint planes, uint bitCount, IntPtr bits);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO iconInfo);

    [DllImport("user32.dll")]
    public static extern bool DestroyIcon(IntPtr hIcon);
}
