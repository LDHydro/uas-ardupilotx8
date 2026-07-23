<#
.SYNOPSIS
  Publishes AMMInstall as a single self-contained .exe and (optionally) Authenticode-signs it.

.DESCRIPTION
  Produces one file: bin\publish\AMMInstall.exe. That single file is the only artifact you sign,
  which avoids the ClickOnce .application/.manifest signing that Windows 11 24H2 broke.

.PARAMETER CertThumbprint
  Thumbprint of the new NASA code-signing cert in your certificate store (Cert:\CurrentUser\My).
  If omitted, the build is produced unsigned.

.PARAMETER TimestampUrl
  RFC-3161 timestamp server. Defaults to DigiCert's.

.EXAMPLE
  .\publish.ps1
  .\publish.ps1 -CertThumbprint ABC123...
#>
param(
    [string]$CertThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out  = Join-Path $root "bin\publish"

Write-Host "Publishing single-file self-contained build..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "AMMInstall.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -o $out

$exe = Join-Path $out "AMMInstall.exe"
if (-not (Test-Path $exe)) { throw "Publish did not produce $exe" }
Write-Host "Built: $exe" -ForegroundColor Green

if ($CertThumbprint) {
    Write-Host "Signing with cert $CertThumbprint..." -ForegroundColor Cyan
    # signtool ships with the Windows SDK. Adjust the path if it isn't on PATH.
    signtool sign `
        /sha1 $CertThumbprint `
        /fd SHA256 `
        /tr $TimestampUrl `
        /td SHA256 `
        $exe
    signtool verify /pa /v $exe
    Write-Host "Signed and verified." -ForegroundColor Green
} else {
    Write-Host "No -CertThumbprint given; build is UNSIGNED." -ForegroundColor Yellow
}

Write-Host ""
Write-Host "Deploy $exe together with appsettings.json." -ForegroundColor Cyan
