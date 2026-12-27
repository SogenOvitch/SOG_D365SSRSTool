<#
.SYNOPSIS
    Installs the SOG_SSRS model (D365SSRSTool's helpers in Finance and Operations) on a devbox and builds it.

.DESCRIPTION
    SOG_SSRS holds SOG_ReportDataCapture, the class that captures the data a report data provider filled, for the
    tool's preview (Data, Import...). This script:
    1. puts the SOG_SSRS package into the packages folder: a link to this folder (-Mode Link, the default: edits made
       in Visual Studio land here) or a copy (-Mode Copy). A link also gives NETWORK SERVICE, the account of the AOS
       and the batch service, read access to this folder's SOG_SSRS: without it neither starts;
    2. builds it with the X++ compiler (xppc) and the label compiler (LabelC) of that packages folder, as Visual Studio's
       "Build model" does;
    3. says what is left: restart the web service (iisreset) so the AOS loads the new model, and refresh the models
       in Visual Studio (Dynamics 365, Model management, Refresh models) to see it there.
    Nothing else is changed: no database synchronization is needed (the model has classes and labels only).

    Run it as administrator on the devbox, with Visual Studio closed or the model not open. For other environments
    build a deployable package from Visual Studio or the build pipeline instead.

.PARAMETER PackagesFolder
    The packages folder of the AOS. Default: C:\AOSService\PackagesLocalDirectory, or K:\AOSService\... when that is
    where the AOS is.

.PARAMETER Mode
    Link (default) or Copy.

.PARAMETER Uninstall
    Removes SOG_SSRS from the packages folder (the link only, or the copy) and builds nothing. The read access given for
    a link stays.

.EXAMPLE
    .\install-SOG_SSRS.ps1
    .\install-SOG_SSRS.ps1 -Mode Copy
    .\install-SOG_SSRS.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string] $PackagesFolder,
    [ValidateSet('Link', 'Copy')] [string] $Mode = 'Link',
    [switch] $Uninstall
)

$ErrorActionPreference = 'Stop'
$model = 'SOG_SSRS'
$source = Join-Path $PSScriptRoot $model

if (-not $PackagesFolder) {
    $PackagesFolder = @('C:\AOSService\PackagesLocalDirectory', 'K:\AOSService\PackagesLocalDirectory') |
        Where-Object { Test-Path (Join-Path $_ 'bin\xppc.exe') } | Select-Object -First 1
    if (-not $PackagesFolder) { throw 'No packages folder with bin\xppc.exe found: pass -PackagesFolder.' }
}
$compiler = Join-Path $PackagesFolder 'bin\xppc.exe'
if (-not (Test-Path $compiler)) { throw "$PackagesFolder has no bin\xppc.exe: is it the packages folder of the AOS?" }

# This model's former name: the same class in two models does not work.
$former = Join-Path $PackagesFolder 'SOG_REP'
if (-not $Uninstall -and (Test-Path $former)) {
    throw "$former is this model under its former name, with the same class: remove it first. Nothing was changed."
}

$target = Join-Path $PackagesFolder $model
$existing = Get-Item $target -ErrorAction SilentlyContinue
$isLink = $existing -and ($existing.Attributes -band [IO.FileAttributes]::ReparsePoint)

if ($existing) {
    if (-not $Uninstall -and -not $isLink) {
        throw "$target exists and is not a link: remove it first (-Uninstall), or build it from Visual Studio."
    }
    # A junction is removed as a link: its target, this folder, is left alone.
    if ($isLink) { cmd /c rmdir "$target" | Out-Null } else { Remove-Item -Recurse -Force $target }
    Write-Host "Removed $target."
}
if ($Uninstall) {
    Write-Host 'Restart the web service (iisreset) so the AOS unloads the model.'
    return
}

if ($Mode -eq 'Link') {
    # The AOS and the batch service run as NETWORK SERVICE (S-1-5-20) and read a link with its target's permissions.
    # One unreadable package, such as a clone under C:\Users, stops both at start-up.
    icacls "$source" /grant '*S-1-5-20:(OI)(CI)RX' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not give NETWORK SERVICE read access to $source. Nothing was linked." }
    Write-Host "Gave NETWORK SERVICE read access to $source."
    cmd /c mklink /J "$target" "$source" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not link $target to $source." }
    Write-Host "Linked $target to $source."
}
else {
    Copy-Item -Recurse $source $target
    Get-ChildItem $target -Directory -Recurse | Where-Object { $_.Name -in 'bin', 'XppMetadata', 'Resources' } | Remove-Item -Recurse -Force
    Write-Host "Copied $source to $target."
}

$output = Join-Path $target 'bin'
$log = Join-Path $target 'BuildModelResult.log'
New-Item -ItemType Directory -Force $output | Out-Null
& $compiler "-metadata=$PackagesFolder" "-compilermetadata=$PackagesFolder" "-modelmodule=$model" "-output=$output" `
            "-referenceFolder=$PackagesFolder" "-refPath=$(Join-Path $PackagesFolder 'bin')" "-log=$log" | Out-Null
$exit = $LASTEXITCODE
Get-Content $log | Where-Object { $_ -match '^(Compile Error|Errors|Warnings)' } | ForEach-Object { Write-Host $_ }
if ($exit -ne 0) { throw "The build of $model failed (xppc exit code $exit): see $log." }

# The X++ compiler leaves the label files out: without this, D365 shows the ids instead of the texts.
$labels = & (Join-Path $PackagesFolder 'bin\LabelC.exe') "-metadata=$PackagesFolder" "-output=$target" "-modelmodule=$model"
if ($LASTEXITCODE -ne 0) { $labels | Out-Host; throw "The labels of $model could not be compiled (LabelC exit code $LASTEXITCODE)." }

Write-Host "Built $model into $output."
Write-Host 'Left to do: restart the web service (iisreset), then refresh the models in Visual Studio.'
Write-Host 'Then run the capture from the browser: <environment URL>/?mi=SysClassRunner&cls=SOG_ReportDataCapture'
