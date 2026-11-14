$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class Ui7
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    public const uint KEYUP = 0x0002;
    public struct RECT { public int Left, Top, Right, Bottom; }

    public class Info
    {
        public IntPtr Hwnd;
        public bool Visible;
        public int Left, Top, Width, Height;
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
            list.Add(new Info
            {
                Hwnd = h,
                Visible = IsWindowVisible(h),
                Left = r.Left,
                Top = r.Top,
                Width = r.Right - r.Left,
                Height = r.Bottom - r.Top,
            });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }

    public static RECT WorkArea(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info.rcWork;
    }

    public static RECT MonitorRect(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(monitor, ref info);
        return info.rcMonitor;
    }

    public static IntPtr Foreground()
    {
        return GetForegroundWindow();
    }
}
'@

[Ui7]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$libraryPath = Join-Path $data 'library.json'
$settingsPath = Join-Path $data 'settings.json'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'

function Save-Shot($info, $name) {
    $pad = 16
    $x = [Math]::Max(0, $info.Left - $pad)
    $y = [Math]::Max(0, $info.Top - $pad)
    $w = $info.Width + $pad * 2
    $h = $info.Height + $pad * 2
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ("deskbox-m7-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Get-ListItems($root, $listId) {
    $list = Find-ById $root $listId
    if ($list -eq $null) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    return $list.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Send-Hotkey {
    [Ui7]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ui7]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Ui7]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [Ui7]::keybd_event(0x44, 0, [Ui7]::KEYUP, [UIntPtr]::Zero)
    [Ui7]::keybd_event(0x12, 0, [Ui7]::KEYUP, [UIntPtr]::Zero)
    [Ui7]::keybd_event(0x11, 0, [Ui7]::KEYUP, [UIntPtr]::Zero)
}

function Get-Ball($processId) {
    return [Ui7]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Width -ge 40 -and $_.Width -le 200 } |
        Select-Object -First 1
}

function Get-Panel($processId) {
    return [Ui7]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Width -gt 500 } |
        Select-Object -First 1
}

function Drag-FromTo($x1, $y1, $x2, $y2) {
    [Ui7]::SetCursorPos([int]$x1, [int]$y1) | Out-Null
    Start-Sleep -Milliseconds 200
    [Ui7]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 200
    for ($i = 1; $i -le 16; $i++) {
        $x = [int]($x1 + ($x2 - $x1) * $i / 16)
        $y = [int]($y1 + ($y2 - $y1) * $i / 16)
        [Ui7]::SetCursorPos($x, $y) | Out-Null
        Start-Sleep -Milliseconds 30
    }
    Start-Sleep -Milliseconds 250
    [Ui7]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 800
}

function Read-Categories {
    $lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
    return (($lib.categories | Sort-Object order | ForEach-Object { $_.name }) -join ',')
}

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700

Copy-Item 'C:\Develop\DeskBox\tools\m4-seed-library.json' $libraryPath -Force
$settings = [pscustomobject]@{
    schemaVersion = 1
    theme = 'system'
    ballEdge = 'right'
    ballTopRatio = 0.46
    autoStart = $false
    hideBallInFullscreen = $false
    firstRunCompleted = $true
    systemToolsSeeded = $true
    hotkeyEnabled = $true
    hotkeyModifiers = 3
    hotkeyKey = 68
    desktopIconsHidden = $false
}
$settings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

[Ui7]::SetCursorPos(80, 80) | Out-Null
Start-Sleep -Milliseconds 300

# ---------- 1. 四边停靠 ----------
$ball = Get-Ball $p.Id
if ($ball -eq $null) { Write-Output 'BALL_NOT_FOUND'; exit 2 }
$work = [Ui7]::WorkArea($ball.Hwnd)
Write-Output ("WORK=" + $work.Left + "," + $work.Top + " " + ($work.Right-$work.Left) + "x" + ($work.Bottom-$work.Top))

$targets = @(
    @{ Edge = 'left';   X = 220;  Y = 700 },
    @{ Edge = 'top';    X = 1280; Y = 120 },
    @{ Edge = 'bottom'; X = 1280; Y = 1500 },
    @{ Edge = 'right';  X = 2400; Y = 700 }
)

foreach ($t in $targets) {
    $ball = Get-Ball $p.Id
    if ($ball -eq $null) { Write-Output ('BALL_LOST_' + $t.Edge); exit 3 }
    Drag-FromTo ($ball.Left + $ball.Width / 2) ($ball.Top + $ball.Height / 2) $t.X $t.Y

    $ball = Get-Ball $p.Id
    $settings = Get-Content -Raw $settingsPath | ConvertFrom-Json
    $flush = $false
    switch ($t.Edge) {
        'left'   { $flush = [Math]::Abs($ball.Left - $work.Left) -le 1 }
        'right'  { $flush = [Math]::Abs(($ball.Left + $ball.Width) - $work.Right) -le 1 }
        'top'    { $flush = [Math]::Abs($ball.Top - $work.Top) -le 1 }
        'bottom' { $flush = [Math]::Abs(($ball.Top + $ball.Height) - $work.Bottom) -le 1 }
    }
    Write-Output ("CHECK 停靠 " + $t.Edge + "=" + ($settings.ballEdge -eq $t.Edge) + " flush=" + $flush +
                  " ball=" + $ball.Left + "," + $ball.Top + " " + $ball.Width + "x" + $ball.Height)

    Send-Hotkey
    Start-Sleep -Milliseconds 1100
    $panel = Get-Panel $p.Id
    if ($panel -ne $null) {
        $ball = Get-Ball $p.Id
        $sideOk = $false
        switch ($t.Edge) {
            'left'   { $sideOk = $panel.Left -gt ($ball.Left + $ball.Width) }
            'right'  { $sideOk = ($panel.Left + $panel.Width) -lt $ball.Left }
            'top'    { $sideOk = $panel.Top -gt ($ball.Top + $ball.Height) }
            'bottom' { $sideOk = ($panel.Top + $panel.Height) -lt $ball.Top }
        }
        Write-Output ("CHECK 面板方向 " + $t.Edge + "=" + $sideOk + " panel=" + $panel.Left + "," + $panel.Top)
        Save-Shot $panel ('edge-' + $t.Edge)
        Send-Hotkey
        Start-Sleep -Milliseconds 700
    } else {
        Write-Output ("CHECK 面板方向 " + $t.Edge + "=NO_PANEL")
    }

    [Ui7]::SetCursorPos(80, 80) | Out-Null
    Start-Sleep -Milliseconds 300
}

# ---------- 2. 分类拖动排序 ----------
Send-Hotkey
Start-Sleep -Milliseconds 1100
$panel = Get-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND_FOR_TABS'; exit 4 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$before = Read-Categories
Write-Output ('TABS_BEFORE=' + $before)

$tabs = Get-ListItems $root 'CategoryTabs'
if ($tabs.Count -ge 2) {
    $a = $tabs[1].Current.BoundingRectangle
    $b = $tabs[2].Current.BoundingRectangle
    Drag-FromTo ($a.Left + $a.Width / 2) ($a.Top + $a.Height / 2) ($b.Left + $b.Width - 10) ($b.Top + $b.Height / 2)
    Start-Sleep -Milliseconds 900
    $after = Read-Categories
    Write-Output ('TABS_AFTER=' + $after)
    Write-Output ('CHECK 分类拖动排序=' + ($after -ne $before))
    Save-Shot $panel 'tabs-reordered'
} else {
    Write-Output 'CHECK 分类拖动排序=NOT_ENOUGH_TABS'
}

Send-Hotkey
Start-Sleep -Milliseconds 700
[Ui7]::SetCursorPos(80, 80) | Out-Null
Start-Sleep -Milliseconds 300

# 95% 全屏规则在 tools/m8-ui-check.ps1 中单独验证（需要 hideBallInFullscreen=true）。

$proc = Get-Process -Id $p.Id
Write-Output ("MEM private=" + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) +
              " ws=" + [Math]::Round($proc.WorkingSet64 / 1MB, 1))
Write-Output ('PID=' + $p.Id)
