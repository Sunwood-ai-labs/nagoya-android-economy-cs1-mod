$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path $PSScriptRoot) '2026-11-28-zoned-asphalt/continuous/reproduce/bridge/src'
$managed='<STEAM_LIBRARY>/steamapps/common/Cities_Skylines/Cities_Data/Managed'
$harmony=Join-Path $env:LOCALAPPDATA 'Colossal Order/Cities_Skylines/Addons/Mods/CitiesHarmony/CitiesHarmony.Harmony.dll'
$stage=Join-Path $PSScriptRoot 'build/bridge'
New-Item -Path $stage -ItemType Directory -Force | Out-Null
function Replace-Source([string]$text,[string]$old,[string]$new) {
    if ([regex]::Matches($text,[regex]::Escape($old)).Count -ne 1) { throw "Bridge source anchor changed: $old" }
    return $text.Replace($old,$new)
}
$name='NagoyaCoexistence.cs'
$text=Get-Content -Raw -LiteralPath (Join-Path $source $name)
$text=Replace-Source $text '            var restore=pilotType.GetMethod("RestoreSavedResidents",Instance);' @"
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-nagoya-co-creation")>=0 &&
                NagoyaMaxDemand.IsCoCreationSave(NagoyaMapJob.RequestedMap))
            {
                var enable=pilotType.GetMethod("EnableNativeMapDeliveries",Instance);
                if(enable==null) throw new MissingMethodException("The Android Life runtime lacks native map deliveries.");
                enable.Invoke(pilot,null);
            }
            var restore=pilotType.GetMethod("RestoreSavedResidents",Instance);
"@
[IO.File]::WriteAllText((Join-Path $stage $name),$text)
$name='NagoyaMaxDemand.cs'
$text=Get-Content -Raw -LiteralPath (Join-Path $source $name)
$text=Replace-Source $text '        internal static bool IsDemandSave(string name)' @"
        internal static bool IsCoCreationSave(string name)
        {
            return name==JoinedAsphalt || name==JoinedAsphalt+"-CoCreation";
        }

        internal static bool IsDemandSave(string name)
"@
$text=Replace-Source $text 'name==ZonedAsphalt||name==JoinedAsphalt;' 'name==ZonedAsphalt||IsCoCreationSave(name);'
[IO.File]::WriteAllText((Join-Path $stage $name),$text)
$original=Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Where-Object Name -notin @('NagoyaCoexistence.cs','NagoyaMaxDemand.cs')
$sources=@($original.FullName)+@((Join-Path $stage 'NagoyaCoexistence.cs'),(Join-Path $stage 'NagoyaMaxDemand.cs'))
$references=@('ICities.dll','Assembly-CSharp.dll','Assembly-CSharp-firstpass.dll','ColossalManaged.dll','UnityEngine.dll') | ForEach-Object {"/reference:$(Join-Path $managed $_)"}
$references+=@("/reference:$harmony")
$output=Join-Path $stage 'SkylinesAgentBridge.dll'
& "$env:WINDIR/Microsoft.NET/Framework64/v3.5/csc.exe" /nologo /target:library /optimize+ /debug- "/out:$output" $references $sources
if($LASTEXITCODE -ne 0){throw 'Nagoya co-creation bridge failed to compile'}
Get-FileHash -LiteralPath $output