$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class Ui8
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint flags; }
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
            list.Add(new Info { Hwnd = h, Visible = IsWindowVisible(h), Left = r.Left, Top = r.Top, Width = r.Right - r.Left, Height = r.Bottom - r.Top });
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
}
'@

[Ui8]::SetProcessDPIAware() | Out-Null
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$libraryPath = Join-Path $data 'library.json'
$settingsPath = Join-Path $data 'settings.json'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'

function Send-Hotkey {
    [Ui8]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x44, 0, [Ui8]::KEYUP, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x12, 0, [Ui8]::KEYUP, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x11, 0, [Ui8]::KEYUP, [UIntPtr]::Zero)
}

function Send-Escape {
    [Ui8]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
    [Ui8]::keybd_event(0x1B, 0, [Ui8]::KEYUP, [UIntPtr]::Zero)
}

function Get-Panel($processId) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DeskBox')
    $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($w in $wins) {
        $r = $w.Current.BoundingRectangle
        if ($r.Width -gt 500 -and -not $w.Current.IsOffscreen) { return $w }
    }
    return $null
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Select-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Set-Text-El($element, $value) {
    $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
}

function Save-Shot($panel, $name) {
    $r = $panel.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width + 32), ([int]$r.Height + 32)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X - 16, [int]$r.Y - 16, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ("deskbox-m8-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

function Get-Ball($processId) {
    return [Ui8]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Width -ge 40 -and $_.Width -le 200 } |
        Select-Object -First 1
}

function Start-App {
    Start-Process -FilePath $exe | Out-Null
    Start-Sleep -Seconds 4
    return Get-Process DeskBox | Select-Object -First 1
}

function Write-Seed($hideFullscreen, $theme) {
    Copy-Item 'C:\Develop\DeskBox\tools\m4-seed-library.json' $libraryPath -Force
    $settings = [pscustomobject]@{
        schemaVersion = 1
        theme = $theme
        customForeground = '#E8E8F0'
        customBackground = '#101018'
        ballEdge = 'right'
        ballTopRatio = 0.46
        autoStart = $false
        hideBallInFullscreen = $hideFullscreen
        firstRunCompleted = $true
        systemToolsSeeded = $true
        hotkeyEnabled = $true
        hotkeyModifiers = 3
        hotkeyKey = 68
        desktopIconsHidden = $false
    }
    $settings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8
}

# ---------- 1. 自定义主题与取色器 ----------
Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
Write-Seed $false 'light'

$p = Start-App
Send-Hotkey
Start-Sleep -Milliseconds 1200
$panel = Get-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND'; exit 1 }

$settingsButton = Find-ById $panel 'SettingsButton'
Invoke-El $settingsButton
Start-Sleep -Milliseconds 900
$custom = Find-ById $panel 'ThemeCustomRadio'
if ($custom -ne $null) { Select-El $custom; Start-Sleep -Milliseconds 700 }
$bgButton = Find-ById $panel 'CustomBackgroundButton'
if ($bgButton -eq $null) { Write-Output 'CUSTOM_PANEL_NOT_FOUND'; exit 2 }
Invoke-El $bgButton
Start-Sleep -Milliseconds 800
$hex = Find-ById $panel 'PickerHexBox'
$ok = Find-ById $panel 'PickerOkButton'
if ($hex -eq $null -or $ok -eq $null) { Write-Output 'PICKER_NOT_FOUND'; exit 3 }
Set-Text-El $hex '#2B1B3A'
Start-Sleep -Milliseconds 300
Invoke-El $ok
Start-Sleep -Milliseconds 900
Save-Shot $panel 'custom-settings'

$settings = Get-Content -Raw $settingsPath | ConvertFrom-Json
Write-Output ("CHECK 自定义主题=" + ($settings.theme -eq 'custom'))
Write-Output ("CHECK 取色写入=" + ($settings.customBackground -eq '#2B1B3A'))

# 重启验证持久化
Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
$p = Start-App
Send-Hotkey
Start-Sleep -Milliseconds 1200
$panel = Get-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND_AFTER_RESTART'; exit 4 }
Save-Shot $panel 'custom-panel'
$settings = Get-Content -Raw $settingsPath | ConvertFrom-Json
Write-Output ("CHECK 自定义颜色持久化=" + ($settings.theme -eq 'custom' -and $settings.customBackground -eq '#2B1B3A'))
Send-Hotkey
Start-Sleep -Milliseconds 700

# ---------- 2. 95% 工作区覆盖 ----------
Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
Write-Seed $true 'dark'
$p = Start-App

$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$form.Bounds = New-Object System.Drawing.Rectangle(100, 100, 420, 300)
$form.ShowInTaskbar = $false
$form.Show()
$form.Activate()
Start-Sleep -Milliseconds 400
[Ui8]::SetForegroundWindow($form.Handle) | Out-Null
if ([Ui8]::GetForegroundWindow() -ne $form.Handle) {
    [Ui8]::SetCursorPos(300, 250) | Out-Null
    [Ui8]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    [Ui8]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 400
}

$work = [Ui8]::WorkArea($form.Handle)
Start-Sleep -Seconds 2
Write-Output ("CHECK 小窗口球可见=" + ((Get-Ball $p.Id) -ne $null))

$form.Bounds = New-Object System.Drawing.Rectangle(
    $work.Left, $work.Top, [int](($work.Right - $work.Left) * 0.94), ($work.Bottom - $work.Top))
Start-Sleep -Seconds 2
Write-Output ("CHECK 94% 球可见=" + ((Get-Ball $p.Id) -ne $null))

$form.Bounds = New-Object System.Drawing.Rectangle(
    $work.Left, $work.Top, [int](($work.Right - $work.Left) * 0.96), ($work.Bottom - $work.Top))
Start-Sleep -Seconds 2
Write-Output ("CHECK 96% 球隐藏=" + ((Get-Ball $p.Id) -eq $null))

$form.Bounds = New-Object System.Drawing.Rectangle(100, 100, 420, 300)
Start-Sleep -Seconds 5
Write-Output ("CHECK 缩小后恢复=" + ((Get-Ball $p.Id) -ne $null))
$form.Close()
$form.Dispose()
Start-Sleep -Seconds 1

$max = New-Object System.Windows.Forms.Form
$max.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::Sizable
$max.WindowState = [System.Windows.Forms.FormWindowState]::Maximized
$max.ShowInTaskbar = $false
$max.Show()
$max.Activate()
[Ui8]::SetForegroundWindow($max.Handle) | Out-Null
Start-Sleep -Seconds 2
Write-Output ("CHECK 最大化隐藏=" + ((Get-Ball $p.Id) -eq $null))
$max.Close()
$max.Dispose()

$proc = Get-Process -Id $p.Id
Write-Output ("MEM ball private=" + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) +
              "MB ws=" + [Math]::Round($proc.WorkingSet64 / 1MB, 1) + "MB")
Write-Output ('PID=' + $p.Id)
