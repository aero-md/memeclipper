# Capture la fenêtre d'un processus (et elle seule) en PNG.
# .\tools\capture.ps1 -ProcessId 1234 -Out C:\chemin\cap.png
param([Parameter(Mandatory)][int]$ProcessId, [Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace MemeClipper -Name Win -MemberDefinition @"
[StructLayout(LayoutKind.Sequential)] public struct Rect { public int L, T, R, B; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
"@
[void][MemeClipper.Win]::SetProcessDPIAware()
$h = (Get-Process -Id $ProcessId).MainWindowHandle
$r = New-Object MemeClipper.Win+Rect
[void][MemeClipper.Win]::GetWindowRect($h, [ref]$r)
$bmp = [System.Drawing.Bitmap]::new($r.R - $r.L, $r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$dc = $g.GetHdc()
[void][MemeClipper.Win]::PrintWindow($h, $dc, 2)
$g.ReleaseHdc($dc); $g.Dispose()
$bmp.Save($Out); $bmp.Dispose()