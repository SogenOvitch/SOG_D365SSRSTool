<#
.SYNOPSIS
    Publishes D365SSRSTool: the app as one self-contained exe, the engine beside it in .\engine.

.DESCRIPTION
    - D365SSRSTool.exe (net10.0-windows): self-contained single file for win-x64, runs without .NET installed.
    - engine\D365SSRSTool.Engine.exe (net48): a folder, not a single file. .NET Framework 4.8 cannot be self-contained
      (it ships with Windows 10/11), and the engine must not embed the F&O DLLs: it loads them at run time from the
      Visual Studio F&O extension (DynamicsVSTools), so it runs only on a devbox with Visual Studio and the F&O tools.
    - xpp\: the SOG_SSRS model (X++ source of the capture helper) and install-SOG_SSRS.ps1, which installs and builds
      it on a devbox.

    The first run downloads the win-x64 runtime packs (Microsoft.NETCore.App.Runtime.win-x64,
    Microsoft.WindowsDesktop.App.Runtime.win-x64) from nuget.org if they are not in the NuGet cache.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -Output C:\Tools\D365SSRSTool
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Output
)

$ErrorActionPreference = 'Stop'
# Not a default in param(): Windows PowerShell leaves $PSScriptRoot empty there when started with -File.
if (-not $Output) { $Output = Join-Path $PSScriptRoot 'publish' }

$app    = Join-Path $PSScriptRoot 'src\D365SSRSTool\D365SSRSTool.csproj'
$engine = Join-Path $PSScriptRoot 'src\D365SSRSTool.Engine\D365SSRSTool.Engine.csproj'
$engineOutput = Join-Path $Output 'engine'

if (Test-Path $Output) { Remove-Item -Recurse -Force $Output }

Write-Host "Publishing the app to $Output"
dotnet publish $app -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $Output
if ($LASTEXITCODE -ne 0) { throw "App publish failed ($LASTEXITCODE)." }

Write-Host "Building the engine to $engineOutput"
dotnet build $engine -c $Configuration -o $engineOutput
if ($LASTEXITCODE -ne 0) { throw "Engine build failed ($LASTEXITCODE)." }

# Debug symbols and XML docs are not part of the delivery.
Get-ChildItem $Output -Recurse -Include '*.pdb', '*.xml' |
    Where-Object { $_.Name -notlike '*.config' } |
    Remove-Item -Force

# The SOG_SSRS model (X++ sources and its install script), after the clean-up above: its elements are XML files.
$xppOutput = Join-Path $Output 'xpp'
Write-Host "Copying the SOG_SSRS model to $xppOutput"
Copy-Item -Recurse (Join-Path $PSScriptRoot 'xpp') $xppOutput
Get-ChildItem $xppOutput -Directory -Recurse | Where-Object { $_.Name -in 'bin', 'XppMetadata' } | Remove-Item -Recurse -Force
Get-ChildItem $xppOutput -File -Recurse -Include 'BuildModelResult*', 'BuildProjectResult*' | Remove-Item -Force

Write-Host ''
Write-Host "Done: $(Join-Path $Output 'D365SSRSTool.exe')"
Write-Host "      $(Join-Path $engineOutput 'D365SSRSTool.Engine.exe')"
Write-Host "      $(Join-Path $xppOutput 'install-SOG_SSRS.ps1') (the X++ capture helper, for a devbox)"
