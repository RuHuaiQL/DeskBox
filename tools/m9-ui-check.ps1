$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class Ui9
{
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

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
            var title = new System.Text.StringBuilder(256);
            GetWindowText(h, title, 256);
            list.Add(new Info { Hwnd = h, Visible = IsWindowVisible(h), Left = r.Left, Top = r.Top,
                Width = r.Right - r.Left, Height = r.Bottom - r.Top, Title = title.ToString() });
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
'@

[Ui9]::SetProcessDPIAware() | Out-Null
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'
$libraryPath = Join-Path $data 'library.json'
$settingsPath = Join-Path $data 'settings.json'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'
$tempDir = Join-Path $env:TEMP ('DeskBoxM9UI_' + [Guid]::NewGuid().ToString('N').Substring(0, 8))

function Send-Hotkey {
    [Ui9]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x44, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x12, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x11, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
}

function Send-CtrlV {
    [Ui9]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x56, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x56, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x11, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
}

function Send-Escape {
    [Ui9]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
    [Ui9]::keybd_event(0x1B, 0, [Ui9]::KEYUP, [UIntPtr]::Zero)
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

function Get-Panel {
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

function Save-Shot($element, $name) {
    $r = $element.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width + 32), ([int]$r.Height + 32)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X - 16, [int]$r.Y - 16, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ('deskbox-m9-' + $name + '.png')
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ('SHOT=' + $out)
}

function Read-Library {
    return Get-Content -Raw $libraryPath | ConvertFrom-Json
}

function Count-Items($root) {
    $list = Find-ById $root 'ItemsList'
    if ($null -eq $list) { return -1 }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    return $list.FindAll([System.Windows.Automation.TreeScope]::Children, $cond).Count
}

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
    hotkeyEnabled = $true
    hotkeyModifiers = 3
    hotkeyKey = 68
    desktopIconsHidden = $false
}
$settings | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

New-Item -ItemType Directory -Path $tempDir -Force | Out-Null
$pdf = Join-Path $tempDir '粘贴测试.pdf'
Set-Content -Path $pdf -Value 'deskbox m9' -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

# ---------- 1. 自动补加系统工具 ----------
$lib = Read-Library
$sysCategory = $lib.categories | Where-Object { $_.name -eq '系统工具' }
$sysItems = @($lib.items | Where-Object { $_.categoryId -eq 'c_system_tools' })
$saved = Get-Content -Raw $settingsPath | ConvertFrom-Json
Write-Output ('CHECK 系统工具分类=' + ($null -ne $sysCategory))
Write-Output ('CHECK 系统工具条目=' + $sysItems.Count)
Write-Output ('CHECK 系统工具在末尾=' + ($lib.categories[-1].name -eq '系统工具'))
Write-Output ('CHECK 播种标记=' + ($saved.systemToolsSeeded -eq $true))
Write-Output ('CHECK 条目全为引用=' + (@($sysItems | Where-Object {
    $_.storedFile -eq '' -and $_.targetPath -and (Test-Path -LiteralPath $_.targetPath) }).Count -eq $sysItems.Count))

[Ui9]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Send-Hotkey
Start-Sleep -Milliseconds 1400
$panel = Get-Panel
if ($null -eq $panel) { Write-Output 'PANEL_NOT_FOUND'; exit 2 }

$tabsHost = Find-ById $panel 'CategoryTabs'
$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
    [System.Windows.Automation.ControlType]::ListItem)
$tabs = $tabsHost.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
$sysTab = $tabs | Where-Object { $_.Current.Name -eq '系统工具' } | Select-Object -First 1
Write-Output ('CHECK 系统工具标签=' + ($null -ne $sysTab))
if ($null -ne $sysTab) {
    $sysTab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 700
    Write-Output ('CHECK 系统工具网格条目=' + (Count-Items $panel))
    Save-Shot $panel 'system-tools'
}

# ---------- 2. 剪贴板粘贴（搜索框聚焦也应导入） ----------
$search = Find-ById $panel 'SearchBox'
if ($null -ne $search) { $search.SetFocus() }
$files = New-Object System.Collections.Specialized.StringCollection
[void]$files.Add($pdf)
[System.Windows.Forms.Clipboard]::SetFileDropList($files)
Send-CtrlV
Start-Sleep -Milliseconds 1200

$lib = Read-Library
$pasted = $lib.items | Where-Object { $_.targetPath -eq $pdf } | Select-Object -First 1
Write-Output ('CHECK 粘贴条目存在=' + ($null -ne $pasted))
Write-Output ('CHECK 粘贴为引用=' + ($null -ne $pasted -and $pasted.storedFile -eq '' -and $pasted.kind -eq 'file'))
Write-Output ('CHECK 原文件保留=' + (Test-Path -LiteralPath $pdf))
$countAfterFirst = @($lib.items).Count
Save-Shot $panel 'after-paste'

Send-CtrlV
Start-Sleep -Milliseconds 900
$lib = Read-Library
Write-Output ('CHECK 重复粘贴未重复=' + (@($lib.items).Count -eq $countAfterFirst))

# ---------- 3. 添加文件按钮与菜单 ----------
$addButton = Find-ById $panel 'AddPathButton'
Write-Output ('CHECK 添加文件按钮=' + ($null -ne $addButton))
if ($null -ne $addButton) {
    $addButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 700
    $menuFile = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) '添加文件…'
    $menuFolder = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) '添加文件夹…'
    Write-Output ('CHECK 添加菜单=' + ($null -ne $menuFile -and $null -ne $menuFolder))
    Save-Shot $panel 'add-menu'

    if ($null -ne $menuFile) {
        $menuFile.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1200
        $dialog = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) '添加文件'
        Write-Output ('CHECK 文件选择对话框=' + ($null -ne $dialog))
        if ($null -ne $dialog) { Save-Shot $dialog 'file-dialog' }
        Send-Escape
        Start-Sleep -Milliseconds 800
        Write-Output ('CHECK 对话框关闭后面板仍在=' + ($null -ne (Get-Panel)))
    } else {
        Send-Escape
        Start-Sleep -Milliseconds 400
    }
}

# ---------- 4. 空区域右键菜单 ----------
$items = Find-ById $panel 'ItemsList'
if ($null -ne $items) {
    $r = $items.Current.BoundingRectangle
    $x = [int]($r.X + $r.Width / 2)
    $y = [int]($r.Y + $r.Height - 40)
    $sig = @'
using System;
using System.Runtime.InteropServices;
public class Ui9Mouse {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
}
'@
    Add-Type -TypeDefinition $sig
    [Ui9Mouse]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 150
    [Ui9Mouse]::mouse_event(0x0008, 0, 0, 0, [UIntPtr]::Zero)
    [Ui9Mouse]::mouse_event(0x0010, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 700
    $pasteMenu = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) '粘贴'
    Write-Output ('CHECK 空区域右键菜单=' + ($null -ne $pasteMenu))
    Save-Shot $panel 'empty-menu'
    Send-Escape
    Start-Sleep -Milliseconds 400
}

# ---------- 5. 导入向导「只建立引用」选项 ----------
$importButton = Find-ById $panel 'ImportButton'
if ($null -ne $importButton) {
    $importButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 1200
    $wizard = Find-ByName ([System.Windows.Automation.AutomationElement]::RootElement) '导入桌面项目'
    $refCheck = Find-ById ([System.Windows.Automation.AutomationElement]::RootElement) 'ReferenceOnlyCheck'
    Write-Output ('CHECK 导入向导=' + ($null -ne $wizard))
    Write-Output ('CHECK 只建立引用选项=' + ($null -ne $refCheck))
    if ($null -ne $wizard) { Save-Shot $wizard 'import-wizard' }
    $skip = Find-ById ([System.Windows.Automation.AutomationElement]::RootElement) 'SkipButton'
    if ($null -ne $skip) {
        $skip.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 900
    }
}

Send-Hotkey
Start-Sleep -Milliseconds 600
$proc = Get-Process -Id $p.Id
Write-Output ('MEM private=' + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) +
              ' ws=' + [Math]::Round($proc.WorkingSet64 / 1MB, 1))
Write-Output ('PID=' + $p.Id)
Write-Output 'DONE'
