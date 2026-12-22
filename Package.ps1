$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
$packageRoot = Join-Path $PSScriptRoot 'dist'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.txt') -Destination $packageRoot -Force
$flasherRoot = $env:AURIX_FLASHER_HOME
if ([string]::IsNullOrWhiteSpace($flasherRoot)) { $flasherRoot = 'D:\AURIX-Studio-1.10.32\tools\AurixFlasherSoftwareTool_v3.0.16' }
if (Test-Path -LiteralPath $flasherRoot -PathType Leaf) { $flasherRoot = Split-Path -Parent $flasherRoot }
$flasherRoot = (Resolve-Path -LiteralPath $flasherRoot).Path.TrimEnd('\')
$flasherExe = Join-Path $flasherRoot 'AURIXFlasher.exe'
foreach ($required in @('AURIXFlasher.exe','AURIXFlasher.exe.config','ConversionLayerdll.dll','LATTE.dll','Newtonsoft.Json.dll','DeviceConfigs\TC36x_A_step.json','flax_TC36x.hex','license\AurixFlasher\SLA_IFAG_Click_License.docx')) {
    if (-not (Test-Path -LiteralPath (Join-Path $flasherRoot $required) -PathType Leaf)) { throw "Incomplete AURIXFlasher folder: $required" }
}
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $flasherExe).Hash -ne '243A8C45EF1820DDB3718774B5C18574FC05FF6CB1A40F4F54A61BD072F3E1DF') { throw 'Unexpected AURIXFlasher version.' }
$packageZip = Join-Path $packageRoot 'AurixPayload.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.IO.Compression
$packageStream = [IO.File]::Create($packageZip)
try {
    $packageArchive = New-Object IO.Compression.ZipArchive($packageStream, ([IO.Compression.ZipArchiveMode]::Create), $true)
    try {
        $packageFiles = @('AurixTool.exe', 'AurixTool.exe.config', 'AurixTool.cmd', 'AurixTool.ico', 'README.txt', 'WORKBENCH.md')
        $packageFiles += 'tools/ConnectionSmoke.exe'
        $packageFiles += @('CanProgram.exe','ControlCAN.dll') | ForEach-Object { 'tools/CanProgram/' + $_ }
        $packageFiles += @('usbcan.dll','kerneldll.ini') | ForEach-Object { 'tools/CanProgram/kerneldlls/' + $_ }
        $packageFiles += @('tricore-elf-objdump.exe', 'COPYING3.txt', 'UPSTREAM-SOURCE.txt', 'COMPONENT.txt') | ForEach-Object { 'tools/tricore-objdump/' + $_ }
        $packageFiles += @('AurixElf2Bin.exe','AurixElf2Bin.ini','SHA256SUMS.txt') | ForEach-Object { 'tools/AurixElf2Bin/' + $_ }
        $packageFiles += @('tricore-elf-objcopy.exe','COPYING3.txt','UPSTREAM-SOURCE.txt') | ForEach-Object { 'tools/AurixElf2Bin/tools/' + $_ }
        foreach ($packageName in $packageFiles) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($packageArchive, (Join-Path $packageRoot $packageName), $packageName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
        foreach ($file in (Get-ChildItem -LiteralPath $flasherRoot -Recurse -File)) {
            $relative = $file.FullName.Substring($flasherRoot.Length + 1).Replace('\','/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($packageArchive, $file.FullName, ('backend/' + $relative), [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $packageArchive.Dispose() }
} finally { $packageStream.Dispose() }
$packageCsc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
& $packageCsc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /main:AurixSetup.SetupProgram /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$packageRoot\AurixTool.ico" "/resource:$packageZip,AurixPayload.zip" "/out:$packageRoot\AurixWorkbench-Setup.exe" (Join-Path $PSScriptRoot 'src\Core.cs') (Join-Path $PSScriptRoot 'src\DflashBackend.cs') (Join-Path $PSScriptRoot 'src\Theme.cs') (Join-Path $PSScriptRoot 'installer\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
Write-Output (Join-Path $packageRoot 'AurixWorkbench-Setup.exe')
