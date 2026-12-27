$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:NUGET_PACKAGES = Join-Path $root ".work\nuget"
$env:DOTNET_CLI_HOME = Join-Path $root ".work\cli"
if(Test-Path .work\dotnet\dotnet.exe){
    $env:DOTNET_ROOT = (Resolve-Path .work\dotnet).Path
    $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
}
