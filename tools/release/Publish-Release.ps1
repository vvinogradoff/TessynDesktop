<#
.SYNOPSIS
  Builds a Tessyn release package locally; the same script the release workflow runs (FR.35).

.DESCRIPTION
  Publishes the WPF client and the daemon host self-contained for win-x64 (no trimming, no single file) into separate folders, assembles
  the client at the package root with the host in host\, adds LICENSE and THIRD-PARTY-NOTICES.txt, zips it to Tessyn-<version>-win-x64.zip
  and writes <zip>.sha256 ("<lowercase hex>  <file name>").

  -Phase lets the workflow sign between the two halves: Build publishes and assembles, Package zips and hashes what is in the package
  folder, All does both.

.PARAMETER BuildNumber  The fourth part of the version (1.2.0.<BuildNumber>); CI passes the run number. Default 0.
.PARAMETER OutDir       Output root; default .release-out under the repo (git-ignored).
.PARAMETER Phase        All (default), Build or Package.
#>
param(
	[ValidateRange(0, 65535)][int]$BuildNumber = 0,
	[string]$OutDir,
	[ValidateSet('All', 'Build', 'Package')][string]$Phase = 'All'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutDir) { $OutDir = Join-Path $repo '.release-out' }
$OutDir = [System.IO.Path]::GetFullPath($OutDir)

$props = [xml](Get-Content (Join-Path $repo 'code\Directory.Build.props') -Raw)
$prefix = ($props.Project.PropertyGroup.VersionPrefix | Where-Object { $_ } | Select-Object -First 1)
$version = "$prefix.$BuildNumber"
$name = "Tessyn-$version-win-x64"
$work = Join-Path $OutDir 'work'
$package = Join-Path $OutDir $name
$zip = Join-Path $OutDir "$name.zip"

function Invoke-Native([string]$Description, [scriptblock]$Command) {
	& $Command
	if ($LASTEXITCODE -ne 0) { throw "$Description failed with exit code $LASTEXITCODE" }
}

if ($Phase -in 'All', 'Build') {
	Write-Host "Building Tessyn $version into $OutDir"
	if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
	New-Item -ItemType Directory -Force $work | Out-Null

	foreach ($project in @(@{ Name = 'wpf'; Path = 'code\TessynDesktop.WPF' }, @{ Name = 'host'; Path = 'code\TessynDesktop' })) {
		Invoke-Native "dotnet publish $($project.Path)" {
			dotnet publish (Join-Path $repo $project.Path) -c Release -r win-x64 --self-contained `
				-p:BuildNumber=$BuildNumber -p:DebugType=none -o (Join-Path $work $project.Name)
		}
	}

	# The client at the root, the daemon host in host\ (the layout DaemonHostLauncher expects).
	New-Item -ItemType Directory -Force $package | Out-Null
	Copy-Item (Join-Path $work 'wpf\*') $package -Recurse -Force
	New-Item -ItemType Directory -Force (Join-Path $package 'host') | Out-Null
	Copy-Item (Join-Path $work 'host\*') (Join-Path $package 'host') -Recurse -Force
	Copy-Item (Join-Path $repo 'LICENSE') $package
	Copy-Item (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') $package

	foreach ($required in 'TessynDesktop.WPF.exe', 'host\TessynDesktop.exe', 'LICENSE', 'THIRD-PARTY-NOTICES.txt') {
		if (-not (Test-Path (Join-Path $package $required))) { throw "The package lacks $required" }
	}
}

if ($Phase -in 'All', 'Package') {
	if (-not (Test-Path $package)) { throw "Nothing to package: $package does not exist (run -Phase Build first)" }
	if (Test-Path $zip) { Remove-Item $zip -Force }
	# Entries are written one by one with '/' separators: Compress-Archive and ZipFile.CreateFromDirectory in Windows PowerShell 5.1 write
	# backslashes into the entry names, which breaks the zip format for other tools.
	Add-Type -AssemblyName System.IO.Compression
	Add-Type -AssemblyName System.IO.Compression.FileSystem
	$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
	try {
		$root = $package.TrimEnd('\') + '\'
		foreach ($file in Get-ChildItem $package -Recurse -File) {
			$entryName = $file.FullName.Substring($root.Length).Replace('\', '/')
			[void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal)
		}
	}
	finally { $archive.Dispose() }

	$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
	# ASCII, no BOM: "<hash>  <file name>", the format sha256sum reads.
	[System.IO.File]::WriteAllText("$zip.sha256", "$hash  $(Split-Path $zip -Leaf)`n", [System.Text.Encoding]::ASCII)
	Write-Host "Package: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
	Write-Host "SHA-256: $hash"
}

# For the workflow: the version and the package paths.
if ($env:GITHUB_OUTPUT) {
	"version=$version" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8
	"zip=$zip" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8
	"package=$package" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8
}
