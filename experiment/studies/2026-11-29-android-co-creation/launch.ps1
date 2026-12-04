[CmdletBinding()]
param([ValidateSet('run','readback')][string]$Phase='run')
$ErrorActionPreference='Stop'
$previous=Join-Path (Split-Path $PSScriptRoot) '2026-11-28-zoned-asphalt/continuous'
$origin=Get-Content -Raw -LiteralPath (Join-Path $previous 'save-38.json') | ConvertFrom-Json
$base=Get-Content -Raw -LiteralPath (Join-Path $previous 'launch-co-creation-20261129.json') | ConvertFrom-Json
$save=if($Phase -eq 'run'){$origin.name}else{$origin.name+'-CoCreation'}
$app='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities.exe'
$root=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines'
$mods=Join-Path $root 'Addons/Mods'
$backup=Join-Path $PSScriptRoot 'previous-mods'
$report=Join-Path $PSScriptRoot ("launch-"+$Phase+".json")
if(Test-Path -LiteralPath $report){throw "This phase already has a launch receipt."}
$targetFile=Join-Path $root "Saves/$save.crp"
$saveHash=(Get-FileHash -LiteralPath $targetFile).Hash
if($Phase -eq 'run' -and $saveHash -ine $origin.sha256){throw "Source save differs."}
$packages=@(
    @{Installed=(Join-Path $mods 'SkylinesAgentBridge/SkylinesAgentBridge.dll'); New=(Join-Path $PSScriptRoot 'build/bridge/SkylinesAgentBridge.dll'); Old=$base.bridgeSha256},
    @{Installed=(Join-Path $mods 'NagoyaAndroidDemo/NagoyaAndroidDemo.dll'); New=(Join-Path $PSScriptRoot 'build/android/NagoyaAndroidDemo.dll'); Old='9B43090CCAED8D206B8A2846EC3FBC5600384F604846B5CDE36468CA0C328045'}
)
foreach($package in $packages){
    $package.NewHash=(Get-FileHash -LiteralPath $package.New).Hash
    $expected=if($Phase -eq 'run'){$package.Old}else{$package.NewHash}
    if((Get-FileHash -LiteralPath $package.Installed).Hash -ine $expected){throw "Installed gameplay DLL differs from the expected active build."}
}
$games=@(Get-Process -Name Cities -ErrorAction SilentlyContinue)
$expectedPid=if($Phase -eq 'run'){$base.pid}else{(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'launch-run.json') | ConvertFrom-Json).pid}
if($games.Count -ne 1 -or $games[0].Path -ine $app.Replace('/','\') -or $games[0].Id -ne $expectedPid){throw "Game process identity differs."}
$city=Invoke-RestMethod 'http://127.0.0.1:32123/state/summary' -TimeoutSec 6
if(!$city.simulation.paused){throw "Pause the exact trial before replacing the runtime."}
if(!$games[0].CloseMainWindow() -or !$games[0].WaitForExit(35000)){throw "The exact game did not close within 35 seconds."}
if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw "A game process is still running."}
if($Phase -eq 'run'){
    New-Item -Path $backup -ItemType Directory | Out-Null
    foreach($package in $packages){
        $oldCopy=Join-Path $backup (Split-Path -Leaf $package.Installed)
        Copy-Item -LiteralPath $package.Installed -Destination $oldCopy
        if((Get-FileHash -LiteralPath $oldCopy).Hash -ine $package.Old){throw "Backup DLL hash differs."}
    }
    foreach($package in $packages){
        Copy-Item -LiteralPath $package.New -Destination $package.Installed
        if((Get-FileHash -LiteralPath $package.Installed).Hash -ine $package.NewHash){throw "Installed DLL hash differs."}
    }
}
$flags=@($base.flags | Where-Object {$_ -notlike '-nagoya-play-save=*'} | Select-Object -Unique)
$flags+=@("-nagoya-play-save=$save",'-nagoya-co-creation')
$env:SteamAppId='255710'
$env:SteamGameId='255710'
$game=Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) -ArgumentList $flags -WindowStyle Hidden -PassThru
$receipt=[ordered]@{phase=$Phase;utc=[DateTime]::UtcNow.ToString('o');pid=$game.Id;save=$save;sha256=$saveHash;flags=$flags;previousGameTime=$city.gameTime;
    bridge=$packages[0].NewHash;android=$packages[1].NewHash}
$receipt|ConvertTo-Json|Set-Content -LiteralPath $report
$receipt|ConvertTo-Json -Compress