Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class LiveDiag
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

[LiveDiag]::SetProcessDPIAware() | Out-Null

$p = Get-Process DeskBox -ErrorAction SilentlyContinue | Select-Object -First 1
if ($p -eq $null) { Write-Output 'NO_PROCESS'; exit 1 }

function Get-Infos { [LiveDiag]::Get([uint32]$p.Id) }
function Get-Ball { Get-Infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -lt 200 } | Select-Object -First 1 }
function Get-Panel { Get-Infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1 }

function Click-Ball($button) {
    $b = Get-Ball
    if ($b -eq $null) { return $false }
    [LiveDiag]::SetCursorPos($b.Left + [int]($b.Width / 2), $b.Top + [int]($b.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 100
    if ($button -eq 'right') {
        [LiveDiag]::mouse_event([LiveDiag]::RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [LiveDiag]::mouse_event([LiveDiag]::RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    } else {
        [LiveDiag]::mouse_event([LiveDiag]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [LiveDiag]::mouse_event([LiveDiag]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    return $true
}

function Send-Hotkey {
    [LiveDiag]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [LiveDiag]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [LiveDiag]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [LiveDiag]::keybd_event(0x44, 0, [LiveDiag]::KEYUP, [UIntPtr]::Zero)
    [LiveDiag]::keybd_event(0x12, 0, [LiveDiag]::KEYUP, [UIntPtr]::Zero)
    [LiveDiag]::keybd_event(0x11, 0, [LiveDiag]::KEYUP, [UIntPtr]::Zero)
}

function Save-Shot($info, $name) {
    $pad = 20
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

$panel = Get-Panel
if ($panel -eq $null -or -not $panel.Visible) {
    Click-Ball 'left' | Out-Null
    Start-Sleep -Milliseconds 900
    $panel = Get-Panel
}
if ($panel -eq $null -or -not $panel.Visible) { Write-Output 'PANEL_NOT_OPEN'; exit 2 }
Write-Output ("PANEL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)

$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$editCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::Edit)
$edit = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCond)
if ($edit -eq $null) { Write-Output 'NO_EDIT'; exit 3 }
$value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)

# 搜索
$value.SetValue('微')
Start-Sleep -Milliseconds 600
$listCond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$items = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listCond)
$names = @()
foreach ($item in $items) { $names += $item.Current.Name }
Write-Output ("SEARCH_ITEM_NAMES=" + ($names -join ' | '))
Save-Shot $panel 'search'

# 清空 + Ctrl+2 切换分类
$value.SetValue('')
Start-Sleep -Milliseconds 300
[LiveDiag]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[LiveDiag]::keybd_event(0x32, 0, 0, [UIntPtr]::Zero)
[LiveDiag]::keybd_event(0x32, 0, [LiveDiag]::KEYUP, [UIntPtr]::Zero)
[LiveDiag]::keybd_event(0x11, 0, [LiveDiag]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 600
Save-Shot $panel 'tools'

# 关闭 + 热键打开
Click-Ball 'left' | Out-Null
Start-Sleep -Milliseconds 700
$closed = Get-Panel
Write-Output ("CLOSED_VISIBLE=" + $(if ($closed -eq $null) { 'no-window' } else { $closed.Visible }))
Send-Hotkey
Start-Sleep -Milliseconds 900
$opened = Get-Panel
Write-Output ("HOTKEY_VISIBLE=" + $(if ($opened -eq $null) { 'no-window' } else { $opened.Visible }))

# 右键菜单
Click-Ball 'right' | Out-Null
Start-Sleep -Milliseconds 600
$ball = Get-Ball
if ($ball -ne $null) {
    $x = [Math]::Max(0, $ball.Left - 520)
    $y = [Math]::Max(0, $ball.Top - 260)
    $w = [Math]::Min(640, 2560 - $x)
    $h = [Math]::Min(820, 1600 - $y)
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = 'C:\Users\96549\AppData\Local\Temp\deskbox-m2-menu.png'
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

# 尝试通过 UI Automation 切换主题：跟随系统 -> 浅色 -> 深色
$desktop = [System.Windows.Automation.AutomationElement]::RootElement
function Invoke-MenuItem($name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $item = $desktop.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($item -eq $null) { return $false }
    $pattern = $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    return $true
}

$ok1 = Invoke-MenuItem '主题：跟随系统'
Start-Sleep -Milliseconds 400
if ($ok1) {
    Click-Ball 'right' | Out-Null
    Start-Sleep -Milliseconds 500
    $ok2 = Invoke-MenuItem '主题：浅色'
    Start-Sleep -Milliseconds 600
    Write-Output ("THEME_DARK_APPLIED=" + $ok2)
} else {
    Write-Output 'THEME_MENU_NOT_FOUND'
}

# 确保面板打开并截图深色
Send-Hotkey
Start-Sleep -Milliseconds 800
$panelDark = Get-Panel
if ($panelDark -ne $null -and $panelDark.Visible) { Save-Shot $panelDark 'dark' }

Write-Output ("PID=" + $p.Id)
