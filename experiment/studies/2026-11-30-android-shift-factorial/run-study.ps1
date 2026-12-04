[CmdletBinding()]
param([ValidateSet('a-day8','a-mixed8','a-day10','a-mixed10','b-mixed10','b-day10','b-mixed8','b-day8')][string[]]$Cases=@('a-day8','a-mixed8','a-day10','a-mixed10','b-mixed10','b-day10','b-mixed8','b-day8'))
$ErrorActionPreference='Stop'
$map=Split-Path $PSScriptRoot
$pilot=Join-Path $map '2026-11-29-android-policy-economy'
$source=Get-Content -Raw -LiteralPath (Join-Path $map '2026-11-29-android-co-creation/save.json') | ConvertFrom-Json
$old=Get-Content -Raw -LiteralPath (Join-Path $pilot 'restore-mods.json') | ConvertFrom-Json
$reference=Get-Content -Raw -LiteralPath (Join-Path $pilot 'launch-higher.json') | ConvertFrom-Json
$build=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'build-manifest.json') | ConvertFrom-Json
$lock=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'protocol-lock.json') | ConvertFrom-Json
$stamp=Join-Path $PSScriptRoot 'runtime-install.json'
$finish=Join-Path $PSScriptRoot 'runtime-restore.json'
$deadline=[DateTime]::UtcNow.AddMinutes(70)
if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'PROTOCOL.md')).Hash -ine $lock.sha256){throw 'Protocol checksum mismatch'}
foreach($copy in @($source.gamePath,$source.archived)){
    if((Get-FileHash -LiteralPath $copy).Hash -ine $reference.sha256 -or $source.sha256 -ine $reference.sha256){
        throw 'The exact source save checksum is missing'
    }
}
$gamePath='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities.exe'
$mods=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods'
$items=@(
    @{ role='android'; name='NagoyaAndroidDemo'; expected=$build.android; original=$old.android },
    @{ role='bridge'; name='SkylinesAgentBridge'; expected=$reference.bridge; original=$old.bridge }
)
foreach($item in $items){
    $dll=$item.name+'.dll'
    $item.live=Join-Path $mods ($item.name+'/'+$dll)
    $item.binary=Join-Path $(if($item.role -eq 'android'){$PSScriptRoot}else{$pilot}) ('build/'+$item.role+'/'+$dll)
    $item.backup=Join-Path $pilot ($dll+'.pre-experiment')
    if((Get-FileHash -LiteralPath $item.binary).Hash -ine $item.expected -or
       (Get-FileHash -LiteralPath $item.backup).Hash -ine $item.original){throw 'Runtime files differ from the 1,000 trial'}
}
function Close-PriorMeasuredGame {
    $games=@(Get-Process -Name Cities -ErrorAction SilentlyContinue)
    if(!$games.Count){return}
    if($games.Count -ne 1 -or $games[0].Path -ine $gamePath.Replace('/','\')){throw 'Unexpected active process'}
    $receipts=@(Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'launch-*.json' -File | ForEach-Object {
        Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json
    } | Where-Object pid -eq $games[0].Id)
    if($receipts.Count -ne 1){throw 'A game outside this experiment is active'}
    $trial=Invoke-RestMethod 'http://127.0.0.1:32123/state/nagoya-economy-trial' -TimeoutSec 6
    $saved=Get-Content -LiteralPath (Join-Path $PSScriptRoot ($receipts[0].case+'.json')) -Raw | ConvertFrom-Json
    if(!$trial.paused -or !$trial.completed -or $trial.map -cne $source.name -or $trial.endFrame -ne $saved.trial.endFrame){
        throw 'The active run has no matched, completed result'
    }
    if(!$games[0].CloseMainWindow() -or !$games[0].WaitForExit(35000)){throw 'The exact completed game did not close in 35 seconds'}
    if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw 'A Cities process is still running'}
}
if(Test-Path -LiteralPath $finish){throw 'This experiment already restored the original runtime'}
if(!(Test-Path -LiteralPath $stamp)){
    if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw 'A game outside this experiment is active'}
    foreach($item in $items){
        if((Get-FileHash -LiteralPath $item.live).Hash -ine $item.original){throw 'Installed game MOD differs'}
    }
    try {
        foreach($item in $items){
            Copy-Item -LiteralPath $item.binary -Destination $item.live
            if((Get-FileHash -LiteralPath $item.live).Hash -ine $item.expected){throw 'Installation checksum mismatch'}
        }
        @{android=$build.android;bridge=$reference.bridge;installedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath $stamp
    } catch {
        foreach($item in $items){Copy-Item -LiteralPath $item.backup -Destination $item.live}
        throw
    }
}
$env:SteamAppId='255710'
$env:SteamGameId='255710'
foreach($case in $Cases){
    if([DateTime]::UtcNow -ge $deadline){throw 'The study reached its execution limit'}
    $receiptPath=Join-Path $PSScriptRoot ("launch-$case.json")
    if(Test-Path -LiteralPath $receiptPath){throw "Case $case already launched"}
    Close-PriorMeasuredGame
    foreach($item in $items){
        if((Get-FileHash -LiteralPath $item.live).Hash -ine $item.expected){throw 'Active runtime changed during the study'}
    }
    $flags=@($reference.flags | Where-Object { $case -like '*-mixed*' -or $_ -ne '-nagoya-android-shift-night' })
    $hours=if($case.EndsWith('10')){'10'}else{'8'}
    $flags+=@($build.flagsByHours.$hours)
    $game=Start-Process -FilePath $gamePath -WorkingDirectory (Split-Path $gamePath) -ArgumentList $flags -WindowStyle Hidden -PassThru
    $record=[ordered]@{case=$case;pid=$game.Id;utc=[DateTime]::UtcNow.ToString('o');save=$source.name;sha256=$source.sha256;
        android=$build.android;bridge=$reference.bridge;flags=$flags;protocolSha256=$lock.sha256}
    $record|ConvertTo-Json|Set-Content -LiteralPath $receiptPath
    Write-Output "LAUNCH $case ($($game.Id))"
    python -u (Join-Path $PSScriptRoot 'run-case.py') $case
    if($LASTEXITCODE -ne 0){throw "Experiment $case stopped; inspect evidence before resuming"}
}
$complete=@('a-day8','a-mixed8','a-day10','a-mixed10','b-mixed10','b-day10','b-mixed8','b-day8')|Where-Object {Test-Path -LiteralPath (Join-Path $PSScriptRoot ($_+'.json'))}
if(@($complete).Count -eq 8){
    Close-PriorMeasuredGame
    foreach($item in $items){
        Copy-Item -LiteralPath $item.backup -Destination $item.live
        if((Get-FileHash -LiteralPath $item.live).Hash -ine $item.original){throw 'Restored component checksum differs'}
    }
    @{android=$old.android;bridge=$old.bridge;verifiedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content -LiteralPath $finish
    Write-Output 'Eight measured cases complete, original game MODs restored'
}



