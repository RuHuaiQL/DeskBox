Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class DiagWin
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public const uint LEFTDOWN = 0x0002;
    public const uint LEFTUP = 0x0004;
    public const uint KEYUP = 0x0002;

    public struct RECT { public int Left, Top, Right, Bottom; }

    public class Info
    {
        public IntPtr Hwnd;
        public bool Visible;
        public int Left, Top, Width, Height;
        public uint Dpi;
        public string Title;
        public string Class;
    }

    public static Info[] Get(uint pid)
    {
        var list = new List<Info>();
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;

            RECT r;
            GetWindowRect(h, out r);
            if (r.Right <= r.Left) return true;

            var title = new StringBuilder(256);
            GetWindowText(h, title, 256);
            var cls = new StringBuilder(256);
            GetClassName(h, cls, 256);

            list.Add(new Info
            {
                Hwnd = h,
                Visible = IsWindowVisible(h),
                Left = r.Left,
                Top = r.Top,
                Width = r.Right - r.Left,
                Height = r.Bottom - r.Top,
                Dpi = GetDpiForWindow(h),
                Title = title.ToString(),
                Class = cls.ToString(),
            });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }

    public static string Describe(IntPtr h)
    {
        RECT r;
        GetWindowRect(h, out r);
        var title = new StringBuilder(256);
        GetWindowText(h, title, 256);
        var cls = new StringBuilder(256);
        GetClassName(h, cls, 256);
        return "hwnd=" + h + " cls=" + cls + " title=" + title +
               " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
               " dpi=" + GetDpiForWindow(h) + " visible=" + IsWindowVisible(h);
    }
}
'@

[DiagWin]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 2
$p.Refresh()
if ($p.HasExited) {
    Write-Output ("EXITED code=" + $p.ExitCode)
    exit 1
}

$all = [DiagWin]::Get([uint32]$p.Id)
$all | Where-Object { $_.Title -ne '' } |
    Format-Table Hwnd, Visible, Left, Top, Width, Height, Dpi, Title, Class -AutoSize

$ball = $all | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -lt 200 } | Select-Object -First 1
if ($ball -eq $null) {
    Write-Output 'NO_BALL'
    exit 2
}
Write-Output ("BALL visible=" + $ball.Visible + " rect=" + $ball.Left + "," + $ball.Top + " " + $ball.Width + "x" + $ball.Height)
Write-Output ("FG_BEFORE=" + [DiagWin]::Describe([DiagWin]::GetForegroundWindow()))

$cx = $ball.Left + [int]($ball.Width / 2)
$cy = $ball.Top + [int]($ball.Height / 2)
[DiagWin]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 120
[DiagWin]::mouse_event([DiagWin]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
[DiagWin]::mouse_event([DiagWin]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 900

$all2 = [DiagWin]::Get([uint32]$p.Id)
$panel = $all2 | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1
if ($panel -eq $null -or -not $panel.Visible) {
    Write-Output ('PANEL_NOT_VISIBLE after click: ' + ($panel -eq $null))
    # 尝试全局热键 Ctrl+Alt+D
    [DiagWin]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [DiagWin]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [DiagWin]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [DiagWin]::keybd_event(0x44, 0, [DiagWin]::KEYUP, [UIntPtr]::Zero)
    [DiagWin]::keybd_event(0x12, 0, [DiagWin]::KEYUP, [UIntPtr]::Zero)
    [DiagWin]::keybd_event(0x11, 0, [DiagWin]::KEYUP, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 900
    $all2 = [DiagWin]::Get([uint32]$p.Id)
    $panel = $all2 | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1
}

if ($panel -eq $null) {
    Write-Output 'NO_PANEL'
    exit 3
}

Write-Output ("PANEL visible=" + $panel.Visible + " rect=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height + " dpi=" + $panel.Dpi)
Write-Output ("FG_AFTER=" + [DiagWin]::Describe([DiagWin]::GetForegroundWindow()))

function Save-Shot($info, $name) {
    $pad = 24
    $x = [Math]::Max(0, $info.Left - $pad)
    $y = [Math]::Max(0, $info.Top - $pad)
    $w = $info.Width + $pad * 2
    $h = $info.Height + $pad * 2
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = "C:\Users\96549\AppData\Local\Temp\deskbox-m2-$name.png"
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("SHOT=" + $out)
}

Save-Shot $ball 'ball'
if ($panel.Visible) { Save-Shot $panel 'panel' }
Write-Output ("PID=" + $p.Id)
