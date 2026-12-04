$ErrorActionPreference='Stop'
$map=Split-Path $PSScriptRoot
$source=Join-Path $map '2026-11-28-zoned-asphalt/continuous/reproduce/bridge/src'
$previous=Join-Path $map '2026-11-29-android-co-creation/build/bridge'
$stage=Join-Path $PSScriptRoot 'build/bridge'
New-Item -Path $stage -ItemType Directory -Force | Out-Null
function Patch([string]$text,[string]$old,[string]$replacement){
    $old=$old.Replace([string][char]13,'')
    if(([regex]::Matches($text,[regex]::Escape($old))).Count -ne 1){throw "Source anchor changed: $old"}
    return $text.Replace($old,$replacement.Replace([string][char]13,''))
}
$co=(Get-Content -Raw -LiteralPath (Join-Path $previous 'NagoyaCoexistence.cs')).Replace([string][char]13,'')
$co=Patch $co 'if (!IsTrial() || money != null) return;' 'if (!IsTrial() || money != null || pilot != null) return;'
$co=Patch $co '                money=new Harmony(PatchId);' @"
                if(!NagoyaEconomyTrial.Enabled)
                {
                    money=new Harmony(PatchId);
"@
$co=Patch $co '                LaunchPilot();' @"
                }
                LaunchPilot();
"@
$co=Patch $co @"
            if(money==null) return;
            money.UnpatchAll(PatchId);
"@ '            if(money!=null) money.UnpatchAll(PatchId);'
$co=Patch $co '        internal static CommandResult Relations()' @"
        internal static System.Collections.Generic.HashSet<uint> EconomyAndroidIds()
        {
            var all = (uint[])pilot.GetType().GetField("residents",Instance).GetValue(pilot);
            return new System.Collections.Generic.HashSet<uint>(all);
        }

        internal static CommandResult Relations()
"@
[IO.File]::WriteAllText((Join-Path $stage 'NagoyaCoexistence.cs'),$co)
$demand=(Get-Content -Raw -LiteralPath (Join-Path $previous 'NagoyaMaxDemand.cs')).Replace([string][char]13,'')
$demand=Patch $demand '            z.m_fullDemand=true;' @"
            if(NagoyaEconomyTrial.Enabled)
            {
                z.m_fullDemand=false;
                return;
            }
            z.m_fullDemand=true;
"@
[IO.File]::WriteAllText((Join-Path $stage 'NagoyaMaxDemand.cs'),$demand)
$api=(Get-Content -Raw -LiteralPath (Join-Path $source 'ApiServer.cs')).Replace([string][char]13,'')
$anchor='            if(request.Method=="GET"&&request.Path=="/state/nagoya-coexistence")'
$api=Patch $api $anchor @"
            if(request.Method=="GET" && request.Path=="/state/nagoya-economy-trial")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.State);
            if(request.Method=="POST" && request.Path=="/commands/nagoya-economy-prepare")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.Prepare);
            if(request.Method=="POST" && request.Path=="/commands/nagoya-economy-start")
                return RunNagoyaSimulationCommand(NagoyaEconomyTrial.Start);
$anchor
"@
[IO.File]::WriteAllText((Join-Path $stage 'ApiServer.cs'),$api)
$replaced=@('NagoyaCoexistence.cs','NagoyaMaxDemand.cs','ApiServer.cs')
$original=Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Where-Object Name -notin $replaced
$sources=@($original.FullName)+@($replaced | ForEach-Object {Join-Path $stage $_})+@(Join-Path $PSScriptRoot 'NagoyaEconomyTrial.cs')
$managed='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities_Data/Managed'
$harmony=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods/CitiesHarmony/CitiesHarmony.Harmony.dll'
$references=@('ICities.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','ColossalManaged.dll','UnityEngine.dll') | ForEach-Object {"/reference:$(Join-Path $managed $_)"}
$references+=@("/reference:$harmony")
$output=Join-Path $stage 'SkylinesAgentBridge.dll'
& "$env:WINDIR/Microsoft.NET/Framework64/v3.5/csc.exe" /nologo /target:library /optimize+ /debug- "/out:$output" $references $sources
if($LASTEXITCODE -ne 0){throw 'Citywide economy bridge failed to compile'}
Get-FileHash -LiteralPath $output
