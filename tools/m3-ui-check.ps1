Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public class Ui3 {
  delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public struct RECT { public int Left, Top, Right, Bottom; }
  public class Info { public IntPtr Hwnd; public bool Visible; public int Left, Top, Width, Height; public string Title; }
  public static Info[] Get(uint pid) {
    var list = new List<Info>();
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint p; GetWindowThreadProcessId(h, out p);
      if (p == pid) {
        RECT r; GetWindowRect(h, out r);
        var t = new StringBuilder(256); GetWindowText(h, t, 256);
        list.Add(new Info { Hwnd=h, Visible=IsWindowVisible(h), Left=r.Left, Top=r.Top, Width=r.Right-r.Left, Height=r.Bottom-r.Top, Title=t.ToString() });
      }
      return true;
    }, IntPtr.Zero);
    return list.ToArray();
  }
}
'@

[Ui3]::SetProcessDPIAware() | Out-Null

$exe = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\DeskBox.exe'
$data = 'C:\Develop\DeskBox\src\DeskBox\bin\Debug\net8.0-windows\win-x64\data'

Get-Process DeskBox -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
if (Test-Path $data) { Remove-Item $data -Recurse -Force }

$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 4
$p.Refresh()
if ($p.HasExited) { Write-Output ('EXITED ' + $p.ExitCode); exit 1 }

$wizard = [Ui3]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Width -gt 600 } | Select-Object -First 1
if ($wizard -eq $null) {
    Write-Output 'WIZARD_NOT_FOUND'
    [Ui3]::Get([uint32]$p.Id) | Format-Table Visible, Left, Top, Width, Height, Title -AutoSize
    exit 2
}

Write-Output ("WIZARD=" + $wizard.Left + "," + $wizard.Top + " " + $wizard.Width + "x" + $wizard.Height + " title=" + $wizard.Title)

$pad = 20
$x = [Math]::Max(0, $wizard.Left - $pad)
$y = [Math]::Max(0, $wizard.Top - $pad)
$w = $wizard.Width + $pad * 2
$h = $wizard.Height + $pad * 2
$bmp = New-Object System.Drawing.Bitmap $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($x, $y, 0, 0, $bmp.Size)
$out = 'C:\Users\96549\AppData\Local\Temp\deskbox-m3-import.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
Write-Output ('SHOT=' + $out)

# 通过 AutomationId 点击“跳过”
$root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$wizard.Hwnd)
$condition = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SkipButton')
$skip = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
if ($skip -eq $null) {
    Write-Output 'SKIP_NOT_FOUND'
} else {
    $pattern = $skip.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
    Start-Sleep -Milliseconds 800
    $after = [Ui3]::Get([uint32]$p.Id) | Where-Object { $_.Visible -and $_.Width -gt 600 }
    Write-Output ("WIZARD_CLOSED=" + ($after -eq $null))
}

Write-Output ('PID=' + $p.Id)
