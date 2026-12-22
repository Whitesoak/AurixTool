param([switch]$Create)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$gh=Join-Path $PSScriptRoot 'dist\gh\bin\gh.exe'
if (!(Test-Path $gh)) { $gh=(Get-Command gh.exe).Source }
$repo='Whitesoak/AurixTool'
function Invoke-GitHubCli {
    & $gh @args
    if ($LASTEXITCODE) { throw 'GitHub CLI failed.' }
}
function Invoke-ProjectGit {
    & git @args
    if ($LASTEXITCODE) { throw 'Git command failed.' }
}
if ((Invoke-ProjectGit branch --show-current) -ne 'main' -or (Invoke-ProjectGit status --porcelain)) { throw 'Commit changes on main first.' }
if ((Invoke-ProjectGit remote get-url --push origin) -ne "https://github.com/$repo.git") { throw 'Unexpected remote.' }
if ((Invoke-GitHubCli api user --jq .login) -ne 'Whitesoak') { throw 'Sign in as Whitesoak first.' }
& "$PSScriptRoot\Build.ps1" -Portable
& "$PSScriptRoot\Test-Update.ps1"
$version=[Reflection.AssemblyName]::GetAssemblyName("$PSScriptRoot\dist\portable\AurixTool.exe").Version
$tag='v'+$version.ToString(3)
if ($Create) { Invoke-GitHubCli repo create $repo --public --description 'Aurix Workbench for Windows' }
if ((Invoke-GitHubCli repo view $repo --json visibility --jq .visibility) -ne 'PUBLIC') { throw 'Expected a public repository.' }
$env:Path=(Split-Path $gh)+";"+$env:Path
$helper='credential.https://github.com.helper=!gh auth git-credential'
Invoke-ProjectGit -c credential.helper= -c $helper push -u origin main
$commit=Invoke-ProjectGit rev-parse HEAD
$sha=(Get-FileHash dist\AurixTool.zip).Hash
Invoke-GitHubCli release create $tag dist/AurixTool.zip --repo $repo --target $commit --title "Aurix Workbench $tag" --notes "Portable Windows app. External hardware tools are supplied separately. SHA256 $sha"
} finally { Pop-Location }
