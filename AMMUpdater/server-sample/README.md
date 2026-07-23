# Internal server layout

Host these on any static HTTPS location on your internal network (IIS virtual dir, an internal
web server, or even a UNC share reachable over `file://`). The updater only needs plain GETs.

```
https://amm.internal.nasa.gov/appupdate/
├── version.json                     <- the manifest the updater reads
└── packages/
    └── AMM-1.0.0.72.zip             <- the actual application, zipped
```

## Publishing a new AMM version

1. Build/zip the real AMM application so the zip root contains `AMM.exe` (and its files).
2. Compute the zip's SHA-256:

   ```powershell
   (Get-FileHash .\AMM-1.0.0.72.zip -Algorithm SHA256).Hash.ToLower()
   ```

3. Upload the zip to `packages/`.
4. Edit `version.json`: bump `version`, set `package` to the new zip, paste the `sha256`.
5. Clients pick it up on next launch — no re-signing of any manifest required.

## Why SHA-256 instead of a signed manifest

ClickOnce required the `.application` **and** `.exe.manifest` to be Authenticode-signed, and that
chain is what Windows 11 24H2 broke. Here, integrity comes from the SHA-256 in `version.json`
delivered over your internal TLS. The updater refuses any package whose hash doesn't match. You
still Authenticode-sign the one `AMMInstall.exe` (the bootstrapper) so SmartScreen is happy — but
you never sign a manifest again.
