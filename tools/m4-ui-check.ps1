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

public class Ui4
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

[Ui4]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$libraryPath = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data\library.json'
$shotDir = 'C:\Users\96549\AppData\Local\Temp'
$script:shotIndex = 0

function Save-Shot($info, $name) {
    $pad = 16
    $x = [Math]::Max(0, $info.Left - $pad)
    $y = [Math]::Max(0, $info.Top - $pad)
    $w = $info.Width + $pad * 2
    $h = $info.Height + $pad * 2
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ("deskbox-m4-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("SHOT=" + $out)
}

function Save-RectShot($left, $top, $width, $height, $name) {
    $bmp = New-Object System.Drawing.Bitmap $width, $height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($left, $top, 0, 0, $bmp.Size)
    $out = Join-Path $shotDir ("deskbox-m4-" + $name + ".png")
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("SHOT=" + $out)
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

function Set-Text($element, $value) {
    $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($value)
}

function Send-Key($vk) {
    [Ui4]::keybd_event([byte]$vk, 0, 0, [UIntPtr]::Zero)
    [Ui4]::keybd_event([byte]$vk, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
}

function Send-Ctrl($vk) {
    [Ui4]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [Ui4]::keybd_event([byte]$vk, 0, 0, [UIntPtr]::Zero)
    [Ui4]::keybd_event([byte]$vk, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
    [Ui4]::keybd_event(0x11, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
}

function Click-At($x, $y, $right) {
    [Ui4]::SetCursorPos([int]$x, [int]$y) | Out-Null
    Start-Sleep -Milliseconds 120
    if ($right) {
        [Ui4]::mouse_event([Ui4]::RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [Ui4]::mouse_event([Ui4]::RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    } else {
        [Ui4]::mouse_event([Ui4]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
        [Ui4]::mouse_event([Ui4]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    }
}

function Drag-FromTo($x1, $y1, $x2, $y2) {
    [Ui4]::SetCursorPos([int]$x1, [int]$y1) | Out-Null
    Start-Sleep -Milliseconds 150
    [Ui4]::mouse_event([Ui4]::LEFTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 150
    for ($i = 1; $i -le 12; $i++) {
        $x = [int]($x1 + ($x2 - $x1) * $i / 12)
        $y = [int]($y1 + ($y2 - $y1) * $i / 12)
        [Ui4]::SetCursorPos($x, $y) | Out-Null
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 250
    [Ui4]::mouse_event([Ui4]::LEFTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

function Get-ListItems($root, $listId) {
    $list = Find-ById $root $listId
    if ($list -eq $null) { return @() }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    return $list.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
}

function Get-CommonNames {
    $lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
    return (($lib.items | Where-Object { $_.categoryId -eq 'c_common' } |
             Sort-Object order | ForEach-Object { $_.displayName }) -join ',')
}

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

# 每次测试都从同一份样例库开始（仅引用系统程序，不移动任何用户文件）。
Copy-Item 'C:\Develop\DeskBox\tools\m4-seed-library.json' $libraryPath -Force

$settingsSeed = [pscustomobject]@{
    schemaVersion = 1
    theme = 'system'
    customForeground = '#E8E8F0'
    customBackground = '#101018'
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
$settingsSeed | ConvertTo-Json | Set-Content -Path (Join-Path (Split-Path $libraryPath) 'settings.json') -Encoding UTF8

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

$ball = [Ui4]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Width -gt 40 -and $_.Width -lt 200 } |
        Select-Object -First 1
if ($ball -eq $null) { Write-Output 'BALL_NOT_FOUND'; exit 2 }

# 通过全局热键打开面板（点击悬浮球在脚本环境里可能抢不到前台）。
[Ui4]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
[Ui4]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
[Ui4]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
[Ui4]::keybd_event(0x44, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
[Ui4]::keybd_event(0x12, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
[Ui4]::keybd_event(0x11, 0, [Ui4]::KEYUP, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1200

$panel = [Ui4]::Get([uint32]$p.Id) |
         Where-Object { $_.Visible -and $_.Title -eq 'DeskBox' -and $_.Width -gt 500 } |
         Select-Object -First 1
if ($panel -eq $null) {
    Write-Output 'PANEL_NOT_FOUND'
    [Ui4]::Get([uint32]$p.Id) | Format-Table Visible, Left, Top, Width, Height, Title -AutoSize
    exit 3
}

Write-Output ("PANEL=" + $panel.Left + "," + $panel.Top + " " + $panel.Width + "x" + $panel.Height)
Save-Shot $panel 'overview'
$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$panel.Hwnd)

# ---------- 1. 新建分类 ----------
Send-Ctrl 0x4E
Start-Sleep -Milliseconds 700
Save-Shot $panel 'prompt-new-category'
$input = Find-ById $root 'PromptInput'
if ($input -ne $null) {
    Set-Text $input '工作'
}
$ok = Find-ById $root 'PromptOk'
if ($ok -eq $null) { Write-Output 'PROMPT_OK_NOT_FOUND'; exit 4 }
Invoke-El $ok
Start-Sleep -Milliseconds 900
Save-Shot $panel 'category-created'

$lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
$created = ($lib.categories | Where-Object { $_.name -eq '工作' }) -ne $null
Write-Output ("CHECK 新建分类=" + $created)
$emptyState = Find-ByName $root '这个分类还是空的'
Write-Output ("CHECK 新分类空状态=" + ($emptyState -ne $null))

# ---------- 2. 重命名条目 ----------
Send-Ctrl 0x31
Start-Sleep -Milliseconds 500
Send-Key 0x28
Start-Sleep -Milliseconds 300
Send-Key 0x71
Start-Sleep -Milliseconds 700
Save-Shot $panel 'prompt-rename-item'
$input = Find-ById $root 'PromptInput'
if ($input -ne $null) { Set-Text $input '我的记事本' }
$ok = Find-ById $root 'PromptOk'
if ($ok -ne $null) { Invoke-El $ok }
Start-Sleep -Milliseconds 900
Save-Shot $panel 'item-renamed'

$lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
$itemRenamed = ($lib.items | Where-Object { $_.displayName -eq '我的记事本' }) -ne $null
Write-Output ("CHECK 条目重命名=" + $itemRenamed)

# ---------- 3. 右键移动条目 ----------
$listItems = Get-ListItems $root 'ItemsList'
if ($listItems.Count -lt 2) { Write-Output 'LIST_ITEMS_MISSING'; exit 5 }
$target = $listItems[1]
$r = $target.Current.BoundingRectangle
Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2) $true
Start-Sleep -Milliseconds 700
Save-RectShot ([int]($panel.Left - 40)) ([int]($panel.Top + 120)) 520 560 'item-menu'

$moveItem = $null
$rootElement = [System.Windows.Automation.AutomationElement]::RootElement
$all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::MenuItem)))
foreach ($m in $all) {
    if ($m.Current.Name -like '*移动到*工具*') { $moveItem = $m; break }
}
if ($moveItem -ne $null) {
    Invoke-El $moveItem
    Start-Sleep -Milliseconds 900
    Write-Output 'CHECK 移动菜单=INVOKED'
} else {
    Write-Output 'CHECK 移动菜单=NOT_FOUND'
    Send-Key 0x1B
}
Save-RectShot ([int]($panel.Left - 40)) ([int]($panel.Top + 120)) 520 560 'after-move'

$lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
$calc = $lib.items | Where-Object { $_.displayName -eq '计算器' }
Write-Output ("CHECK 跨分类移动=" + ($calc.categoryId -eq 'c_tools'))

# ---------- 4. 重命名分类 ----------
Send-Ctrl 0x32
Start-Sleep -Milliseconds 600
$tabs = Get-ListItems $root 'CategoryTabs'
$toolsTab = $null
foreach ($tab in $tabs) {
    if ($tab.Current.Name -eq '工具') { $toolsTab = $tab; break }
}
if ($toolsTab -ne $null) {
    $r = $toolsTab.Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2) $true
    Start-Sleep -Milliseconds 600
    Save-RectShot ([int]($panel.Left - 20)) ([int]($panel.Top)) 480 260 'tab-menu'

    $renameMenu = $null
    $all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::MenuItem)))
    foreach ($m in $all) {
        if ($m.Current.Name -like '*重命名分类*') { $renameMenu = $m; break }
    }

    if ($renameMenu -ne $null) {
        Invoke-El $renameMenu
        Start-Sleep -Milliseconds 700
        $input = Find-ById $root 'PromptInput'
        if ($input -ne $null) { Set-Text $input '系统工具' }
        $ok = Find-ById $root 'PromptOk'
        if ($ok -ne $null) { Invoke-El $ok }
        Start-Sleep -Milliseconds 900
        Save-Shot $panel 'category-renamed'
        $lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
        $renamed = ($lib.categories | Where-Object { $_.name -eq '系统工具' }) -ne $null
        Write-Output ("CHECK 分类重命名=" + $renamed)
    } else {
        Write-Output 'CHECK 分类重命名=MENU_NOT_FOUND'
        Send-Key 0x1B
    }
}

# ---------- 5. 删除空分类 ----------
$tabs = Get-ListItems $root 'CategoryTabs'
$gamesTab = $null
foreach ($tab in $tabs) {
    if ($tab.Current.Name -eq '游戏') { $gamesTab = $tab; break }
}
if ($gamesTab -ne $null) {
    $r = $gamesTab.Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2) $true
    Start-Sleep -Milliseconds 600

    $deleteMenu = $null
    $all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::MenuItem)))
    foreach ($m in $all) {
        if ($m.Current.Name -like '*删除分类*') { $deleteMenu = $m; break }
    }

    if ($deleteMenu -ne $null) {
        Invoke-El $deleteMenu
        Start-Sleep -Milliseconds 700
        Save-Shot $panel 'prompt-delete-category'
        $ok = Find-ById $root 'PromptOk'
        if ($ok -ne $null) { Invoke-El $ok }
        Start-Sleep -Milliseconds 900
        Save-Shot $panel 'category-deleted'
        $lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
        $deleted = ($lib.categories | Where-Object { $_.name -eq '游戏' }) -eq $null
        Write-Output ("CHECK 删除分类=" + $deleted)
    } else {
        Write-Output 'CHECK 删除分类=MENU_NOT_FOUND'
        Send-Key 0x1B
    }
}

# ---------- 6. 拖拽排序 ----------
Send-Ctrl 0x31
Start-Sleep -Milliseconds 600
$before = Get-CommonNames
Write-Output ('ORDER_BEFORE=' + $before)
$listItems = Get-ListItems $root 'ItemsList'
if ($listItems.Count -ge 2) {
    $a = $listItems[0].Current.BoundingRectangle
    $b = $listItems[1].Current.BoundingRectangle
    Drag-FromTo ($a.Left + $a.Width / 2) ($a.Top + $a.Height / 2) ($b.Left + $b.Width - 12) ($b.Top + $b.Height / 2)
    Start-Sleep -Milliseconds 800
    Save-Shot $panel 'after-drag'
    $after = Get-CommonNames
    Write-Output ('ORDER_AFTER=' + $after)
    Write-Output ('CHECK 拖拽排序=' + ($before -ne $after))
} else {
    Write-Output 'CHECK 拖拽排序=NOT_ENOUGH_ITEMS'
}

# ---------- 7. 拖到分类标签 ----------
$firstCommon = (Get-CommonNames).Split(',')[0]
$tabs = Get-ListItems $root 'CategoryTabs'
$targetTab = $null
foreach ($tab in $tabs) {
    if ($tab.Current.Name -eq '系统工具') { $targetTab = $tab; break }
}

if ($targetTab -ne $null) {
    $listItems = Get-ListItems $root 'ItemsList'
    if ($listItems.Count -gt 0) {
        $a = $listItems[0].Current.BoundingRectangle
        $t = $targetTab.Current.BoundingRectangle
        Drag-FromTo ($a.Left + $a.Width / 2) ($a.Top + $a.Height / 2) ($t.Left + $t.Width / 2) ($t.Top + $t.Height / 2)
        Start-Sleep -Milliseconds 800
        $lib = Get-Content -Raw $libraryPath | ConvertFrom-Json
        $draggedItem = $lib.items | Where-Object { $_.displayName -eq $firstCommon }
        Write-Output ("CHECK 拖到分类=" + ($draggedItem.categoryId -eq 'c_tools'))
        Save-Shot $panel 'drag-to-tab'
    }
}

# ---------- 8. 图标菜单项（原生文件对话框不做自动化驱动） ----------
Send-Ctrl 0x31
Start-Sleep -Milliseconds 600
$listItems = Get-ListItems $root 'ItemsList'
if ($listItems.Count -gt 0) {
    $r = $listItems[0].Current.BoundingRectangle
    Click-At ($r.Left + $r.Width / 2) ($r.Top + $r.Height / 2) $true
    Start-Sleep -Milliseconds 600

    $names = @()
    $all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::MenuItem)))
    foreach ($m in $all) {
        if ($m.Current.Name.Length -gt 0) { $names += $m.Current.Name }
    }

    $hasChange = ($names | Where-Object { $_ -like '*更换图标*' }).Count -gt 0
    $hasRestore = ($names | Where-Object { $_ -like '*恢复默认图标*' }).Count -gt 0
    Write-Output ("CHECK 图标菜单项=" + ($hasChange -and $hasRestore))
    Send-Key 0x1B
    Start-Sleep -Milliseconds 300
}

# ---------- 9. 键盘与滚动条视觉 ----------
[Ui4]::SetCursorPos(60, 60) | Out-Null
Start-Sleep -Milliseconds 300
Send-Key 0x28
Start-Sleep -Milliseconds 250
Send-Key 0x27
Start-Sleep -Milliseconds 250
Save-Shot $panel 'keyboard'

$proc = Get-Process -Id $p.Id
Write-Output ("MEM private=" + [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1) + "MB ws=" +
              [Math]::Round($proc.WorkingSet64 / 1MB, 1) + "MB")
Write-Output ('PID=' + $p.Id)
