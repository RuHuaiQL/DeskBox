Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class SysDiag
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
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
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

[SysDiag]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$dataDir = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 2
$p.Refresh()
if ($p.HasExited) { Write-Output ("START_EXITED=" + $p.ExitCode); exit 1 }

function Get-AppInfos { [SysDiag]::Get([uint32]$p.Id) }
function Get-Ball { Get-AppInfos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -lt 200 } | Select-Object -First 1 }
function Get-Panel { Get-AppInfos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1 }

function Click-Ball($button) {
    $b = Get-Ball
    if ($b -eq $null) { return $false }
    [SysDiag]::SetCursorPos($b.Left + [int]($b.Width / 2), $b.Top + [int]($b.Height / 2)) | Out-Null
    Start-Sleep -Milliseconds 100
    if ($button -eq 'right') {
        [SysDiag]::mouse_event([SysDiag]::RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [SysDiag]::mouse_event([SysDiag]::RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    } else {
        [SysDiag]::mouse_event([SysDiag]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [SysDiag]::mouse_event([SysDiag]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
    return $true
}

# 打开面板
Click-Ball 'left' | Out-Null
Start-Sleep -Milliseconds 900
$panel = Get-Panel
if ($panel -eq $null -or -not $panel.Visible) { Write-Output 'PANEL_NOT_OPEN'; exit 2 }
Write-Output ("PANEL_INITIAL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)

# 1. 单实例
$second = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 2
$second.Refresh()
$count = (Get-Process DeskBox -ErrorAction SilentlyContinue | Measure-Object).Count
Write-Output ("SINGLE_INSTANCE secondExited=" + $second.HasExited + " processCount=" + $count)
if (-not $second.HasExited) { $second | Stop-Process -Force }

# 2. 拖拽悬浮球
$ball = Get-Ball
$startLeft = $ball.Left
$startTop = $ball.Top
$cx = $ball.Left + [int]($ball.Width / 2)
$cy = $ball.Top + [int]($ball.Height / 2)
[SysDiag]::SetCursorPos($cx, $cy) | Out-Null
Start-Sleep -Milliseconds 150
[SysDiag]::mouse_event([SysDiag]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 100
for ($i = 1; $i -le 6; $i++) {
    [SysDiag]::SetCursorPos($cx, $cy - $i * 30) | Out-Null
    Start-Sleep -Milliseconds 70
}
[SysDiag]::mouse_event([SysDiag]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1000
$ball2 = Get-Ball
$panel2 = Get-Panel
$settings = Get-Content (Join-Path $dataDir 'settings.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
Write-Output ("DRAG ballTop " + $startTop + " -> " + $ball2.Top + " left=" + $ball2.Left + " ratio=" + $settings.ballTopRatio)
if ($panel2 -ne $null) { Write-Output ("DRAG panelTop=" + $panel2.Top + " visible=" + $panel2.Visible) }

# 3. 全屏自动隐藏
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
$form.WindowState = [System.Windows.Forms.FormWindowState]::Normal
$form.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$form.TopMost = $true
$form.BackColor = [System.Drawing.Color]::Black
$script:form = $form
$script:appPid = $p.Id
$script:during = $null
$script:probe = New-Object System.Windows.Forms.Timer
$script:probe.Interval = 1200
$script:probe.Add_Tick({
    $script:probe.Stop()
    $infos = [SysDiag]::Get([uint32]$script:appPid)
    $b = $infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -lt 200 } | Select-Object -First 1
    $pnl = $infos | Where-Object { $_.Title -eq 'DeskBox' -and $_.Width -gt 200 } | Select-Object -First 1
    $script:during = "ballVisible=" + $(if ($b -eq $null) { 'no-window' } else { $b.Visible }) + " panelVisible=" + $(if ($pnl -eq $null) { 'no-window' } else { $pnl.Visible }) + " fg=" + [SysDiag]::GetForegroundWindow() + " form=" + $script:form.Handle
})
$script:forceTimer = New-Object System.Windows.Forms.Timer
$script:forceTimer.Interval = 400
$script:forceTimer.Add_Tick({
    [SysDiag]::SetForegroundWindow($script:form.Handle) | Out-Null
    $script:form.Activate()
})
$script:closeTimer = New-Object System.Windows.Forms.Timer
$script:closeTimer.Interval = 2400
$script:closeTimer.Add_Tick({
    $script:closeTimer.Stop()
    $script:forceTimer.Stop()
    $script:form.Close()
})
$script:probe.Start()
$script:forceTimer.Start()
$script:closeTimer.Start()
$form.ShowDialog() | Out-Null
$form.Dispose()
Start-Sleep -Milliseconds 1200
$ballAfter = Get-Ball
$panelAfter = Get-Panel
$after = "ballVisible=" + $(if ($ballAfter -eq $null) { 'no-window' } else { $ballAfter.Visible }) + " panelVisible=" + $(if ($panelAfter -eq $null) { 'no-window' } else { $panelAfter.Visible })
Write-Output ("FULLSCREEN during: " + $during)
Write-Output ("FULLSCREEN after:  " + $after)

# 4. 当前主题状态
$settingsAfter = Get-Content (Join-Path $dataDir 'settings.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
Write-Output ("THEME=" + $settingsAfter.theme)
Write-Output ("PID=" + $p.Id)
