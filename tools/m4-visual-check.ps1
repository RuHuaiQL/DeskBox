$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class V4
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
    public const uint WHEEL = 0x0800;
    public const uint KEYUP = 0x0002;
    public struct RECT { public int Left, Top, Right, Bottom; }
    public class Info { public IntPtr Hwnd; public bool Visible; public int Left, Top, Width, Height; public string Title; }
    public static Info[] Get(uint pid)
    {
        var list = new List<Info>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            RECT r; GetWindowRect(h, out r);
            var t = new StringBuilder(256); GetWindowText(h, t, 256);
            list.Add(new Info { Hwnd=h, Visible=IsWindowVisible(h), Left=r.Left, Top=r.Top, Width=r.Right-r.Left, Height=r.Bottom-r.Top, Title=t.ToString() });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
'@
[V4]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'
$notepad = 'C:\Windows\System32\notepad.exe'

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

$categories = @('常用', '工具', '游戏', '工作', '学习', '影音', '系统', '其他')
$catObjects = @()
for ($i = 0; $i -lt $categories.Count; $i++) {
    $catObjects += [pscustomobject]@{ id = "c_$i"; name = $categories[$i]; order = $i }
}

$items = @()
for ($i = 1; $i -le 20; $i++) {
    $items += [pscustomobject]@{
        id = "p$i"
        categoryId = 'c_0'
        displayName = ('程序{0:D2}' -f $i)
        storedFile = ''
        kind = 'exe'
        originalDesktopPath = ''
        originalFileName = ('程序{0:D2}.lnk' -f $i)
        targetPath = $notepad
        iconFile = $null
        isMissing = $false
        addedUtc = '2026-10-20T00:00:00Z'
        order = ($i - 1)
    }
}

$doc = [pscustomobject]@{ schemaVersion = 1; categories = $catObjects; items = $items }
$doc | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $data 'library.json') -Encoding UTF8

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
}
$settings | ConvertTo-Json | Set-Content -Path (Join-Path $data 'settings.json') -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4

[V4]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[V4]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
[V4]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
[V4]::keybd_event(0x44, 0, [V4]::KEYUP, [UIntPtr]::Zero)
[V4]::keybd_event(0x12, 0, [V4]::KEYUP, [UIntPtr]::Zero)
[V4]::keybd_event(0x11, 0, [V4]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1200

$panel = [V4]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Title -eq 'DeskBox' -and $_.Width -gt 500 } | Select-Object -First 1
if ($panel -eq $null) { Write-Output 'PANEL_NOT_FOUND'; exit 1 }

[V4]::SetCursorPos(60, 60) | Out-Null
Start-Sleep -Milliseconds 500

function Save-Shot($name) {
    $pad = 16
    $x = [Math]::Max(0, $panel.Left - $pad)
    $y = [Math]::Max(0, $panel.Top - $pad)
    $w = $panel.Width + $pad * 2
    $h = $panel.Height + $pad * 2
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ("deskbox-m4-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

Save-Shot 'many-items'

# 滚轮滚动
[V4]::SetCursorPos([int]($panel.Left + $panel.Width / 2), [int]($panel.Top + $panel.Height / 2)) | Out-Null
Start-Sleep -Milliseconds 200
[V4]::mouse_event([V4]::WHEEL, 0, 0, [uint32]4294967176, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 300
[V4]::mouse_event([V4]::WHEEL, 0, 0, [uint32]4294967176, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 600
[V4]::SetCursorPos(60, 60) | Out-Null
Start-Sleep -Milliseconds 300
Save-Shot 'scrolled'

$proc = Get-Process -Id $p.Id
Write-Output ("MEM private=" + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) + "MB ws=" +
              [Math]::Round($proc.WorkingSet64 / 1MB, 1) + "MB")
Write-Output ('PID=' + $p.Id)
