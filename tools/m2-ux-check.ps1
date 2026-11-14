Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class UxDiag
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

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

[UxDiag]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 2
$p.Refresh()
if ($p.HasExited) { Write-Output ("EXITED " + $p.ExitCode); exit 1 }

function Get-Infos { [UxDiag]::Get([uint32]$p.Id) }
function Get-Ball { Get-Infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -lt 200 } | Select-Object -First 1 }
function Get-Panel { Get-Infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1 }

function Click-Ball($button) {
    $b = Get-Ball
    if ($b -eq $null) { return $false }
    $cx = $b.Left + [int]($b.Width / 2)
    $cy = $b.Top + [int]($b.Height / 2)
    [UxDiag]::SetCursorPos($cx, $cy) | Out-Null
    Start-Sleep -Milliseconds 100
    if ($button -eq 'right') {
        [UxDiag]::mouse_event([UxDiag]::RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [UxDiag]::mouse_event([UxDiag]::RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    } else {
        [UxDiag]::mouse_event([UxDiag]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [UxDiag]::mouse_event([UxDiag]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    return $true
}

function Save-Shot($info, $name, $padLeft, $padTop, $padRight, $padBottom) {
    $x = [Math]::Max(0, $info.Left - $padLeft)
    $y = [Math]::Max(0, $info.Top - $padTop)
    $w = $info.Width + $padLeft + $padRight
    $h = $info.Height + $padTop + $padBottom
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = "C:\Users\96549\AppData\Local\Temp\deskbox-m2-$name.png"
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("SHOT=" + $out)
}

# 1. 打开面板
Click-Ball 'left' | Out-Null
Start-Sleep -Milliseconds 900
$panel = Get-Panel
if ($panel -eq $null -or -not $panel.Visible) { Write-Output 'PANEL_NOT_VISIBLE'; exit 2 }
Write-Output ("PANEL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)
Save-Shot $panel 'panel-04' 20 20 20 20

# 2. UI Automation：搜索
$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$editCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Edit)
$edit = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCond)
if ($edit -eq $null) { Write-Output 'NO_EDIT'; exit 3 }
$value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
$value.SetValue('微')
Start-Sleep -Milliseconds 600

$listCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$items = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listCond)
$names = @()
foreach ($item in $items) { $names += $item.Current.Name }
Write-Output ("SEARCH_ITEMS=" + ($names -join ' | '))
Save-Shot $panel 'search' 20 20 20 20

# 3. 清空搜索 + Ctrl+2 切分类
$value.SetValue('')
Start-Sleep -Milliseconds 300
[UxDiag]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x32, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x32, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x11, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 500
Save-Shot $panel 'tools' 20 20 20 20

# 4. 关闭面板（点球），再用热键打开
Click-Ball 'left' | Out-Null
Start-Sleep -Milliseconds 700
$afterClose = Get-Panel
Write-Output ("AFTER_CLOSE_VISIBLE=" + $(if ($afterClose -eq $null) { 'no-window' } else { $afterClose.Visible }))

[UxDiag]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x44, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x12, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x11, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 900
$afterHotkey = Get-Panel
Write-Output ("AFTER_HOTKEY_VISIBLE=" + $(if ($afterHotkey -eq $null) { 'no-window' } else { $afterHotkey.Visible }))

# 5. 右键菜单
Click-Ball 'right' | Out-Null
Start-Sleep -Milliseconds 600
$ball = Get-Ball
if ($ball -ne $null) {
    $bmpW = 620
    $bmpH = 760
    $x = [Math]::Max(0, $ball.Left - 520)
    $y = [Math]::Max(0, $ball.Top - 260)
    $bmp = New-Object System.Drawing.Bitmap $bmpW, $bmpH
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = 'C:\Users\96549\AppData\Local\Temp\deskbox-m2-menu.png'
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

[UxDiag]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
[UxDiag]::keybd_event(0x1B, 0, [UxDiag]::KEYUP, [UIntPtr]::Zero)
Write-Output ("PID=" + $p.Id)
