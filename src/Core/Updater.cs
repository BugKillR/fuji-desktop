using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace FujiDesktop;

/// <summary>A newer version, and the setup that installs it.</summary>
public sealed record Update(Version Version, Uri Setup, long Size, string Sha256);

/// <summary>Asks GitHub for the newest published version and fetches its setup. Nothing about the user or the PC is sent.</summary>
public sealed class Updater : IDisposable
{
    public const string SetupFile = "FujiDesktopSetup.exe";
    private const string Newest = "https://api.github.com/repos/BugKillR/fuji-desktop/releases/latest";
    private const string Releases = "https://github.com/BugKillR/fuji-desktop/releases/download/";
    private const string FolderStart = "FujiDesktop-update-";
    private readonly HttpClient _web;
    private readonly string _temporary;

    /// <param name="web">Replaced in tests, which stay off the internet.</param>
    public Updater(Version current, HttpMessageHandler? web = null, string? temporary = null)
    {
        Current = Plain(current);
        _temporary = temporary ?? Path.GetTempPath();
        // Each request has its own limits, since a slow download isn't a failed one.
        _web = new HttpClient(web ?? new SocketsHttpHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        // GitHub answers nobody without a name.
        _web.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("FujiDesktop", Current.ToString()));
    }

    public Version Current { get; }

    /// <summary>How long the internet may stay silent before it counts as gone.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The setup leaves a list beside the app. A copy without it was built or unpacked by hand, and the setup wouldn't replace it.</summary>
    public static bool IsInstalled(string folder) => File.Exists(Path.Combine(folder, "installed-files.txt"));

    /// <summary>The newest version, or null if this is it.</summary>
    public async Task<Update?> Find(CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try { return Read(await _web.GetStringAsync(Newest, limit.Token), Current); }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new IOException("GitHub didn't answer."); }
    }

    internal static Update? Read(string answer, Version current)
    {
        using var json = JsonDocument.Parse(answer);
        var release = json.RootElement;
        if (!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || Plain(version) <= current) return null;
        foreach (var file in release.GetProperty("assets").EnumerateArray())
        {
            if (file.GetProperty("name").GetString() != SetupFile) continue;
            var address = file.GetProperty("browser_download_url").GetString();
            // Only this project's own files, and only with a checksum to compare them with.
            if (address is null || !address.StartsWith(Releases, StringComparison.OrdinalIgnoreCase)) return null;
            if (!file.TryGetProperty("digest", out var digest) || digest.GetString() is not { } sum || !sum.StartsWith("sha256:", StringComparison.Ordinal)) return null;
            return new Update(Plain(version), new Uri(address), file.GetProperty("size").GetInt64(), sum["sha256:".Length..]);
        }
        // Published, but its setup isn't there yet.
        return null;
    }

    /// <summary>Fetches the setup into a new folder of its own and checks that it arrived whole.</summary>
    /// <param name="progress">Told how much is done, from 0 to 1.</param>
    /// <returns>Where the setup is.</returns>
    public async Task<string> Download(Update update, Action<double>? progress, CancellationToken cancel)
    {
        var folder = Path.Combine(_temporary, FolderStart + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, SetupFile);
        Directory.CreateDirectory(folder);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(Patience);
            using var answer = await _web.GetAsync(update.Setup, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            answer.EnsureSuccessStatusCode();
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var from = await answer.Content.ReadAsStreamAsync(limit.Token))
            await using (var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[1 << 17];
                int read;
                while ((read = await from.ReadAsync(buffer, limit.Token)) > 0)
                {
                    limit.CancelAfter(Patience);
                    if ((done += read) > update.Size) break;
                    sum.AppendData(buffer, 0, read);
                    await to.WriteAsync(buffer.AsMemory(0, read), limit.Token);
                    progress?.Invoke((double)done / update.Size);
                }
            }
            if (done != update.Size || !Convert.ToHexString(sum.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download arrived damaged.");
            return path;
        }
        catch (Exception error)
        {
            Delete(folder);
            if (error is OperationCanceledException && !cancel.IsCancellationRequested) throw new IOException("The download stopped.");
            throw;
        }
    }

    /// <summary>Deletes setups that have done their work. One that is still in use stays until next time.</summary>
    public void ClearLeftovers()
    {
        foreach (var folder in Directory.EnumerateDirectories(_temporary, FolderStart + "*")) Delete(folder);
    }

    public void Dispose() => _web.Dispose();

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static Version Plain(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
