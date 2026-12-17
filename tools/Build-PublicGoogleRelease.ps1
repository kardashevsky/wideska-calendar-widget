[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OAuthClientFile,
    [string]$OutputDirectory = 'artifacts/public-google-release'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    $configurationPath = (Resolve-Path -LiteralPath $OAuthClientFile).Path
    $file = Get-Item -LiteralPath $configurationPath
    if ($file.Length -gt 1MB) { throw 'The Desktop OAuth configuration exceeds the size limit.' }
    $configuration = Get-Content -LiteralPath $configurationPath -Raw | ConvertFrom-Json
    if (!$configuration.installed -or $configuration.installed.client_id -isnot [string] -or
        !$configuration.installed.client_id.EndsWith('.apps.googleusercontent.com', [StringComparison]::Ordinal)) {
        throw 'Use the Google Desktop app OAuth JSON, not a Web app or service account file.'
    }
    # Embed only the desktop client fields consumed by the application.
    $client = @{ installed = @{
        client_id = $configuration.installed.client_id
        client_secret = [string]$configuration.installed.client_secret
    } }
    $artifactPath = Join-Path $root 'artifacts/public-google-build'
    [void][IO.Directory]::CreateDirectory($artifactPath)
    $configurationPath = Join-Path $artifactPath 'GoogleOAuth.local.json'
    [IO.File]::WriteAllText($configurationPath, ($client | ConvertTo-Json -Compress))
    dotnet build Wideska.Tests/Wideska.Tests.csproj -c Release --artifacts-path $artifactPath --nologo "-p:GoogleOAuthClientFile=$configurationPath" -p:RequirePublicGoogleSignIn=true
    if ($LASTEXITCODE -ne 0) { throw 'The public-client build failed.' }
    & (Join-Path $artifactPath 'bin/Wideska.Tests/release/Wideska.Tests.exe') --suite full
    if ($LASTEXITCODE -ne 0) { throw 'The public-client regression suite failed; publishing was not started.' }
    dotnet publish Wideska/Wideska.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false --artifacts-path $artifactPath -o $OutputDirectory "-p:GoogleOAuthClientFile=$configurationPath" -p:RequirePublicGoogleSignIn=true --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the portable application failed.' }
    Write-Output 'Portable Google sign-in build completed. Google production approval must be checked separately before distribution.'
}
finally { Pop-Location }
