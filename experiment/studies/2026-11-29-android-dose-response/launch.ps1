[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('0','10','100','1000')][string]$Dose)
$ErrorActionPreference='Stop'
$map=Split-Path $PSScriptRoot
$previous=Join-Path $map '2026-11-29-citywide-economy'
$previousLaunch=Get-Content -Raw -LiteralPath (Join-Path $previous 'launch-treatment.json') | ConvertFrom-Json
$source=Get-Content -Raw -LiteralPath (Join-Path $map '2026-11-29-android-co-creation/save.json') | ConvertFrom-Json
$recordFile=Join-Path $PSScriptRoot ("launch-"+$Dose+".json")
if(Test-Path -LiteralPath $recordFile){throw 'This dose was already launched.'}
$parent=@{'0'='';'10'='0';'100'='10';'1000'='100'}[$Dose]
$prev=if($parent -eq ''){$previousLaunch}else{Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot "launch-$parent.json") | ConvertFrom-Json}
foreach($path in @($source.gamePath,$source.archived)){
    if((Get-FileHash -LiteralPath $path).Hash -ine $source.sha256){throw 'Original save hash changed.'}
}
$mods=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods'
foreach($item in @(@('SkylinesAgentBridge/SkylinesAgentBridge.dll',$previousLaunch.bridge),@('NagoyaAndroidDemo/NagoyaAndroidDemo.dll',$previousLaunch.android))){
    if((Get-FileHash -LiteralPath (Join-Path $mods $item[0])).Hash -ine $item[1]){throw 'The runtime differs from the prior control.'}
}
$sourceProtocol=Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'protocol-lock.json') | ConvertFrom-Json
if((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'PROTOCOL.md')).Hash -ine $sourceProtocol.sha256){throw 'The predeclared protocol changed.'}
$app='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities.exe'
$games=@(Get-Process -Name Cities -ErrorAction SilentlyContinue)
if($games.Count -ne 1 -or $games[0].Id -ne $prev.pid -or $games[0].Path -ine $app.Replace('/','\')){throw 'The prior game process differs.'}
$trial=Invoke-RestMethod 'http://127.0.0.1:32123/state/nagoya-economy-trial' -TimeoutSec 5
if(!$trial.completed -or !$trial.paused -or $trial.map -ne $source.name){throw 'The prior trial must be completed and paused.'}
if(!$games[0].CloseMainWindow() -or !$games[0].WaitForExit(35000)){throw 'The exact game did not close in 35 seconds.'}
if(@(Get-Process -Name Cities -ErrorAction SilentlyContinue).Count){throw 'A previous game process is still running.'}
$env:SteamAppId='255710'
$env:SteamGameId='255710'
$flags=@($previousLaunch.flags)
$process=Start-Process -FilePath $app -WorkingDirectory (Split-Path $app) -ArgumentList $flags -WindowStyle Hidden -PassThru
$out=[ordered]@{dose=[int]$Dose;pid=$process.Id;utc=[DateTime]::UtcNow.ToString('o');save=$source.name;sha256=$source.sha256;
 protocolSha256=$sourceProtocol.sha256;bridge=$previousLaunch.bridge;android=$previousLaunch.android;flags=$flags}
$out|ConvertTo-Json|Set-Content -LiteralPath $recordFile
$out|ConvertTo-Json -Compress