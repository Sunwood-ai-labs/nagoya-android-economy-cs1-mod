[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('legacy','higher','night','control')][string]$Case,
    [string]$AndroidFlag = '',
    [string]$InitialCase = 'legacy'
)
$ErrorActionPreference='Stop'
$map=Split-Path $PSScriptRoot
$source=Get-Content -Raw -LiteralPath (Join-Path $map '2026-11-29-android-co-creation/save.json') | ConvertFrom-Json
$original=Get-Content -Raw -LiteralPath (Join-Path $map '2026-11-29-android-education-night/launch.json') | ConvertFrom-Json
$archive=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'before-archive.json') | ConvertFrom-Json
$lock=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'protocol-lock.json') | ConvertFrom-Json
$receiptPath=Join-Path $PSScriptRoot "launch-$Case.json"
if(Test-Path -LiteralPath $receiptPath){throw 'That trial was already launched'}
if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'PROTOCOL.md')).Hash -ine $lock.sha256){throw 'Protocol checksum mismatch'}
foreach($path in @($source.gamePath,$source.archived)){
    if((Get-FileHash -LiteralPath $path).Hash -ine $source.sha256){throw 'Source save checksum mismatch'}
}
foreach($path in @($archive.path,$archive.copy)){
    if((Get-FileHash -LiteralPath $path).Hash -ine $archive.sha256){throw 'Pre-experiment archive checksum mismatch'}
}
$mods=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods'
$components=@(
    @{ name='android'; file='NagoyaAndroidDemo.dll'; live=(Join-Path $mods 'NagoyaAndroidDemo/NagoyaAndroidDemo.dll'); hash=$original.android },
    @{ name='bridge'; file='SkylinesAgentBridge.dll'; live=(Join-Path $mods 'SkylinesAgentBridge/SkylinesAgentBridge.dll'); hash=$original.bridge }
)
foreach($component in $components){
    $component.trial=Join-Path $PSScriptRoot ('build/'+$component.name+'/'+$component.file)
    $component.trialHash=(Get-FileHash -LiteralPath $component.trial).Hash
    $component.backup=Join-Path $PSScriptRoot ($component.file+'.pre-experiment')
}
$app='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities.exe'
$game=@(Get-Process -Name Cities -ErrorAction SilentlyContinue)
if($game.Count -ne 1 -or $game[0].Path -ine $app.Replace('/','\')){throw 'Expected exactly one game instance'}
$first=$game[0].Id -eq $original.pid
$live=Invoke-RestMethod 'http://127.0.0.1:32123/state/nagoya-economy-trial' -TimeoutSec 6
if(!$live.paused -or $live.map -cne $source.name){throw 'The prior game is not paused on the expected save'}
if($first){
    if($Case -cne $InitialCase -or $live.frame -ne $archive.frame){throw 'The archived state does not match the current game'}
    foreach($component in $components){
        if(Test-Path -LiteralPath $component.backup){throw 'Original component backup already exists'}
        if((Get-FileHash -LiteralPath $component.live).Hash -ine $component.hash){throw 'Installed component checksum mismatch'}
    }
}else{
    $matches=@(Get-ChildItem -File -LiteralPath $PSScriptRoot -Filter 'launch-*.json' | ForEach-Object {Get-Content -Raw -LiteralPath $_.FullName|ConvertFrom-Json} | Where-Object pid -eq $game[0].Id)
    if($matches.Count -ne 1 -or !$live.completed -or !(Test-Path -LiteralPath (Join-Path $PSScriptRoot ($matches[0].case+'.json')))){throw 'The prior game has no completed trial result'}
    foreach($component in $components){
        if((Get-FileHash -LiteralPath $component.live).Hash -ine $component.trialHash){throw 'Trial component checksum mismatch'}
    }
}
if(!$game[0].CloseMainWindow() -or !$game[0].WaitForExit(35000)){throw 'The exact game did not close in 35 seconds'}
if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw 'Another Cities instance is running'}
if($first){
    foreach($component in $components){
        Copy-Item -LiteralPath $component.live -Destination $component.backup
        if((Get-FileHash -LiteralPath $component.backup).Hash -ine $component.hash){throw 'Original component backup differs'}
    }
    try {
        foreach($component in $components){
            Copy-Item -LiteralPath $component.trial -Destination $component.live
            if((Get-FileHash -LiteralPath $component.live).Hash -ine $component.trialHash){throw 'Trial component installation differs'}
        }
    } catch {
        foreach($component in $components){Copy-Item -LiteralPath $component.backup -Destination $component.live}
        throw
    }
}
$env:SteamAppId='255710'
$env:SteamGameId='255710'
$flags=@($original.flags)
if($AndroidFlag){$flags+=@($AndroidFlag -split ' ')}
$game=Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) -ArgumentList $flags -WindowStyle Hidden -PassThru
$receipt=[ordered]@{case=$Case;pid=$game.Id;utc=[DateTime]::UtcNow.ToString('o');save=$source.name;sha256=$source.sha256;
    android=$components[0].trialHash;bridge=$components[1].trialHash;flags=$flags;protocolSha256=$lock.sha256}
$receipt|ConvertTo-Json|Set-Content -LiteralPath $receiptPath
$receipt|ConvertTo-Json -Compress
