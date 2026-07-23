using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Amm.Updater;

/// <summary>
/// Core update engine. Mirrors what ClickOnce did — versioned install folders, download-newest,
/// launch — but with a plain JSON manifest and SHA-256 integrity instead of signed manifests.
/// </summary>
public sealed class Updater
{
    private const string CurrentMarkerFile = "current.txt";

    private readonly UpdateConfig _config;
    private readonly HttpClient _http;
    private readonly Action<string> _log;

    public Updater(UpdateConfig config, HttpClient http, Action<string> log)
    {
        _config = config;
        _http = http;
        _log = log;
    }

    /// <summary>
    /// Ensure the newest version is installed, then optionally launch it.
    /// Returns the process exit code convention (0 = success).
    /// </summary>
    public async Task<int> RunAsync(string[] launchArgs, CancellationToken ct)
    {
        var installRoot = _config.ResolveInstallRoot();
        Directory.CreateDirectory(installRoot);

        var installedVersion = GetInstalledVersion(installRoot);
        _log(installedVersion is null
            ? "No version currently installed."
            : $"Installed version: {installedVersion}");

        UpdateManifest? manifest = null;
        Uri manifestUri = _config.ResolveManifestUri();
        try
        {
            _log($"Checking for updates: {manifestUri}");
            var json = await GetStringWithRetryAsync(manifestUri, ct);
            manifest = UpdateManifest.Parse(json);
            _log($"Server reports latest version: {manifest.Version}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Offline resilience: if we cannot reach the server but already have a version,
            // launch what we have (this is how ClickOnce behaved offline too).
            _log($"WARNING: could not reach update server: {ex.Message}");
            if (installedVersion is not null)
            {
                _log("Continuing with the installed version.");
                return Launch(installRoot, installedVersion, launchArgs);
            }
            _log("ERROR: no installed version and the server is unreachable. Cannot continue.");
            return 2;
        }

        var latest = manifest.ParseVersion();
        var needsUpdate = installedVersion is null || latest > installedVersion;

        if (needsUpdate)
        {
            _log($"Updating to {latest}...");
            await InstallAsync(manifest, manifestUri, installRoot, latest, ct);
            SetInstalledVersion(installRoot, latest);
            PruneOldVersions(installRoot, latest);
            installedVersion = latest;
            _log($"Update to {latest} complete.");
        }
        else
        {
            _log("Already up to date.");
        }

        var launchName = string.IsNullOrWhiteSpace(manifest.Launch) ? null : manifest.Launch;
        return _config.LaunchAfterUpdate
            ? Launch(installRoot, installedVersion!, launchArgs, launchName)
            : 0;
    }

    // ---- install -----------------------------------------------------------

    private async Task InstallAsync(UpdateManifest manifest, Uri manifestUri, string installRoot,
        Version version, CancellationToken ct)
    {
        var packageUri = manifest.ResolvePackageUri(manifestUri);
        var tempZip = Path.Combine(Path.GetTempPath(), $"AMM-{version}-{Guid.NewGuid():N}.zip");

        try
        {
            _log($"Downloading {packageUri}");
            await DownloadWithRetryAsync(packageUri, tempZip, ct);

            if (_config.RequireHash || !string.IsNullOrWhiteSpace(manifest.Sha256))
            {
                if (string.IsNullOrWhiteSpace(manifest.Sha256))
                    throw new InvalidDataException(
                        "RequireHash is enabled but the manifest has no sha256 value.");

                var actual = ComputeSha256(tempZip);
                if (!actual.Equals(manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(
                        $"Package hash mismatch. Expected {manifest.Sha256}, got {actual}. Refusing to install.");
                _log("SHA-256 verified.");
            }

            var targetDir = VersionDir(installRoot, version);
            var stagingDir = targetDir + ".staging";

            if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true);
            Directory.CreateDirectory(stagingDir);

            _log($"Extracting to {targetDir}");
            ZipFile.ExtractToDirectory(tempZip, stagingDir, overwriteFiles: true);

            // Swap staging -> target as close to atomic as the filesystem allows.
            if (Directory.Exists(targetDir)) Directory.Delete(targetDir, recursive: true);
            Directory.Move(stagingDir, targetDir);
        }
        finally
        {
            TryDelete(tempZip);
        }
    }

    // ---- launch ------------------------------------------------------------

    private int Launch(string installRoot, Version version, string[] args, string? launchName = null)
    {
        var dir = VersionDir(installRoot, version);
        var exe = ResolveLaunchTarget(dir, launchName);
        if (exe is null)
        {
            _log($"ERROR: could not find an executable to launch in {dir}.");
            return 3;
        }

        _log($"Launching {exe}");
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = dir,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        Process.Start(psi);
        return 0;
    }

    private static string? ResolveLaunchTarget(string dir, string? launchName)
    {
        if (!string.IsNullOrWhiteSpace(launchName))
        {
            var explicitPath = Path.Combine(dir, launchName);
            return File.Exists(explicitPath) ? explicitPath : null;
        }

        // Fall back to the single .exe in the folder, if unambiguous.
        var exes = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
            : Array.Empty<string>();
        return exes.Length == 1 ? exes[0] : null;
    }

    // ---- version bookkeeping ----------------------------------------------

    private static string VersionDir(string installRoot, Version version)
        => Path.Combine(installRoot, "app-" + version);

    private static Version? GetInstalledVersion(string installRoot)
    {
        var marker = Path.Combine(installRoot, CurrentMarkerFile);
        if (File.Exists(marker) && Version.TryParse(File.ReadAllText(marker).Trim(), out var v)
            && Directory.Exists(VersionDir(installRoot, v)))
        {
            return v;
        }

        // Marker missing/stale: fall back to the highest app-* folder actually on disk.
        return EnumerateInstalledVersions(installRoot).OrderDescending().FirstOrDefault();
    }

    private static void SetInstalledVersion(string installRoot, Version version)
        => File.WriteAllText(Path.Combine(installRoot, CurrentMarkerFile), version.ToString());

    private static IEnumerable<Version> EnumerateInstalledVersions(string installRoot)
    {
        if (!Directory.Exists(installRoot)) yield break;
        foreach (var d in Directory.GetDirectories(installRoot, "app-*"))
        {
            var name = Path.GetFileName(d);
            if (name.Length > 4 && Version.TryParse(name[4..], out var v))
                yield return v;
        }
    }

    private void PruneOldVersions(string installRoot, Version keep)
    {
        var keepCount = Math.Max(1, _config.KeepVersions);
        var toRemove = EnumerateInstalledVersions(installRoot)
            .Where(v => v != keep)
            .OrderByDescending(v => v)
            .Skip(keepCount - 1)   // keep is retained separately, so keep (keepCount-1) older ones
            .ToList();

        foreach (var v in toRemove)
        {
            try
            {
                Directory.Delete(VersionDir(installRoot, v), recursive: true);
                _log($"Pruned old version {v}.");
            }
            catch (Exception ex)
            {
                _log($"Could not prune {v}: {ex.Message}");
            }
        }
    }

    // ---- network helpers ---------------------------------------------------

    private async Task<string> GetStringWithRetryAsync(Uri uri, CancellationToken ct)
    {
        return await WithRetryAsync(async () =>
        {
            using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(ct);
        }, ct);
    }

    private async Task DownloadWithRetryAsync(Uri uri, string destPath, CancellationToken ct)
    {
        await WithRetryAsync<object?>(async () =>
        {
            using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await src.CopyToAsync(dst, ct);
            return null;
        }, ct);
    }

    private async Task<T> WithRetryAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        var attempts = Math.Max(1, _config.MaxRetries);
        for (var i = 1; ; i++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (ex is not OperationCanceledException && i < attempts)
            {
                var delay = TimeSpan.FromSeconds(Math.Pow(2, i)); // 2s, 4s, 8s...
                _log($"Attempt {i} failed ({ex.Message}); retrying in {delay.TotalSeconds:0}s.");
                await Task.Delay(delay, ct);
            }
        }
    }

    // ---- misc --------------------------------------------------------------

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best effort */ }
    }
}
