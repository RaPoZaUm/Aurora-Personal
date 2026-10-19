using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AuroraRgb.Settings;

namespace AuroraRgb.Modules;

/// <summary>
/// Personal build: instead of installing official updates (which would replace this trimmed build),
/// check once a day whether the official Aurora project has a newer release than the one this fork is
/// based on, and if so say so once, so the changes can be reviewed and merged by hand.
/// </summary>
public static partial class UpstreamWatch
{
    /// <summary>Official Aurora release this fork is based on. Bump it after merging a newer one.</summary>
    public const int BaseVersion = 384;

    public const string ReleasesPage = "https://github.com/Aurora-RGB/Aurora/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/Aurora-RGB/Aurora/releases/latest";

    private static readonly HttpClient Client = CreateClient();
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    private static CancellationTokenSource? _loopCancel;

    /// <summary>Latest official tag seen this session (e.g. "v385"), null if never checked.</summary>
    public static string? LatestTag { get; private set; }

    public static DateTime? LastChecked { get; private set; }

    /// <summary>True when the official project has a newer release than <see cref="BaseVersion"/>.</summary>
    public static bool NewerAvailable => ParseVersion(LatestTag) > BaseVersion;

    /// <summary>Raised (once per new version) with the new tag, so the app can show a notification.</summary>
    public static event EventHandler<string>? NewReleaseFound;

    /// <summary>Raised after every check, for anything showing the status.</summary>
    public static event EventHandler? Checked;

    public static void Start()
    {
        if (_loopCancel != null) return;
        _loopCancel = new CancellationTokenSource();
        var token = _loopCancel.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                // Let Aurora finish starting first.
                await Task.Delay(TimeSpan.FromSeconds(30), token);
                while (!token.IsCancellationRequested)
                {
                    if (Global.Configuration.CheckUpstreamReleases)
                        await CheckNow(notify: true);
                    await Task.Delay(CheckInterval, token);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public static void Stop()
    {
        _loopCancel?.Cancel();
        _loopCancel = null;
    }

    /// <summary>Asks GitHub for the latest official release. Returns false if it could not be reached.</summary>
    public static async Task<bool> CheckNow(bool notify)
    {
        try
        {
            using var response = await Client.GetAsync(LatestReleaseApi);
            if (!response.IsSuccessStatusCode)
            {
                Global.logger.Warning("Upstream release check failed: {Status}", response.StatusCode);
                return false;
            }

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var json = await JsonDocument.ParseAsync(stream);
            var tag = json.RootElement.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
            if (string.IsNullOrEmpty(tag)) return false;

            LatestTag = tag;
            LastChecked = DateTime.Now;

            if (notify && NewerAvailable && Global.Configuration.UpstreamNotifiedTag != tag)
            {
                Global.Configuration.UpstreamNotifiedTag = tag;
                await ConfigManager.SaveAsync(Global.Configuration);
                NewReleaseFound?.Invoke(null, tag);
            }

            return true;
        }
        catch (Exception exc)
        {
            Global.logger.Warning(exc, "Upstream release check failed");
            return false;
        }
        finally
        {
            Checked?.Invoke(null, EventArgs.Empty);
        }
    }

    public static string NotificationText(string tag) =>
        $"Official Aurora {tag} is out. Your personal build is based on v{BaseVersion}. " +
        "Ask Claude to check what's worth merging into Aurora-Personal.";

    private static int ParseVersion(string? tag)
    {
        if (tag == null) return 0;
        var match = VersionNumber().Match(tag);
        return match.Success && int.TryParse(match.Value, out var version) ? version : 0;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Aurora-Personal", BaseVersion.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex VersionNumber();
}
