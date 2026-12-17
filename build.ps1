# Builds EzFlowEtabs.dll into .\dist (add -Test to run the checks in a separate ETABS 21).
param([switch]$Test)
$ErrorActionPreference = 'Stop'
dotnet build "$PSScriptRoot\src\EzFlowEtabs.csproj" -c Release -nologo -v q
if ($LASTEXITCODE) { throw 'Build failed.' }
New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
Copy-Item "$PSScriptRoot\src\bin\Release\net48\EzFlowEtabs.dll" "$PSScriptRoot\dist" -Force
if ($Test) {
    dotnet build "$PSScriptRoot\tests\EzFlowEtabsTests.csproj" -c Release -nologo -v q
    & "$PSScriptRoot\tests\bin\Release\net48\EzFlowEtabsTests.exe"
}
