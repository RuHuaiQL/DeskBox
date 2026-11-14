$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class Ex5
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

public class Tray5
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NOTIFYICONIDENTIFIER
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("shell32.dll")]
    static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT rect);

    public static string Query(IntPtr hwnd)
    {
        var id = new NOTIFYICONIDENTIFIER
        {
            cbSize = Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = hwnd,
            uID = 1,
            guidItem = Guid.Empty,
        };

        RECT rect;
        var hr = Shell_NotifyIconGetRect(ref id, out rect);
        return hr == 0
            ? string.Format("OK {0},{1} {2}x{3}", rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
            : "HRESULT=0x" + hr.ToString("X8");
    }
}
'@

[Ex5]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$settingsPath = Join-Path $data 'settings.json'
$statePath = Join-Path $env:TEMP 'deskbox-icon-state.txt'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Click-At($x, $y) {
    [Ex5]::SetCursorPos([int]$x, [int]$y) | Out-Null
    Start-Sleep -Milliseconds 150
    [Ex5]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    [Ex5]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
}

function Send-HotkeyDefault {
    [Ex5]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ex5]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Ex5]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [Ex5]::keybd_event(0x44, 0, [Ex5]::KEYUP, [UIntPtr]::Zero)
    [Ex5]::keybd_event(0x12, 0, [Ex5]::KEYUP, [UIntPtr]::Zero)
    [Ex5]::keybd_event(0x11, 0, [Ex5]::KEYUP, [UIntPtr]::Zero)
}

function Get-Panel($processId) {
    return [Ex5]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Title -eq 'DeskBox' -and $_.Width -gt 500 } |
        Select-Object -First 1
}

function Get-IconState {
    if (Test-Path $statePath) { Remove-Item $statePath -Force }
    $proc = Start-Process -FilePath $exe -ArgumentList '--icon-state' -PassThru -Wait
    $content = Get-Content -Raw $statePath
    if ($content -match 'visible=(true|false|unknown)') {
        return $Matches[1]
    }
    return 'unknown'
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
    $out = Join-Path $shotDir ("deskbox-m5-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

$initial = Get-IconState
Write-Output ('INITIAL_VISIBLE=' + $initial)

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
$settings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

Send-HotkeyDefault
Start-Sleep -Milliseconds 1000
$panel = Get-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND'; exit 2 }

$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$settingsButton = Find-ById $root 'SettingsButton'
Invoke-El $settingsButton
Start-Sleep -Milliseconds 900

$toggle = Find-ById $root 'IconsToggle'
if ($toggle -eq $null) { Write-Output 'ICONS_TOGGLE_NOT_FOUND'; exit 3 }

function Toggle-Icons {
    $r = $toggle.Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2)
    Start-Sleep -Milliseconds 2200
}

# 第一次点击：如果当前是隐藏则先显示；如果当前是显示则直接隐藏。
Toggle-Icons
$afterFirst = Get-IconState
$config = Get-Content -Raw $settingsPath | ConvertFrom-Json
Write-Output ('AFTER_FIRST=' + $afterFirst + ' flag=' + $config.desktopIconsHidden)

if ($initial -eq 'false') {
    # 初始隐藏：第一次点击应变为显示，且 flag=false
    Write-Output ("CHECK 图标已显示=" + ($afterFirst -eq 'true'))
    Write-Output ("CHECK 显示后 flag=false=" + ($config.desktopIconsHidden -eq $false))
} else {
    Write-Output ("CHECK 图标已隐藏=" + ($afterFirst -eq 'false'))
    Write-Output ("CHECK 隐藏后 flag=true=" + ($config.desktopIconsHidden -eq $true))
}

# 确保最终状态为隐藏，且 flag=true，用于 Explorer 重启测试
if ($afterFirst -eq 'true') {
    Toggle-Icons
    $hiddenState = Get-IconState
    $config = Get-Content -Raw $settingsPath | ConvertFrom-Json
    Write-Output ("CHECK 再次隐藏=" + ($hiddenState -eq 'false'))
    Write-Output ("CHECK 隐藏 flag=true=" + ($config.desktopIconsHidden -eq $true))
} else {
    if (-not $config.desktopIconsHidden) {
        Write-Output 'WARN: 状态隐藏但 flag=false，重启测试可能不触发'
    }
}

Save-Shot $panel 'icons-hidden'

# ---------- 重启 Explorer ----------
Write-Output 'RESTARTING_EXPLORER'
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 1500
if ((Get-Process explorer -ErrorAction SilentlyContinue) -eq $null) {
    Start-Process explorer.exe
}
Start-Sleep -Seconds 8

$explorer = Get-Process explorer -ErrorAction SilentlyContinue
Write-Output ("CHECK Explorer 已恢复=" + ($explorer -ne $null))

$afterRestart = 'unknown'
for ($i = 0; $i -lt 6 -and $afterRestart -eq 'unknown'; $i++) {
    $afterRestart = Get-IconState
    if ($afterRestart -eq 'unknown') { Start-Sleep -Seconds 1 }
}
Write-Output ('AFTER_RESTART=' + $afterRestart)
Write-Output ("CHECK Explorer 重启后图标仍隐藏=" + ($afterRestart -eq 'false'))

$alive = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
Write-Output ("CHECK DeskBox 仍在运行=" + ($alive -ne $null))

$ball = [Ex5]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Width -lt 200 } | Select-Object -First 1
if ($ball -ne $null) {
    Write-Output ("TRAY_RECT_AFTER_RESTART=" + [Tray5]::Query($ball.Hwnd))
}

Start-Sleep -Milliseconds 500
Save-Shot $panel 'after-explorer-restart'

# 恢复初始状态
if ($initial -eq 'true') {
    Toggle-Icons
    $restored = Get-IconState
    Write-Output ("CHECK 恢复为显示=" + ($restored -eq 'true'))
} else {
    Write-Output 'RESTORE=保持隐藏（初始状态）'
}

Write-Output ('PID=' + $p.Id)
