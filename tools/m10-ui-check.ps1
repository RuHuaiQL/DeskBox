$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class Ui10
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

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
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            RECT r; GetWindowRect(h, out r);
            if (r.Right <= r.Left) return true;
            list.Add(new Info { Hwnd=h, Visible=IsWindowVisible(h), Left=r.Left, Top=r.Top,
                Width=r.Right-r.Left, Height=r.Bottom-r.Top });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
'@

[Ui10]::SetProcessDPIAware() | Out-Null
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$libraryPath = Join-Path $data 'library.json'
$settingsPath = Join-Path $data 'settings.json'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'
$temp = Join-Path $env:TEMP ('DeskBoxM10UI_' + [Guid]::NewGuid().ToString('N').Substring(0, 8))

function Send-Hotkey {
    [Ui10]::keybd_event(0x11,0,0,[UIntPtr]::Zero); [Ui10]::keybd_event(0x12,0,0,[UIntPtr]::Zero)
    [Ui10]::keybd_event(0x44,0,0,[UIntPtr]::Zero); [Ui10]::keybd_event(0x44,0,[Ui10]::KEYUP,[UIntPtr]::Zero)
    [Ui10]::keybd_event(0x12,0,[Ui10]::KEYUP,[UIntPtr]::Zero); [Ui10]::keybd_event(0x11,0,[Ui10]::KEYUP,[UIntPtr]::Zero)
}
function Click-At($x, $y) {
    [Ui10]::SetCursorPos([int]$x, [int]$y) | Out-Null
    Start-Sleep -Milliseconds 150
    [Ui10]::mouse_event(0x0002,0,0,0,[UIntPtr]::Zero)
    [Ui10]::mouse_event(0x0004,0,0,0,[UIntPtr]::Zero)
}
function Find-ById($root, $id) {
    $c = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}
function Get-Panel {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $c = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DeskBox')
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $c)) {
        if ($w.Current.BoundingRectangle.Width -gt 500 -and -not $w.Current.IsOffscreen) { return $w }
    }
    return $null
}
function Get-Bar($processId) {
    return [Ui10]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Width -ge 40 -and $_.Width -le 400 -and $_.Height -ge 20 -and $_.Height -le 90 } |
        Select-Object -First 1
}
function Get-Popup($processId) {
    return [Ui10]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Width -ge 400 -and $_.Height -ge 120 } |
        Select-Object -First 1
}
function Save-Shot($info, $name) {
    $pad=16
    $bmp = New-Object System.Drawing.Bitmap ($info.Width + $pad*2), ($info.Height + $pad*2)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($info.Left-$pad, $info.Top-$pad, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ('deskbox-m10-' + $name + '.png')
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}
function Read-Settings { Get-Content -Raw $settingsPath | ConvertFrom-Json }
function Save-Settings($settings) { $settings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8 }

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700

New-Item -ItemType Directory -Path $data -Force | Out-Null
Copy-Item 'C:\Develop\DeskBox\tools\m4-seed-library.json' $libraryPath -Force
$settings = [pscustomobject]@{
    schemaVersion = 1
    theme = 'dark'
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
    peripheralBatteryEnabled = $true
    peripheralBatteryMaxTaskbarItems = 2
    peripheralBatteryPollIntervalSeconds = 60
}
Save-Settings $settings

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

# 任务栏自动隐藏时，把鼠标移到屏幕底部唤出。
[Ui10]::SetCursorPos(1280, 1599) | Out-Null
Start-Sleep -Seconds 5

$bar = Get-Bar $p.Id
Write-Output ('CHECK 任务栏电量条=' + ($null -ne $bar))
if ($bar -eq $null) { Write-Output 'BAR_NOT_FOUND'; exit 2 }
Write-Output ('BAR=' + $bar.Left + ',' + $bar.Top + ' ' + $bar.Width + 'x' + $bar.Height)
Save-Shot $bar 'bar'

# 点击电量条 -> 详情弹窗
Click-At ($bar.Left + $bar.Width/2) ($bar.Top + $bar.Height/2)
Start-Sleep -Milliseconds 1200
$popup = Get-Popup $p.Id
Write-Output ('CHECK 详情弹窗=' + ($null -ne $popup))
if ($popup -ne $null) {
    Write-Output ('POPUP=' + $popup.Left + ',' + $popup.Top + ' ' + $popup.Width + 'x' + $popup.Height)
    Save-Shot $popup 'popup'
    Click-At ($bar.Left + $bar.Width/2) ($bar.Top + $bar.Height/2)
    Start-Sleep -Milliseconds 900
    Write-Output ('CHECK 再次点击关闭弹窗=' + ($null -eq (Get-Popup $p.Id)))
}

# 设置页开关：关闭后电量条消失，再开启恢复
Send-Hotkey
Start-Sleep -Milliseconds 1300
$panel = Get-Panel
Write-Output ('CHECK 面板=' + ($null -ne $panel))
if ($panel -ne $null) {
    $settingsButton = Find-ById $panel 'SettingsButton'
    $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 700
    $toggle = Find-ById $panel 'BatteryToggle'
    Write-Output ('CHECK 设置开关=' + ($null -ne $toggle))
    if ($toggle -ne $null) {
        $r = $toggle.Current.BoundingRectangle
        Click-At ($r.X + $r.Width/2) ($r.Y + $r.Height/2)
        Start-Sleep -Milliseconds 1200
        Write-Output ('CHECK 关闭后设置=false=' + ((Read-Settings).peripheralBatteryEnabled -eq $false))
        Write-Output ('CHECK 关闭后电量条隐藏=' + ($null -eq (Get-Bar $p.Id)))
        $pr=$panel.Current.BoundingRectangle
        $pi=[pscustomobject]@{Left=[int]$pr.X;Top=[int]$pr.Y;Width=[int]$pr.Width;Height=[int]$pr.Height}
        Save-Shot $pi 'settings'
        $r = $toggle.Current.BoundingRectangle
        Click-At ($r.X + $r.Width/2) ($r.Y + $r.Height/2)
        Start-Sleep -Milliseconds 1500
        Write-Output ('CHECK 重新开启=' + ((Read-Settings).peripheralBatteryEnabled -eq $true))
        [Ui10]::SetCursorPos(1280, 1599) | Out-Null
        Start-Sleep -Seconds 8
        Write-Output ('CHECK 重新开启后电量条=' + ($null -ne (Get-Bar $p.Id)))
    }
    Send-Hotkey
    Start-Sleep -Milliseconds 500
}

# 自动隐藏任务栏：滑出后电量条隐藏，滑入后恢复
[Ui10]::SetCursorPos(640, 400) | Out-Null
$sw = [Diagnostics.Stopwatch]::StartNew()
while (($null -ne (Get-Bar $p.Id)) -and $sw.ElapsedMilliseconds -lt 3000) {
    Start-Sleep -Milliseconds 50
}
Write-Output ('CHECK 任务栏隐藏时电量条隐藏=' + ($null -eq (Get-Bar $p.Id)))
[Ui10]::SetCursorPos(1280, 1599) | Out-Null
$sw.Restart()
while (($null -eq (Get-Bar $p.Id)) -and $sw.ElapsedMilliseconds -lt 3000) {
    Start-Sleep -Milliseconds 50
}
Write-Output ('CHECK 任务栏恢复时电量条恢复=' + ($null -ne (Get-Bar $p.Id)))

# 全屏窗口：电量条隐藏，关闭后恢复
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$form.WindowState = [System.Windows.Forms.FormWindowState]::Maximized
$form.TopMost = $true
$form.Show()
Start-Sleep -Seconds 3
Write-Output ('INFO 全屏时电量条=' + ($null -ne (Get-Bar $p.Id)))
$form.Close()
$form.Dispose()
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Ui10Fg { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); }
"@
$small = New-Object System.Windows.Forms.Form
$small.Text = 'DeskBox battery restore check'
$small.Size = New-Object System.Drawing.Size 420, 260
$small.StartPosition = [System.Windows.Forms.FormStartPosition]::CenterScreen
$small.Show()
[Ui10Fg]::SetForegroundWindow($small.Handle) | Out-Null
[Ui10]::SetCursorPos(1280, 1599) | Out-Null
Start-Sleep -Seconds 4
Write-Output ('CHECK 退出全屏恢复=' + ($null -ne (Get-Bar $p.Id)))
$small.Close()
$small.Dispose()

$proc = Get-Process -Id $p.Id
Write-Output ('MEM private=' + [Math]::Round($proc.PrivateMemorySize64/1MB,1) +
              ' handles=' + $proc.HandleCount)
Write-Output ('PID=' + $p.Id)
Write-Output 'DONE'
