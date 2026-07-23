using System.Net;
using Amm.Updater;

// AMMInstall (modern) — self-updating launcher.
// Replaces the ClickOnce AMMInstall.application: checks the internal server for the newest
// version, downloads + verifies it, and launches it. No ClickOnce, no signed manifests.

var ct = SetupCancellation();

if (args.Contains("--help") || args.Contains("-h"))
{
    PrintUsage();
    return 0;
}

// Config lives next to the executable so ops can retarget the server without a rebuild.
var exeDir = AppContext.BaseDirectory;
var configPath = Path.Combine(exeDir, "appsettings.json");

try
{
    var config = UpdateConfig.Load(configPath);

    using var handler = new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        // Uses the machine/enterprise trust store — NASA NDC roots are already trusted on domain PCs.
    };
    using var http = new HttpClient(handler)
    {
        Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds),
    };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("AMMInstall/2.0");
    http.DefaultRequestHeaders.CacheControl = new() { NoCache = true };

    // Args after "--" are forwarded to the launched application.
    var forwarded = ExtractForwardedArgs(args);

    var updater = new Updater(config, http, Log);
    return await updater.RunAsync(forwarded, ct);
}
catch (OperationCanceledException)
{
    Log("Cancelled.");
    return 130;
}
catch (Exception ex)
{
    Log("ERROR: " + ex.Message);
    return 1;
}

static string[] ExtractForwardedArgs(string[] args)
{
    var idx = Array.IndexOf(args, "--");
    return idx >= 0 && idx < args.Length - 1 ? args[(idx + 1)..] : Array.Empty<string>();
}

static CancellationToken SetupCancellation()
{
    var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
    return cts.Token;
}

static void Log(string message)
    => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

static void PrintUsage()
{
    Console.WriteLine("""
        AMMInstall (modern updater)

        Usage:
          AMMInstall.exe [-- <args forwarded to the launched app>]

        Behavior:
          1. Reads appsettings.json next to the executable.
          2. GETs the version manifest from BaseUrl/ManifestPath.
          3. If a newer version exists, downloads it, verifies its SHA-256, and unpacks it.
          4. Launches the installed application (unless LaunchAfterUpdate is false).

        Exit codes:
          0   success
          1   unexpected error
          2   server unreachable and nothing installed
          3   installed but no launch target found
          130 cancelled
        """);
}
