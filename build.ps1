param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$localSdk = Join-Path $env:LOCALAPPDATA 'CodexCache\dotnet-sdk-8\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localSdk) {
    $localSdk
} else {
    (Get-Command dotnet -ErrorAction Stop).Source
}

if (-not (& $dotnet --list-sdks)) {
    throw '.NET 8 SDK is not installed. Install it from https://dotnet.microsoft.com/download/dotnet/8.0 and retry.'
}

$testProject = Join-Path $projectRoot 'tests\CpuPowerTempOverlay.Core.Tests\CpuPowerTempOverlay.Core.Tests.csproj'
$appProject = Join-Path $projectRoot 'src\CpuPowerTempOverlay\CpuPowerTempOverlay.csproj'
$publishDirectory = Join-Path $projectRoot 'artifacts\win-x64'
$pawnIoVersion = '2.2.0'
$pawnIoExpectedHash = '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'
$pawnIoDownloadUrl = "https://github.com/namazso/PawnIO.Setup/releases/download/$pawnIoVersion/PawnIO_setup.exe"
$pawnIoVendorDirectory = Join-Path $projectRoot 'vendor'
$pawnIoInstaller = Join-Path $pawnIoVendorDirectory "PawnIO_setup-$pawnIoVersion.exe"
$pawnIoPartialInstaller = "$pawnIoInstaller.partial"

if (Test-Path -LiteralPath $publishDirectory) {
    $expectedArtifactsRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts')) + [IO.Path]::DirectorySeparatorChar
    $resolvedPublishDirectory = [IO.Path]::GetFullPath($publishDirectory)
    if (-not $resolvedPublishDirectory.StartsWith($expectedArtifactsRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to clean a path outside the project artifacts directory: $resolvedPublishDirectory"
    }

    Remove-Item -LiteralPath $resolvedPublishDirectory -Recurse -Force
}

& $dotnet run --project $testProject --configuration Release
if ($LASTEXITCODE -ne 0) {
    throw 'Sensor aggregation tests failed.'
}

if (Test-Path -LiteralPath $pawnIoInstaller) {
    $existingHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $pawnIoInstaller).Hash
    if ($existingHash -ne $pawnIoExpectedHash) {
        Remove-Item -LiteralPath $pawnIoInstaller -Force
    }
}

if (-not (Test-Path -LiteralPath $pawnIoInstaller)) {
    New-Item -ItemType Directory -Force -Path $pawnIoVendorDirectory | Out-Null
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if ($winget) {
        & $winget.Source download --id namazso.PawnIO --exact --version $pawnIoVersion `
            --download-directory $pawnIoVendorDirectory --accept-source-agreements `
            --accept-package-agreements --disable-interactivity
        if ($LASTEXITCODE -eq 0) {
            $wingetInstaller = Get-ChildItem -LiteralPath $pawnIoVendorDirectory -File |
                Where-Object { $_.Name -like "PawnIO_${pawnIoVersion}_*" } |
                Sort-Object LastWriteTime -Descending |
                Select-Object -First 1
            if ($wingetInstaller) {
                Copy-Item -LiteralPath $wingetInstaller.FullName -Destination $pawnIoPartialInstaller -Force
                Remove-Item -LiteralPath $wingetInstaller.FullName -Force
            }
        }
    }

    $partialHash = if (Test-Path -LiteralPath $pawnIoPartialInstaller) {
        (Get-FileHash -Algorithm SHA256 -LiteralPath $pawnIoPartialInstaller).Hash
    }
    if ($partialHash -ne $pawnIoExpectedHash) {
        $downloadArguments = @('--location', '--fail', '--retry', '3', '--output', $pawnIoPartialInstaller)
        if (Test-Path -LiteralPath $pawnIoPartialInstaller) {
            $downloadArguments += @('--continue-at', '-')
        }
        $downloadArguments += $pawnIoDownloadUrl
        & curl.exe @downloadArguments
        if ($LASTEXITCODE -ne 0) {
            throw 'Failed to download the official PawnIO installer.'
        }
    }

    $downloadedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $pawnIoPartialInstaller).Hash
    if ($downloadedHash -ne $pawnIoExpectedHash) {
        throw "PawnIO installer SHA-256 verification failed: $downloadedHash"
    }

    Move-Item -LiteralPath $pawnIoPartialInstaller -Destination $pawnIoInstaller
}

$pawnIoActualHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $pawnIoInstaller).Hash
if ($pawnIoActualHash -ne $pawnIoExpectedHash) {
    throw "PawnIO installer SHA-256 verification failed: $pawnIoActualHash"
}

$pawnIoSignature = Get-AuthenticodeSignature -LiteralPath $pawnIoInstaller
if ($pawnIoSignature.Status -ne 'Valid') {
    throw "PawnIO installer digital signature is invalid: $($pawnIoSignature.StatusMessage)"
}

# The TM2424 fan module is the officially signed build from PawnIO.Modules 0.2.12.
# Never replace it with a locally compiled module: the release driver only loads
# modules signed by the PawnIO release key.
$fanModulePath = Join-Path $projectRoot 'src\CpuPowerTempOverlay\PawnIoModules\XiaomiTm2424Fan.bin'
$fanModuleExpectedHash = '23682C8A305EF93C21AEC7D51A7F23560A986A9D29BC585612FAB4E8A774ABBE'
$fanModuleExpectedSignatureLength = 512

if (-not (Test-Path -LiteralPath $fanModulePath)) {
    throw "Missing signed TM2424 fan module: $fanModulePath"
}

$fanModuleHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $fanModulePath).Hash
if ($fanModuleHash -ne $fanModuleExpectedHash) {
    throw "TM2424 fan module SHA-256 verification failed: $fanModuleHash"
}

$fanModuleSignatureLength = [BitConverter]::ToInt32([IO.File]::ReadAllBytes($fanModulePath), 0)
if ($fanModuleSignatureLength -ne $fanModuleExpectedSignatureLength) {
    throw "TM2424 fan module is not the officially signed build (signature length: $fanModuleSignatureLength)."
}

$publishArguments = @(
    'publish', $appProject,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--output', $publishDirectory,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true'
)

if ($SelfContained) {
    $publishArguments += '--self-contained'
    $publishArguments += 'true'
} else {
    $publishArguments += '--self-contained'
    $publishArguments += 'false'
}

& $dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw 'Publish failed.'
}

Write-Host "Publish completed: $(Join-Path $publishDirectory 'CpuPowerTempOverlay.exe')"
