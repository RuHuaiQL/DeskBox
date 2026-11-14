$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class UiMeasure
{
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
'@

function Send-Hotkey {
    [UiMeasure]::keybd_event(0x11, 0, 0, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x44, 0, 0, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x44, 0, 2, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x11, 0, 2, [UIntPtr]::Zero)
}

function Find-ById($root, $id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Get-Panel {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'DeskBox')
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
        if ($w.Current.BoundingRectangle.Width -gt 500 -and -not $w.Current.IsOffscreen) { return $w }
    }
    return $null
}

function Mem($label) {
    $p = Get-Process DeskBox | Select-Object -First 1
    Write-Output ($label + ' private=' + [math]::Round($p.PrivateMemorySize64 / 1MB, 1) +
                  ' ws=' + [math]::Round($p.WorkingSet64 / 1MB, 1))
}

Mem 'ball'
Send-Hotkey
Start-Sleep -Milliseconds 1400
$panel = Get-Panel
if ($null -eq $panel) { Write-Output 'PANEL_NOT_FOUND'; exit 2 }
Start-Sleep -Milliseconds 800
Mem 'panel'

$settingsButton = Find-ById $panel 'SettingsButton'
if ($null -ne $settingsButton) {
    $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 900
    Mem 'settings'
    [UiMeasure]::keybd_event(0x1B, 0, 0, [UIntPtr]::Zero)
    [UiMeasure]::keybd_event(0x1B, 0, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
}

Send-Hotkey
Start-Sleep -Milliseconds 500
Write-Output 'DONE'
