[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('control','treatment')][string]$Phase)
$ErrorActionPreference='Stop'
$prior=Join-Path (Split-Path $PSScriptRoot) '2026-11-29-android-co-creation'
$source=Get-Content -Raw -LiteralPath (Join-Path $prior 'save.json') | ConvertFrom-Json
$old=Get-Content -Raw -LiteralPath (Join-Path $prior 'launch-readback.json') | ConvertFrom-Json
$prev=if($Phase -eq 'control'){$old}else{Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'launch-control.json') | ConvertFrom-Json}
$receipt=Join-Path $PSScriptRoot ("launch-"+$Phase+".json")
if(Test-Path -LiteralPath $receipt){throw 'This experiment phase already has a launch receipt.'}
foreach($path in @($source.gamePath,$source.archived)){
    if((Get-FileHash -LiteralPath $path).Hash -ine $source.sha256){throw 'Original source hash changed.'}
}
$mods=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods'
$installed=Join-Path $mods 'SkylinesAgentBridge/SkylinesAgentBridge.dll'
$android=Join-Path $mods 'NagoyaAndroidDemo/NagoyaAndroidDemo.dll'
$build=Join-Path $PSScriptRoot 'build/SkylinesAgentBridge.dll'
$newHash=(Get-FileHash -LiteralPath $build).Hash
if((Get-FileHash -LiteralPath $android).Hash -ine $old.android){throw 'The Android build differs.'}
$wanted=if($Phase -eq 'control'){$old.bridge}else{$newHash}
if((Get-FileHash -LiteralPath $installed).Hash -ine $wanted){throw 'The installed bridge differs.'}
$app='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities.exe'
$game=@(Get-Process -Name Cities -ErrorAction SilentlyContinue)
if($game.Count -ne 1 -or $game[0].Id -ne $prev.pid -or $game[0].Path -ine $app.Replace('/','\')){
    throw 'The previous game process does not match the receipt.'
}
$summary=Invoke-RestMethod 'http://127.0.0.1:32123/state/summary' -TimeoutSec 6
if(!$summary.simulation.paused){throw 'The exact previous simulation must be paused.'}
if(!$game[0].CloseMainWindow() -or !$game[0].WaitForExit(35000)){throw 'The exact game did not close within 35 seconds.'}
if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw 'A game process is still running.'}
if($Phase -eq 'control'){
    $backup=Join-Path $PSScriptRoot 'SkylinesAgentBridge.previous.dll'
    if(Test-Path -LiteralPath $backup){throw 'Unexpected previous bridge backup.'}
    Copy-Item -LiteralPath $installed -Destination $backup
    if((Get-FileHash -LiteralPath $backup).Hash -ine $old.bridge){throw 'Bridge backup hash mismatch.'}
    Copy-Item -LiteralPath $build -Destination $installed
    if((Get-FileHash -LiteralPath $installed).Hash -ine $newHash){throw 'Bridge installation hash mismatch.'}
}
$env:SteamAppId='255710'
$env:SteamGameId='255710'
$flags=@($old.flags)+@('-nagoya-citywide-economy')
$launch=Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) -ArgumentList $flags -WindowStyle Hidden -PassThru
$record=[ordered]@{phase=$Phase;pid=$launch.Id;utc=[DateTime]::UtcNow.ToString('o');save=$source.name;sha256=$source.sha256;bridge=$newHash;android=$old.android;flags=$flags}
$record|ConvertTo-Json|Set-Content -LiteralPath $receipt
$record|ConvertTo-Json -Compress