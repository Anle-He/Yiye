param(
    [string]$Version = "",
    [string]$NumericVersion = "",
    [string]$DotnetPath = "dotnet",
    [string]$IsccPath = "",
    [string]$ExpectedIsccVersion = "6.7.3",
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repositoryRoot "src\Yiye.App\Yiye.App.csproj"
$mcpProjectPath = Join-Path $repositoryRoot "src\Yiye.Mcp\Yiye.Mcp.csproj"
$publishDirectory = Join-Path $repositoryRoot "artifacts\win-x64"
$installerDirectory = Join-Path $repositoryRoot "artifacts\installer"
$installerScript = Join-Path $repositoryRoot "installer\Yiye.iss"

function Get-ProjectProperty([string]$Name) {
    $value = & $DotnetPath msbuild $projectPath -nologo "-getProperty:$Name"
    if ($LASTEXITCODE -ne 0) {
        throw "Could not read project property '$Name'."
    }
    return ($value | Select-Object -Last 1).Trim()
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-ProjectProperty "Version"
}
if ([string]::IsNullOrWhiteSpace($NumericVersion)) {
    $NumericVersion = Get-ProjectProperty "FileVersion"
}
if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z.+-]*$') {
    throw "Version '$Version' is not safe for an artifact file name."
}
if ($NumericVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') {
    throw "Numeric version '$NumericVersion' must contain four numeric components."
}

if ([string]::IsNullOrWhiteSpace($IsccPath)) {
    $isccCandidates = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe"
    )
    $IsccPath = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

if ([string]::IsNullOrWhiteSpace($IsccPath) -or -not (Test-Path -LiteralPath $IsccPath -PathType Leaf)) {
    throw "Inno Setup 6 compiler was not found."
}
# Some Inno Setup builds have a 0.0.0.0 PE version; query the compiler engine itself.
$versionProbe = @'
[Setup]
AppName=YiyeToolchainProbe
AppVersion=0
DefaultDirName={tmp}\YiyeToolchainProbe
CreateAppDir=no
Uninstallable=no
Output=no
'@
$probeOutput = $versionProbe | & $IsccPath "/O$installerDirectory" /O- - 2>&1
if ($LASTEXITCODE -ne 0) {
    throw "Could not query Inno Setup compiler version: $($probeOutput -join [Environment]::NewLine)"
}
$versionMatch = [Regex]::Match(($probeOutput -join "`n"), '(?m)^Compiler engine version: Inno Setup (\d+\.\d+\.\d+(?:\.\d+)?)\s*$')
if (-not $versionMatch.Success) {
    throw "Inno Setup compiler did not report its engine version."
}
$actualIsccVersion = $versionMatch.Groups[1].Value
if ($actualIsccVersion -notmatch "^$([Regex]::Escape($ExpectedIsccVersion))(?:\.|$)") {
    throw "Inno Setup compiler version '$actualIsccVersion' does not match required version '$ExpectedIsccVersion'."
}

# Keep the previous build until the compiler and both output locations have passed preflight.
$artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot "artifacts"))
$outputs = @($publishDirectory, $installerDirectory)
foreach ($path in @($artifactsRoot) + $outputs) {
    $resolved = [System.IO.Path]::GetFullPath($path)
    if ($resolved -ne $artifactsRoot -and [System.IO.Path]::GetDirectoryName($resolved) -ne $artifactsRoot) {
        throw "Refusing to clear output outside the repository artifacts directory."
    }
    if ((Test-Path -LiteralPath $resolved) -and
        ((Get-Item -LiteralPath $resolved -Force).Attributes -band [System.IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to clear linked output directory '$resolved'."
    }
}
foreach ($outputDirectory in $outputs) {
    if (Test-Path -LiteralPath $outputDirectory) {
        Remove-Item -LiteralPath $outputDirectory -Recurse -Force
    }
}

$publishArguments = @(
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "false",
    "-p:PublishSingleFile=false",
    "-p:Version=$Version",
    "-p:FileVersion=$NumericVersion",
    "-p:AssemblyVersion=$NumericVersion"
)
if ($NoRestore) {
    $publishArguments += "--no-restore"
}

function Publish-Project([string]$Project, [string]$Destination, [string[]]$RequiredFiles) {
    & $DotnetPath publish $Project @publishArguments -o $Destination
    if ($LASTEXITCODE -ne 0) {
        throw "Publish failed for '$Project' with exit code $LASTEXITCODE."
    }

    $missingFiles = $RequiredFiles | Where-Object {
        -not (Test-Path -LiteralPath (Join-Path $Destination $_) -PathType Leaf)
    }
    if ($missingFiles) {
        throw "Publish output for '$Project' is missing: $($missingFiles -join ', ')."
    }
    if (-not (Get-ChildItem -LiteralPath $Destination -Recurse -File -Filter "e_sqlite3.dll" | Select-Object -First 1)) {
        throw "Publish output for '$Project' is missing the SQLite native runtime."
    }
}

$desktopFiles = @(
    "Yiye.App.exe",
    "Yiye.App.dll",
    "Yiye.App.deps.json",
    "Yiye.App.runtimeconfig.json",
    "Yiye.Core.dll",
    "Microsoft.Data.Sqlite.dll",
    "MaterialDesignThemes.Wpf.dll",
    "MaterialDesignColors.dll"
)
Publish-Project $projectPath $publishDirectory $desktopFiles

$mcpDirectory = Join-Path $publishDirectory "mcp"
$mcpVersionsDirectory = Join-Path $mcpDirectory "versions"
$pendingMcpDirectory = Join-Path $mcpVersionsDirectory "pending"
$mcpFiles = @(
    "Yiye.Mcp.exe",
    "Yiye.Mcp.dll",
    "Yiye.Mcp.deps.json",
    "Yiye.Mcp.runtimeconfig.json",
    "ModelContextProtocol.Core.dll",
    "Yiye.Core.dll",
    "Microsoft.Data.Sqlite.dll"
)
Publish-Project $mcpProjectPath $pendingMcpDirectory $mcpFiles
if (Get-ChildItem -LiteralPath $pendingMcpDirectory -File -Recurse |
    Where-Object { $_.Name -match '^(Yiye\.App\.|MaterialDesign|Microsoft\.Xaml\.Behaviors\.)' }) {
    throw "The MCP publish contains desktop dependencies."
}

# An active server holds its own files open. Keep each published payload at an immutable path.
$payloadEntries = Get-ChildItem -LiteralPath $pendingMcpDirectory -File -Recurse |
    Sort-Object FullName | ForEach-Object {
        $relativePath = $_.FullName.Substring($pendingMcpDirectory.Length + 1)
        $fileHash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        "$relativePath $fileHash"
    }
$sha256 = [System.Security.Cryptography.SHA256]::Create()
try {
    $payloadId = [BitConverter]::ToString(
        $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($payloadEntries -join "`n"))).Replace("-", "").ToLowerInvariant()
}
finally {
    $sha256.Dispose()
}
Rename-Item -LiteralPath $pendingMcpDirectory -NewName $payloadId
Copy-Item -LiteralPath (Join-Path $repositoryRoot "installer\launch-mcp.cmd") -Destination $mcpDirectory
Set-Content -LiteralPath (Join-Path $mcpDirectory "current.txt") -Value $payloadId -Encoding Ascii

# The first MCP layout placed server-only files beside the desktop executable.
$legacyMcpFiles = @(
    "Yiye.Mcp.exe", "Yiye.Mcp.dll", "Yiye.Mcp.deps.json", "Yiye.Mcp.runtimeconfig.json", "Yiye.Mcp.pdb",
    "ModelContextProtocol.Core.dll", "Microsoft.Extensions.AI.Abstractions.dll",
    "Microsoft.Extensions.DependencyInjection.Abstractions.dll", "Microsoft.Extensions.Logging.Abstractions.dll"
) | Where-Object { -not (Test-Path -LiteralPath (Join-Path $publishDirectory $_) -PathType Leaf) }

& $IsccPath "/DAppVersion=$Version" "/DAppNumericVersion=$NumericVersion" "/DLegacyMcpFiles=$($legacyMcpFiles -join ',')" $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $repositoryRoot "artifacts\installer\Yiye-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $installerPath)) {
    throw "Installer output was not created."
}

Get-Item -LiteralPath $installerPath
