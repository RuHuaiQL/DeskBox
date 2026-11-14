param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\DeskBox\bin\Release\net8.0-windows\win-x64\DeskBox.exe'),
    [int]$IdleSeconds = 60,
    [int]$Cycles = 20,
    [switch]$Seed
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public class Perf
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public const uint KEYUP = 0x0002;
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static bool HasBall(uint pid)
    {
        var found = false;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            RECT r;
            GetWindowRect(h, out r);
            var w = r.Right - r.Left;
            var hh = r.Bottom - r.Top;
            if (w >= 40 && w <= 200 && hh >= 40 && hh <= 200)
            {
                found = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr FindBall(uint pid)
    {
        var result = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid || !IsWindowVisible(h)) return true;
            RECT r;
            GetWindowRect(h, out r);
            var w = r.Right - r.Left;
            var hh = r.Bottom - r.Top;
            if (w >= 40 && w <= 200 && hh >= 40 && hh <= 200)
            {
                result = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
'@

function Send-OpenHotkey {
    [Perf]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x44, 0, [Perf]::KEYUP, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x12, 0, [Perf]::KEYUP, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x11, 0, [Perf]::KEYUP, [UIntPtr]::Zero)
}

function Send-Escape {
    [Perf]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
    [Perf]::keybd_event(0x1B, 0, [Perf]::KEYUP, [UIntPtr]::Zero)
}

function Get-Panel($processId) {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $nameCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DeskBox')
    $windows = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $nameCond)
    foreach ($w in $windows) {
        $r = $w.Current.BoundingRectangle
        if ($r.Width -gt 500) { return $w }
    }
    return $null
}

function Snapshot($process, $label) {
    $process.Refresh()
    $private = [Math]::Round($process.PrivateMemorySize64 / 1MB, 1)
    $ws = [Math]::Round($process.WorkingSet64 / 1MB, 1)
    $cpu = [Math]::Round($process.TotalProcessorTime.TotalSeconds, 3)
    Write-Host ("{0,-12} private={1,5}MB ws={2,6}MB cpu={3}s" -f $label, $private, $ws, $cpu)
    return @{ Private = $private; WS = $ws; CPU = $cpu }
}

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

if ($Seed) {
    $data = Join-Path (Split-Path $Exe) 'data'
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'm4-seed-library.json') (Join-Path $data 'library.json') -Force
    $settings = [pscustomobject]@{
        schemaVersion = 1
        theme = 'system'
        ballTopRatio = 0.46
        autoStart = $false
        hideBallInFullscreen = $true
        firstRunCompleted = $true
        systemToolsSeeded = $true
        hotkeyEnabled = $true
        hotkeyModifiers = 3
        hotkeyKey = 68
        desktopIconsHidden = $false
    }
    $settings | ConvertTo-Json | Set-Content -Path (Join-Path $data 'settings.json') -Encoding UTF8
    Write-Output ('SEEDED=' + $data)
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $Exe -PassThru
while (-not [Perf]::HasBall([uint32]$p.Id) -and $sw.ElapsedMilliseconds -lt 8000) {
    Start-Sleep -Milliseconds 40
}
$cold = $sw.ElapsedMilliseconds
Write-Output ("COLD_START=" + $cold + "ms")

Start-Sleep -Seconds 5
$ball = Snapshot $p 'BALL'

$t0 = $p.TotalProcessorTime.TotalSeconds
Start-Sleep -Seconds $IdleSeconds
$p.Refresh()
$idleCpu = $p.TotalProcessorTime.TotalSeconds - $t0
Write-Output ("IDLE_{0}s cpu={1}s" -f $IdleSeconds, [Math]::Round($idleCpu, 3))

Send-OpenHotkey
Start-Sleep -Milliseconds 1500
$panel = Get-Panel $p.Id
$panelInfo = Snapshot $p 'PANEL'

if ($panel -ne $null) {
    $idCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SettingsButton')
    $settingsButton = $panel.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $idCond)
    if ($settingsButton -ne $null) {
        $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1500
        $settingsInfo = Snapshot $p 'SETTINGS'
        $t1 = $p.TotalProcessorTime.TotalSeconds
        Start-Sleep -Seconds 5
        $p.Refresh()
        Write-Output ("SETTINGS_IDLE_5s cpu=" + [Math]::Round($p.TotalProcessorTime.TotalSeconds - $t1, 3))
        Send-Escape
        Start-Sleep -Milliseconds 500
    }
}

# 收起面板，做开合循环
Send-OpenHotkey
Start-Sleep -Milliseconds 700
$beforeCycles = Snapshot $p 'BEFORE_LOOP'

for ($i = 0; $i -lt $Cycles; $i++) {
    Send-OpenHotkey
    Start-Sleep -Milliseconds 500
    Send-OpenHotkey
    Start-Sleep -Milliseconds 500
}

Start-Sleep -Seconds 4
$afterCycles = Snapshot $p 'AFTER_LOOP'
Write-Output ("LOOP_DELTA private=" + [Math]::Round($afterCycles.Private - $beforeCycles.Private, 1) +
              "MB ws=" + [Math]::Round($afterCycles.WS - $beforeCycles.WS, 1) + "MB cycles=" + $Cycles)

Write-Output ('PID=' + $p.Id)
