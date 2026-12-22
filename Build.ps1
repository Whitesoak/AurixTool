param([switch]$Portable)
$ErrorActionPreference = 'Stop'
$desktopCsc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
$desktopOutput = Join-Path $PSScriptRoot 'dist'
if ($Portable) { $desktopOutput = Join-Path $desktopOutput "portable" }
New-Item -ItemType Directory -Path $desktopOutput -Force | Out-Null
Add-Type -AssemblyName System.Drawing
$desktopBitmap = New-Object Drawing.Bitmap(64, 64)
$desktopGraphics = [Drawing.Graphics]::FromImage($desktopBitmap)
try {
    $desktopGraphics.Clear([Drawing.Color]::FromArgb(37,99,235))
    $desktopFont = New-Object Drawing.Font('Segoe UI', 39, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel))
    try { $desktopGraphics.DrawString('A', $desktopFont, [Drawing.Brushes]::White, 12, 5) } finally { $desktopFont.Dispose() }
    $desktopIcon = [Drawing.Icon]::FromHandle($desktopBitmap.GetHicon())
    $desktopIconStream = [IO.File]::Create((Join-Path $desktopOutput 'AurixTool.ico'))
    try { $desktopIcon.Save($desktopIconStream) } finally { $desktopIconStream.Dispose(); $desktopIcon.Dispose() }
} finally { $desktopGraphics.Dispose(); $desktopBitmap.Dispose() }
$desktopSources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$desktopSources += @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'wpf') -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$desktopSources += (Join-Path $PSScriptRoot 'can\CanProgram.cs')
$wpfReferences = @('PresentationCore','PresentationFramework','WindowsBase','System.Xaml') | ForEach-Object {
    $reference=Get-ChildItem (Join-Path $env:WINDIR 'Microsoft.NET\assembly') -Recurse -Filter ($_.ToString()+'.dll') | Select-Object -First 1 -ExpandProperty FullName
    if (!$reference) { throw "Missing WPF framework assembly: $_" }
    '/reference:'+$reference
}
& $desktopCsc /nologo /target:winexe /main:AurixDesktop.WpfProgram /platform:anycpu /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll /reference:System.Web.Extensions.dll /reference:System.Core.dll /reference:System.dll /reference:System.IO.Compression.dll @wpfReferences "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$desktopOutput\AurixTool.ico" "/out:$desktopOutput\AurixTool.exe" @desktopSources
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AurixTool.exe.config') -Destination $desktopOutput -Force
if ($Portable) {
    $archive = Join-Path $PSScriptRoot 'dist\AurixTool.zip'
    $files = @('AurixTool.exe','AurixTool.exe.config','AurixTool.ico') | ForEach-Object { Join-Path $desktopOutput $_ }
    Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
    Write-Output $archive
    return
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'AurixTool.cmd') -Destination $desktopOutput -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WORKBENCH.md') -Destination $desktopOutput -Force
$connectionCscArgs = @('/nologo','/target:exe','/platform:anycpu','/main:ConnectionSmoke','/codepage:65001','/reference:System.Core.dll','/reference:System.Xml.dll','/reference:System.Web.Extensions.dll',('/out:'+(Join-Path $desktopOutput 'tools\ConnectionSmoke.exe')))
New-Item -ItemType Directory -Path (Join-Path $desktopOutput 'tools') -Force | Out-Null
& $desktopCsc @connectionCscArgs (Join-Path $PSScriptRoot 'src\Core.cs') (Join-Path $PSScriptRoot 'src\DflashBackend.cs') (Join-Path $PSScriptRoot 'src\MemoryReader.cs') (Join-Path $PSScriptRoot 'diagnostics\ConnectionSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw 'Connection diagnostic build failed.' }
$canRoot = Join-Path $PSScriptRoot 'third_party\ControlCAN'
$canOutput = Join-Path $desktopOutput 'tools\CanProgram'
New-Item -ItemType Directory -Path (Join-Path $canOutput 'kerneldlls') -Force | Out-Null
if ((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $canRoot 'ControlCAN.dll')).Hash -ne 'E31EE0132BB3A682BE7446B3E9B8DB1AB32DFECCA792F9D422C0F72350EE9537') { throw 'ControlCAN.dll differs from the reviewed binary.' }
if ((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $canRoot 'kerneldlls\usbcan.dll')).Hash -ne '3BDAD450335E248A73E2A3A750AA5B93C80F5E75A9A9CB6C42123786042A20B3') { throw 'usbcan.dll differs from the reviewed binary.' }
& $desktopCsc /nologo /target:exe /platform:x86 /optimize+ /codepage:65001 "/out:$canOutput\CanProgram.exe" (Join-Path $PSScriptRoot 'can\CanProgram.cs')
if ($LASTEXITCODE -ne 0) { throw 'CAN programming helper build failed.' }
Copy-Item -LiteralPath (Join-Path $canRoot 'ControlCAN.dll') -Destination $canOutput -Force
Copy-Item -LiteralPath (Join-Path $canRoot 'kerneldlls\usbcan.dll') -Destination (Join-Path $canOutput 'kerneldlls') -Force
Copy-Item -LiteralPath (Join-Path $canRoot 'kerneldlls\kerneldll.ini') -Destination (Join-Path $canOutput 'kerneldlls') -Force
$objdumpSource = Join-Path $PSScriptRoot 'third_party\tricore-objdump'
$objdumpDestination = Join-Path $desktopOutput 'tools\tricore-objdump'
$objdumpHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $objdumpSource 'tricore-elf-objdump.exe')).Hash
if ($objdumpHash -ne '9122E27CAB174915253321822BA8B91D2A66B5E0E8A3161AC05CB421CA1BC3D8') { throw 'Bundled objdump differs from the reviewed binary.' }
New-Item -ItemType Directory -Path $objdumpDestination -Force | Out-Null
foreach ($objdumpFile in @('tricore-elf-objdump.exe', 'COPYING3.txt', 'UPSTREAM-SOURCE.txt', 'COMPONENT.txt')) {
    Copy-Item -LiteralPath (Join-Path $objdumpSource $objdumpFile) -Destination $objdumpDestination -Force
}
$convertSource = Join-Path $PSScriptRoot 'third_party\AurixElf2Bin'
$convertDestination = Join-Path $desktopOutput 'tools\AurixElf2Bin'
if ((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $convertSource 'AurixElf2Bin.exe')).Hash -ne 'DBC889C2C323BF0CF507F56229B20530342EA744D648880BE7EAD99BB325C3B4') { throw 'Converter differs from the reviewed binary.' }
if ((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $convertSource 'tools\tricore-elf-objcopy.exe')).Hash -ne 'C34D53E68DA326265273553C2436D9598058EDAB362154382E5E22C75076C8DA') { throw 'Converter objcopy differs from the reviewed binary.' }
New-Item -ItemType Directory -Path (Join-Path $convertDestination 'tools') -Force | Out-Null
foreach ($convertFile in @('AurixElf2Bin.exe','AurixElf2Bin.ini','SHA256SUMS.txt')) { Copy-Item -LiteralPath (Join-Path $convertSource $convertFile) -Destination $convertDestination -Force }
foreach ($convertTool in @('tricore-elf-objcopy.exe','COPYING3.txt','UPSTREAM-SOURCE.txt')) { Copy-Item -LiteralPath (Join-Path (Join-Path $convertSource 'tools') $convertTool) -Destination (Join-Path $convertDestination 'tools') -Force }
Write-Output (Join-Path $desktopOutput 'AurixTool.exe')
