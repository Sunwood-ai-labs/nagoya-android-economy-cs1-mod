[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ManagedDirectory,
    [Parameter(Mandatory)][string]$HarmonyAssembly,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '.build')
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v3.5/csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The .NET Framework 3.5 C# compiler is required.' }
$references = @('ICities.dll', 'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'ColossalManaged.dll', 'UnityEngine.dll') |
    ForEach-Object { "/reference:$(Join-Path (Resolve-Path -LiteralPath $ManagedDirectory) $_)" }
$references += "/reference:$((Resolve-Path -LiteralPath $HarmonyAssembly).Path)"
$sources = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' -File | Sort-Object Name).FullName
$output = New-Item -Path $OutputDirectory -ItemType Directory -Force
$dll = Join-Path $output.FullName 'SkylinesAgentBridge.dll'
& $compiler /nologo /target:library /optimize+ "/out:$dll" $references $sources
if ($LASTEXITCODE -ne 0) { throw "Bridge build failed ($LASTEXITCODE)." }
Get-FileHash -LiteralPath $dll -Algorithm SHA256
