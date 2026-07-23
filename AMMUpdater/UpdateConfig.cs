using System.Text.Json;
using System.Text.Json.Serialization;

namespace Amm.Updater;

/// <summary>
/// Strongly-typed view of appsettings.json. Kept deliberately small so the whole tool
/// stays dependency-free (no Microsoft.Extensions.Configuration, no NuGet packages to sign/vet).
/// </summary>
public sealed class UpdateConfig
{
    public string BaseUrl { get; set; } = "";
    public string ManifestPath { get; set; } = "version.json";
    public string InstallRoot { get; set; } = "";
    public int KeepVersions { get; set; } = 2;
    public bool LaunchAfterUpdate { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 100;
    public int MaxRetries { get; set; } = 3;
    public bool RequireHash { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>Resolve the folder that downloaded versions are unpacked into (env vars expanded).</summary>
    public string ResolveInstallRoot()
    {
        if (!string.IsNullOrWhiteSpace(InstallRoot))
            return Environment.ExpandEnvironmentVariables(InstallRoot);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "AMM");
    }

    /// <summary>Absolute URL of the version manifest.</summary>
    public Uri ResolveManifestUri()
    {
        var baseUri = new Uri(BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        return new Uri(baseUri, ManifestPath);
    }

    public static UpdateConfig Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"Configuration file not found: {path}. It should sit next to AMMInstall.exe.", path);

        var json = File.ReadAllText(path);
        var cfg = JsonSerializer.Deserialize<UpdateConfig>(json, JsonOptions)
                  ?? throw new InvalidDataException($"Could not parse {path}.");

        if (string.IsNullOrWhiteSpace(cfg.BaseUrl))
            throw new InvalidDataException("BaseUrl is required in appsettings.json.");

        return cfg;
    }
}
