$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class Ui5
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
    public const uint WHEEL = 0x0800;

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

public class Tray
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

[Ui5]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$settingsPath = Join-Path $data 'settings.json'
$libraryPath = Join-Path $data 'library.json'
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
    $out = Join-Path $shotDir ("deskbox-m5-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByName($root, $name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Select-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Toggle-El($element) {
    $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
}

function Read-Settings {
    return Get-Content -Raw $settingsPath | ConvertFrom-Json
}

function Click-At($x, $y) {
    [Ui5]::SetCursorPos([int]$x, [int]$y) | Out-Null
    Start-Sleep -Milliseconds 120
    [Ui5]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
    [Ui5]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
}

function Send-Key($vk) {
    [Ui5]::keybd_event([byte]$vk, 0, 0, [UIntPtr]::Zero)
    [Ui5]::keybd_event([byte]$vk, 0, [Ui5]::KEYUP, [UIntPtr]::Zero)
}

function Send-HotkeyChord($vk, $ctrl, $alt, $shift) {
    if ($ctrl) { [Ui5]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero) }
    if ($alt) { [Ui5]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero) }
    if ($shift) { [Ui5]::keybd_event(0x10, 0, 0, [UIntPtr]::Zero) }
    [Ui5]::keybd_event([byte]$vk, 0, 0, [UIntPtr]::Zero)
    [Ui5]::keybd_event([byte]$vk, 0, [Ui5]::KEYUP, [UIntPtr]::Zero)
    if ($shift) { [Ui5]::keybd_event(0x10, 0, [Ui5]::KEYUP, [UIntPtr]::Zero) }
    if ($alt) { [Ui5]::keybd_event(0x12, 0, [Ui5]::KEYUP, [UIntPtr]::Zero) }
    if ($ctrl) { [Ui5]::keybd_event(0x11, 0, [Ui5]::KEYUP, [UIntPtr]::Zero) }
}

function Get-Panel($processId) {
    return [Ui5]::Get([uint32]$processId) |
        Where-Object { $_.Visible -and $_.Title -eq 'DeskBox' -and $_.Width -gt 500 } |
        Select-Object -First 1
}

function Open-Panel($processId) {
    Send-HotkeyChord 0x44 $true $true $false
    Start-Sleep -Milliseconds 1000
    return Get-Panel $processId
}

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

Copy-Item 'C:\Develop\DeskBox\tools\m4-seed-library.json' $libraryPath -Force
$seedSettings = [pscustomobject]@{
    schemaVersion = 1
    theme = 'system'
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
$seedSettings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

$panel = Open-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND'; exit 2 }
Write-Output ("PANEL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)

$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$settingsButton = Find-ById $root 'SettingsButton'
if ($settingsButton -eq $null) { Write-Output 'SETTINGS_BUTTON_NOT_FOUND'; exit 3 }
Invoke-El $settingsButton
Start-Sleep -Milliseconds 900
Save-Shot $panel 'settings'

$appearance = Find-ByName $root '外观'
Write-Output ("CHECK 设置页打开=" + ($appearance -ne $null))

# ---------- 主题 ----------
$dark = Find-ById $root 'ThemeDarkRadio'
if ($dark -ne $null) {
    Select-El $dark
    Start-Sleep -Milliseconds 800
    Save-Shot $panel 'settings-dark'
    $s = Read-Settings
    Write-Output ("CHECK 深色主题=" + ($s.theme -eq 'dark'))
}

$system = Find-ById $root 'ThemeSystemRadio'
if ($system -ne $null) {
    Select-El $system
    Start-Sleep -Milliseconds 700
    $s = Read-Settings
    Write-Output ("CHECK 跟随系统=" + ($s.theme -eq 'system'))
}

# ---------- 热键重绑定 ----------
$chord = Find-ById $root 'HotkeyChord'
Write-Output ("HOTKEY_LABEL=" + $chord.Current.Name)
$change = Find-ById $root 'HotkeyChangeButton'
if ($change -ne $null) {
    Invoke-El $change
    Start-Sleep -Milliseconds 400
    Send-HotkeyChord 0x78 $true $false $true
    Start-Sleep -Milliseconds 700
    $s = Read-Settings
    Write-Output ("CHECK 热键改为 Ctrl+Shift+F9=" + ($s.hotkeyKey -eq 120 -and $s.hotkeyModifiers -eq 6))
    $chord = Find-ById $root 'HotkeyChord'
    Write-Output ("HOTKEY_LABEL_NEW=" + $chord.Current.Name)
} else {
    Write-Output 'CHECK 热键改为 Ctrl+Shift+F9=NO_BUTTON'
}

# Esc 关闭设置，再验证新热键能收起/展开面板
Send-Key 0x1B
Start-Sleep -Milliseconds 600
$afterEsc = Find-ById $root 'SettingsBackButton'
Write-Output ("CHECK Esc 关闭设置=" + ($afterEsc -eq $null))

Send-HotkeyChord 0x78 $true $false $true
Start-Sleep -Milliseconds 900
$hidden = Get-Panel $p.Id
Write-Output ("CHECK 新热键收起面板=" + ($hidden -eq $null))

# 此时热键是 Ctrl+Shift+F9，用它重新展开
Send-HotkeyChord 0x78 $true $false $true
Start-Sleep -Milliseconds 1000
$panel = Get-Panel $p.Id
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND_AFTER_HOTKEY'; exit 4 }
$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$settingsButton = Find-ById $root 'SettingsButton'
Invoke-El $settingsButton
Start-Sleep -Milliseconds 800

# 恢复默认热键
$change = Find-ById $root 'HotkeyChangeButton'
if ($change -ne $null) {
    Invoke-El $change
    Start-Sleep -Milliseconds 400
    Send-HotkeyChord 0x44 $true $true $false
    Start-Sleep -Milliseconds 700
    $s = Read-Settings
    Write-Output ("CHECK 恢复 Ctrl+Alt+D=" + ($s.hotkeyKey -eq 68 -and $s.hotkeyModifiers -eq 3))
    $chord = Find-ById $root 'HotkeyChord'
    Write-Output ("HOTKEY_LABEL_RESTORED=" + $chord.Current.Name)
}

# ---------- 开机自启 ----------
$runValue = $null
try {
    $runValue = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DeskBox -ErrorAction Stop).DeskBox
} catch {
    $runValue = $null
}

$auto = Find-ById $root 'AutoStartToggle'
if ($auto -ne $null -and [string]::IsNullOrEmpty($runValue)) {
    $r = $auto.Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2)
    Start-Sleep -Milliseconds 1200
    $reg = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DeskBox -ErrorAction SilentlyContinue).DeskBox
    Write-Output ("CHECK 自启注册表开启=" + (-not [string]::IsNullOrEmpty($reg)))
    $s = Read-Settings
    Write-Output ("CHECK 自启配置开启=" + ($s.autoStart -eq $true))

    $r = $auto.Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2)
    Start-Sleep -Milliseconds 1200
    $reg = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name DeskBox -ErrorAction SilentlyContinue).DeskBox
    Write-Output ("CHECK 自启注册表关闭=" + ([string]::IsNullOrEmpty($reg)))
    $s = Read-Settings
    Write-Output ("CHECK 自启配置关闭=" + ($s.autoStart -eq $false))
} else {
    Write-Output 'CHECK 自启测试=SKIPPED (existing registry entry)'
}

# ---------- 数据目录 ----------
$dataText = Find-ById $root 'DataPathText'
Write-Output ("CHECK 数据目录显示=" + ($dataText -ne $null -and $dataText.Current.Name -like '*\data'))

# ---------- 托盘图标 ----------
$ball = [Ui5]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Width -lt 200 } | Select-Object -First 1
if ($ball -ne $null) {
    Write-Output ("TRAY_RECT=" + [Tray]::Query($ball.Hwnd))
}

# ---------- 内存（设置页展开） ----------
$proc = Get-Process -Id $p.Id
Write-Output ("MEM settings private=" + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) +
              "MB ws=" + [Math]::Round($proc.WorkingSet64 / 1MB, 1) + "MB")

# 滚到底部截图（数据目录卡片）
[Ui5]::SetCursorPos([int]($panel.Left + $panel.Width / 2), [int]($panel.Top + $panel.Height / 2)) | Out-Null
Start-Sleep -Milliseconds 200
[Ui5]::mouse_event([Ui5]::WHEEL, 0, 0, [uint32]4294966936, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 400
[Ui5]::mouse_event([Ui5]::WHEEL, 0, 0, [uint32]4294966936, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 600
[Ui5]::SetCursorPos(60, 60) | Out-Null
Start-Sleep -Milliseconds 300
Save-Shot $panel 'settings-bottom'

# 关闭设置页，留一个干净状态
Send-Key 0x1B
Start-Sleep -Milliseconds 500
Write-Output ('PID=' + $p.Id)
