$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class UiUrl
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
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
}
'@

[UiUrl]::SetProcessDPIAware() | Out-Null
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
    $out = Join-Path $shotDir ('deskbox-url-' + $name + '.png')
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Send-Hotkey {
    [UiUrl]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [UiUrl]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [UiUrl]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [UiUrl]::keybd_event(0x44, 0, [UiUrl]::KEYUP, [UIntPtr]::Zero)
    [UiUrl]::keybd_event(0x12, 0, [UiUrl]::KEYUP, [UIntPtr]::Zero)
    [UiUrl]::keybd_event(0x11, 0, [UiUrl]::KEYUP, [UIntPtr]::Zero)
}

$exe = 'C:\Develop\DeskBox\dist\DeskBox.exe'
if (-not (Get-Process DeskBox -ErrorAction SilentlyContinue)) {
    Start-Process -FilePath $exe | Out-Null
    Start-Sleep -Seconds 4
}

$p = Get-Process DeskBox | Select-Object -First 1
Write-Output ('PID=' + $p.Id)

[UiUrl]::SetCursorPos(80, 80) | Out-Null
Send-Hotkey
Start-Sleep -Milliseconds 1400

$panel = [UiUrl]::Get([uint32]$p.Id) |
    Where-Object { $_.Visible -and $_.Width -gt 500 } |
    Select-Object -First 1
if ($null -eq $panel) { Write-Output 'PANEL_NOT_FOUND'; exit 2 }
Write-Output ('PANEL=' + $panel.Left + ',' + $panel.Top + ' ' + $panel.Width + 'x' + $panel.Height)

$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)
$tabsHost = Find-ById $root 'CategoryTabs'
$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$tabs = $tabsHost.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
Write-Output ('TABS=' + (($tabs | ForEach-Object { $_.Current.Name }) -join ','))

for ($i = 0; $i -lt $tabs.Count; $i++) {
    $tab = $tabs[$i]
    $name = $tab.Current.Name -replace '[\\/:*?"<>|]', '_'
    try {
        $select = $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $select.Select()
    } catch {
        $r = $tab.Current.BoundingRectangle
        [UiUrl]::SetCursorPos([int]($r.Left + $r.Width / 2), [int]($r.Top + $r.Height / 2)) | Out-Null
        Start-Sleep -Milliseconds 100
        [UiUrl]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        [UiUrl]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 700
    Save-Shot $panel ('tab-' + $i + '-' + $name)
}

Send-Hotkey
Start-Sleep -Milliseconds 700
[UiUrl]::SetCursorPos(80, 80) | Out-Null
Write-Output 'DONE'
