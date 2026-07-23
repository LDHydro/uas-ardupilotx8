# AMMInstall — modern replacement for the ClickOnce updater

This is a clean, dependency-free **.NET 8** rebuild of `AMMInstall.application`. It does the same
job the old ClickOnce bootstrapper did — **check the internal server for the newest version,
download it, and launch it** — but drops ClickOnce and its Authenticode-signed manifests, which is
the machinery Windows 11 24H2 broke.

> **Note on the original.** The file you had, `AMMInstall.application`, is a ClickOnce *deployment
> manifest* (XML), not compiled code — there was nothing in it to decompile. Its self-updating
> behavior *was* ClickOnce itself. This project reproduces that behavior in code you fully own, so
> you never depend on ClickOnce manifest signing again.

## What changed vs. ClickOnce

| | Old (ClickOnce) | New (this project) |
|---|---|---|
| Update descriptor | Signed `.application` + `.exe.manifest` | Plain `version.json` |
| Integrity | Authenticode-signed manifests (**broke on 24H2**) | SHA-256 pin in the manifest, over internal TLS |
| What you sign | The bootstrapper **and** every manifest | Just one `AMMInstall.exe` |
| Framework | .NET Framework 4.8.1 | .NET 8 (self-contained; no runtime to install) |
| Install location | `%LOCALAPPDATA%\Apps\2.0\...` (opaque) | `%LOCALAPPDATA%\AMM\app-<version>\` (transparent) |
| Deploy target | ClickOnce publish tree | Any static HTTPS path or UNC share |

## How it works

1. On launch, it reads `appsettings.json` sitting next to the `.exe`.
2. It GETs `BaseUrl/version.json` from your internal server.
3. If the manifest's `version` is newer than what's installed, it downloads the package `.zip`,
   verifies its **SHA-256** against the manifest, and unpacks it to
   `%LOCALAPPDATA%\AMM\app-<version>\`.
4. It launches the app (`launch` from the manifest, e.g. `AMM.exe`), forwarding any args after `--`.
5. Old versions beyond `KeepVersions` are pruned (kept for quick rollback).

If the server is unreachable but a version is already installed, it launches the installed one
(offline resilience, same as ClickOnce).

## Build & sign

Requires the .NET 8 SDK on a Windows machine.

```powershell
# Unsigned build:
.\publish.ps1

# Build + Authenticode-sign with the new NASA cert (thumbprint from Cert:\CurrentUser\My):
.\publish.ps1 -CertThumbprint <THUMBPRINT>
```

Output: `bin\publish\AMMInstall.exe` (single self-contained file). Deploy it alongside
`appsettings.json`.

### Signing note for Windows 11 24H2

You still sign the **one** `AMMInstall.exe` so SmartScreen/Defender trust it — that's a normal
Authenticode signature on a PE file and works fine on 24H2. What you no longer do is sign XML
*deployment manifests*, which is the part that regressed. Point `-CertThumbprint` at your new
NASA code-signing certificate.

## Configure

Edit `appsettings.json`:

| Key | Meaning |
|---|---|
| `BaseUrl` | Internal server root, e.g. `https://amm.internal.nasa.gov/appupdate` |
| `ManifestPath` | Manifest name under `BaseUrl` (default `version.json`) |
| `InstallRoot` | Where versions unpack (blank = `%LOCALAPPDATA%\AMM`) |
| `KeepVersions` | Old versions to retain for rollback |
| `LaunchAfterUpdate` | Launch the app once up to date |
| `RequireHash` | Reject any package whose SHA-256 doesn't match (keep **true**) |

## Server side

See [`server-sample/`](server-sample/) for the exact layout and the one-time steps to publish a new
AMM version (zip the app, hash it, update `version.json`).

## What still needs your input

This rebuilds the **updater/launcher**. The real AMM application it downloads is your existing
program — zip its published output as `AMM-<version>.zip` with `AMM.exe` at the zip root. If AMM
itself also needs modernizing (or if you can share the original `AMMInstall.exe` so its exact logic
can be ported), that's a separate follow-up.
