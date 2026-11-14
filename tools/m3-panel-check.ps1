Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class Pnl3
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    public const uint LEFTDOWN = 0x0002;
    public const uint LEFTUP = 0x0004;
    public const uint RIGHTDOWN = 0x0008;
    public const uint RIGHTUP = 0x0010;
    public const uint KEYUP = 0x0002;

    public struct RECT { public int Left, Top, Right, Bottom; }

    public class Info
    {
        public IntPtr Hwnd;
        public bool Visible;
        public int Left, Top, Width, Height;
        public string Title;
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
            list.Add(new Info
            {
                Hwnd = h,
                Visible = IsWindowVisible(h),
                Left = r.Left,
                Top = r.Top,
                Width = r.Right - r.Left,
                Height = r.Bottom - r.Top,
                Title = title.ToString(),
            });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
'@

[Pnl3]::SetProcessDPIAware() | Out-Null

$p = Get-Process DeskBox -ErrorAction SilentlyContinue | Select-Object -First 1
if ($p -eq $null) { Write-Output 'NO_PROCESS'; exit 1 }

function Get-Panel {
    [Pnl3]::Get([uint32]$p.Id) |
        Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 -and $_.Visible } |
        Select-Object -First 1
}

function Save-Shot($info, $name) {
    $pad = 16
    $x = [Math]::Max(0, $info.Left - $pad)
    $y = [Math]::Max(0, $info.Top - $pad)
    $w = $info.Width + $pad * 2
    $h = $info.Height + $pad * 2
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = "C:\Users\96549\AppData\Local\Temp\deskbox-m3-$name.png"
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("SHOT=" + $out)
}

$panel = Get-Panel
if ($panel -eq $null) {
    Write-Output 'PANEL_NOT_VISIBLE'
    exit 2
}
Write-Output ("PANEL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)

$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$editCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Edit)
$edit = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCond)
if ($edit -eq $null) { Write-Output 'NO_EDIT'; exit 3 }
$value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)

# 搜索
$value.SetValue('命令')
Start-Sleep -Milliseconds 700
Save-Shot $panel 'search-command'
$value.SetValue('')
Start-Sleep -Milliseconds 300

# Ctrl+2 → 工具
[Pnl3]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x32, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x32, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x11, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1000
Save-Shot $panel 'tools'

# Ctrl+3 → 游戏
[Pnl3]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x33, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x33, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x11, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1000
Save-Shot $panel 'games'

# Ctrl+1 → 常用
[Pnl3]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x31, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x31, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x11, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 500

# 右键第一项
$cx = $panel.Left + 128
$cy = $panel.Top + 255
[Pnl3]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 120
[Pnl3]::mouse_event([Pnl3]::RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
[Pnl3]::mouse_event([Pnl3]::RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 700

$x = [Math]::Max(0, $panel.Left - 100)
$y = [Math]::Max(0, $panel.Top + 180)
$w = 720
$h = 560
$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
$out = 'C:\Users\96549\AppData\Local\Temp\deskbox-m3-item-menu.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
Write-Output ('SHOT=' + $out)

[Pnl3]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
[Pnl3]::keybd_event(0x1B, 0, [Pnl3]::KEYUP, [UIntPtr]::Zero)
Write-Output ('PID=' + $p.Id)
