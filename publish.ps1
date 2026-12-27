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
    - LICENSE and licenses\: this program's licence, and those of the packages and of the .NET runtime it ships.

    -Zip also writes artifacts\D365SSRSTool-<version>.zip, the file to attach to a release; the version is the one of
    Directory.Build.props.

    The first run downloads the win-x64 runtime packs (Microsoft.NETCore.App.Runtime.win-x64,
    Microsoft.WindowsDesktop.App.Runtime.win-x64) from nuget.org if they are not in the NuGet cache.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -Output C:\Tools\D365SSRSTool
    .\publish.ps1 -Zip
#>
[CmdletBinding()]
param(
    [string] $Configuration = 'Release',
    [string] $Output,
    [switch] $Zip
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
New-Item -ItemType Directory (Join-Path $xppOutput 'SOG_SSRS') | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'xpp\*.ps1') $xppOutput
# Not what a build adds beside them (bin, Resources, XppMetadata, logs).
Copy-Item -Recurse (Join-Path $PSScriptRoot 'xpp\SOG_SSRS\Descriptor'), (Join-Path $PSScriptRoot 'xpp\SOG_SSRS\SOG_SSRS') (Join-Path $xppOutput 'SOG_SSRS')

# The licences of what is shipped: the packages whose assemblies are in the output (a package used to build only has
# '_._' placeholders in NuGet's assets file), and the .NET runtime inside the exe.
Write-Host "Collecting the licences"
Copy-Item (Join-Path $PSScriptRoot 'LICENSE') $Output
$licenses = Join-Path $Output 'licenses'
New-Item -ItemType Directory $licenses | Out-Null
$shipped = @{}
$packageFolders = @()
foreach ($project in $app, $engine) {
    $assets = Get-Content (Join-Path (Split-Path $project) 'obj\project.assets.json') -Raw | ConvertFrom-Json
    $packageFolders += $assets.packageFolders.PSObject.Properties.Name
    foreach ($target in $assets.targets.PSObject.Properties.Value) {
        foreach ($library in $target.PSObject.Properties) {
            if ($library.Value.type -ne 'package' -or -not $library.Value.runtime) { continue }
            if (@($library.Value.runtime.PSObject.Properties.Name | Where-Object { $_ -notlike '*/_._' })) { $shipped[$library.Name] = $true }
        }
    }
    foreach ($framework in $assets.project.frameworks.PSObject.Properties.Value) {
        foreach ($pack in $framework.downloadDependencies) {
            if ($pack.name -notin 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64') { continue }
            $shipped["$($pack.name)/$($pack.version.Trim('[', ']').Split(',')[0])"] = $true
        }
    }
}
$list = foreach ($package in $shipped.Keys | Sort-Object) {
    $id, $version = $package.Split('/')
    $folder = $packageFolders | ForEach-Object { Join-Path $_ "$id\$version".ToLowerInvariant() } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $folder) { throw "The package $package is not in the NuGet folders: its licence cannot be copied." }

    [xml] $nuspec = Get-Content (Get-ChildItem $folder -Filter '*.nuspec').FullName -Raw
    $license = $nuspec.package.metadata.license
    $terms = if ($license -and $license.type -eq 'expression') { $license.InnerText } else { 'its own terms' }
    $authors = $nuspec.package.metadata.authors
    $title = if ($authors -and $authors -ne $id) { "$id $version, by $authors" } else { "$id $version" }   # NuGet's default: the id
    $files = @(Get-ChildItem $folder -File) + @(Get-ChildItem (Join-Path $folder 'license') -File -ErrorAction SilentlyContinue) |
        Where-Object { $_.Name -match 'licen[sc]e|third-?party-?notices' }
    if ($files) {
        $copy = New-Item -ItemType Directory (Join-Path $licenses $id)
        $files | Copy-Item -Destination $copy
        "${title}: $terms, see $id\"
    }
    elseif ($terms -eq 'its own terms') { throw "The package $package has no licence file." }
    else { "${title}: $terms" }
}
@(
    'D365SSRSTool is under the MIT licence (LICENSE, one folder up). It ships the components below, each under its own licence.'
    ''
    "Microsoft Report Viewer and Microsoft System CLR Types (the Microsoft.ReportViewer.* and Microsoft.SqlServer.Types files in"
    "engine\) are Microsoft software, not covered by the MIT licence. By using or passing on D365SSRSTool, you agree to Microsoft's"
    'licence terms for them, in the folders named below.'
    ''
    $list
) | Set-Content (Join-Path $licenses 'README.txt') -Encoding UTF8

if ($Zip) {
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Output 'D365SSRSTool.exe')).ProductVersion.Split('+')[0]
    $artifacts = New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot 'artifacts')
    $zipPath = Join-Path $artifacts "D365SSRSTool-$version.zip"
    Write-Host "Zipping $zipPath"
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $root = (Resolve-Path $Output).Path.TrimEnd('\')
    $archive = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        # One by one: Compress-Archive of Windows PowerShell writes '\' in the names, which the zip format does not allow.
        foreach ($file in Get-ChildItem $root -Recurse -File) {
            $name = 'D365SSRSTool/' + $file.FullName.Substring($root.Length + 1).Replace('\', '/')
            [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, 'Optimal')
        }
    }
    finally { $archive.Dispose() }
}

Write-Host ''
Write-Host "Done: $(Join-Path $Output 'D365SSRSTool.exe')"
Write-Host "      $(Join-Path $engineOutput 'D365SSRSTool.Engine.exe')"
Write-Host "      $(Join-Path $xppOutput 'install-SOG_SSRS.ps1') (the X++ capture helper, for a devbox)"
