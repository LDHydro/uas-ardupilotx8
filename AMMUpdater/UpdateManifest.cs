using System.Text.Json;
using System.Text.Json.Serialization;

namespace Amm.Updater;

/// <summary>
/// The version.json document the internal server publishes. This is the modern replacement for
/// ClickOnce's signed .application manifest: a plain JSON file describing the newest build,
/// pinned by SHA-256 for integrity instead of an Authenticode-signed manifest.
/// </summary>
public sealed class UpdateManifest
{
    /// <summary>Four-part version, e.g. "1.0.0.72".</summary>
    [JsonPropertyName("version")]
    public string Version { get; set; } = "";

    /// <summary>Package location. Absolute URL, or relative to the manifest's BaseUrl.</summary>
    [JsonPropertyName("package")]
    public string Package { get; set; } = "";

    /// <summary>Lowercase hex SHA-256 of the package .zip. Required unless RequireHash is disabled.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";

    /// <summary>Executable inside the package to launch after install, e.g. "AMM.exe".</summary>
    [JsonPropertyName("launch")]
    public string Launch { get; set; } = "";

    /// <summary>If true, an out-of-date client must update before it may launch.</summary>
    [JsonPropertyName("mandatory")]
    public bool Mandatory { get; set; }

    [JsonPropertyName("releaseNotes")]
    public string ReleaseNotes { get; set; } = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public Version ParseVersion()
    {
        if (!System.Version.TryParse(Version, out var v))
            throw new InvalidDataException($"Manifest 'version' is not a valid version string: '{Version}'.");
        return v;
    }

    /// <summary>Resolve the package to an absolute URL against the manifest location.</summary>
    public Uri ResolvePackageUri(Uri manifestUri)
    {
        if (string.IsNullOrWhiteSpace(Package))
            throw new InvalidDataException("Manifest 'package' is empty.");
        return new Uri(manifestUri, Package);
    }

    public static UpdateManifest Parse(string json)
    {
        var m = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions)
                ?? throw new InvalidDataException("Version manifest was empty or invalid JSON.");
        if (string.IsNullOrWhiteSpace(m.Version))
            throw new InvalidDataException("Version manifest is missing 'version'.");
        return m;
    }
}
