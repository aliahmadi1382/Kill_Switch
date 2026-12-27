# Builds KillSwitch.exe with the C# compiler that ships with Windows. Nothing to download.
param([switch]$Demo, [string]$Out = "$PSScriptRoot\KillSwitch.exe")
$ErrorActionPreference = 'Stop'
$src = "$PSScriptRoot\src"
$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

if (-not (Test-Path "$src\App.ico")) {
    # Icon: a line with a break in it, the same mark the window uses. PNG frames in an ICO container.
    Add-Type -AssemblyName System.Drawing
    $frames = foreach ($size in 16, 24, 32, 48, 256) {
        $bmp = New-Object Drawing.Bitmap $size, $size
        $g = [Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = 'AntiAlias'
        $u = $size / 16.0
        $path = New-Object Drawing.Drawing2D.GraphicsPath
        $r = 7 * $u; $e = $size - $r - 0.5
        $path.AddArc(0, 0, $r, $r, 180, 90); $path.AddArc($e, 0, $r, $r, 270, 90)
        $path.AddArc($e, $e, $r, $r, 0, 90); $path.AddArc(0, $e, $r, $r, 90, 90); $path.CloseFigure()
        $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#0E6A54'))), $path)
        $pen = New-Object Drawing.Pen ([Drawing.Color]::White), (2 * $u)
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawLine($pen, [single](3.2 * $u), [single](8 * $u), [single](5.4 * $u), [single](8 * $u))
        $g.DrawLine($pen, [single](10.6 * $u), [single](8 * $u), [single](12.8 * $u), [single](8 * $u))
        $g.DrawLine($pen, [single](8 * $u), [single](4.2 * $u), [single](8 * $u), [single](11.8 * $u))
        $g.Dispose()
        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
        , @{ Size = $size; Data = $ms.ToArray() }
    }
    $w = New-Object IO.BinaryWriter ([IO.File]::Create("$src\App.ico"))
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($f in $frames) {
        $w.Write([byte]($f.Size % 256)); $w.Write([byte]($f.Size % 256)); $w.Write([uint16]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$f.Data.Length); $w.Write([uint32]$offset)
        $offset += $f.Data.Length
    }
    foreach ($f in $frames) { $w.Write([byte[]]$f.Data) }
    $w.Close()
}

$refs = 'System.dll', 'System.Core.dll', 'Microsoft.CSharp.dll', 'System.Xaml.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
    'System.ServiceProcess.dll', 'System.Web.Extensions.dll', 'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll',
    'WPF\WindowsBase.dll', 'WPF\UIAutomationTypes.dll', 'WPF\UIAutomationProvider.dll' | ForEach-Object { "/r:$fx\$_" }
$opts = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', "/out:$Out", "/win32icon:$src\App.ico",
    "/win32manifest:$src\app.manifest", "/resource:$src\Window.xaml,Window.xaml", "/resource:$src\App.ico,App.ico") + $refs
if ($Demo) { $opts += '/define:DEMO' }
& "$fx\csc.exe" $opts (Get-ChildItem "$src\*.cs").FullName
if ($LASTEXITCODE) { throw 'Build failed' }
"Built $Out"
