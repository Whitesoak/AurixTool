$ErrorActionPreference='Stop'
$root=Join-Path $PSScriptRoot 'dist'
$exe=Join-Path $root 'portable\AurixTool.exe'
$zip=Join-Path $root 'AurixTool.zip'
$a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$type=$a.GetType('AurixDesktop.GitHubUpdate')
$parse=$type.GetMethod('Parse',[Reflection.BindingFlags]'Static,NonPublic')
$extract=$type.GetMethod('Extract',[Reflection.BindingFlags]'Static,NonPublic')
$current='v'+$a.GetName().Version.ToString(3)
$hash=(Get-FileHash $zip).Hash.ToString()
foreach($test in 'same','older','new','preview','draft','invalid','missing','badDigest'){
    $tag=switch($test){'same'{$current} 'older'{'v1.0.0'} 'invalid'{'v100.0.0-beta'} default{'v100.0.0'}}
    $asset=@{name='AurixTool.zip';state='uploaded';digest="sha256:$hash"}
    if($test -eq 'missing'){$asset.name='wrong.zip'}
    if($test -eq 'badDigest'){$asset.digest=$null}
    $json=@{tag_name=$tag;draft=($test -eq 'draft');prerelease=($test -eq 'preview');assets=@($asset)}|ConvertTo-Json -Depth 4
    $release=$parse.Invoke($null,@($json.ToString()))
    if(($null -ne $release) -ne ($test -eq 'new')){throw $test}
}
foreach($test in 'valid','corrupt','wrongVersion'){
    $stage=Join-Path $root ([Guid]::NewGuid().ToString()+'.test')
    $ms=[IO.MemoryStream]::new([IO.File]::ReadAllBytes($zip))
    try{
        $digest=if($test -eq 'corrupt'){'0'*64}else{$hash}
        $tag=if($test -eq 'wrongVersion'){'v0.0.0'}else{$current}
        try{$extract.Invoke($null,@($ms,$digest.ToString(),$tag.ToString(),$stage.ToString()))}
        catch [System.Management.Automation.MethodInvocationException] {
            if($test -eq 'valid' -or $_.Exception.GetBaseException() -isnot [IO.InvalidDataException]){throw}
            continue
        }
        if($test -ne 'valid' -or (Get-FileHash $stage).Hash -ne (Get-FileHash $exe).Hash){throw $test}
    }finally{$ms.Dispose();if(Test-Path -LiteralPath $stage){Remove-Item -LiteralPath $stage}}
}
'11 update checks passed.'
