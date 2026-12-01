using RiotAutoLogin.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

internal sealed class PreviewState
{
    public PreviewState() { }
    public string StablePath { get; set; } = "";
    public string PreviewPath { get; set; } = "";
    public string Tag { get; set; } = "";
}

internal static class PreviewService
{
    internal static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RiotAutoLogin-Previews");
    private static string StatePath => Path.Combine(DirectoryPath, "launcher.json");
    internal static PreviewState ReadState()
    {
        try { return File.Exists(StatePath) ? System.Text.Json.JsonSerializer.Deserialize<PreviewState>(File.ReadAllText(StatePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return new(); }
    }
    internal static void SaveState(PreviewState state)
    {
        Directory.CreateDirectory(DirectoryPath); string temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(state)); File.Move(temp, StatePath, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static string? TakeFailure()
    {
        string path = Path.Combine(DirectoryPath, "last-switch-failure.txt");
        try { if (!File.Exists(path)) return null; string message = File.ReadAllText(path); File.Delete(path); return message; }
        catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
    }
    internal static async Task<string> PrepareAsync(bool copyProfile, IProgress<string> progress, CancellationToken token)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RiotAutoLogin-PreviewLauncher");
        using var metadataTimeout = CancellationTokenSource.CreateLinkedTokenSource(token); metadataTimeout.CancelAfter(TimeSpan.FromSeconds(25));
        progress.Report("Checking verified analytics developer releases…");
        string json = await http.GetStringAsync("https://api.github.com/repos/KratosCube/RiotAutoLogin/releases?per_page=100", metadataTimeout.Token).ConfigureAwait(false);
        var releases = JsonConvert.DeserializeObject<List<GitHubRelease>>(json) ?? throw new InvalidDataException("The release list is invalid.");
        var offer = PreviewPackage.Select(releases) ?? throw new InvalidOperationException("No verified analytics preview is available yet. Try again later.");
        string destination = Path.Combine(DirectoryPath, offer.Tag + "-" + offer.Asset.Digest![7..19]);
        string exe = Path.Combine(destination, "RiotAutoLogin.exe");
        if (!File.Exists(exe))
        {
            Directory.CreateDirectory(DirectoryPath);
            string staging = Path.Combine(DirectoryPath, ".staging-" + Guid.NewGuid().ToString("N")), archive = staging + ".zip";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromMinutes(15));
                using var response = await http.GetAsync(offer.Asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using (var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
                await using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                {
                    byte[] buffer = new byte[65536]; long downloaded = 0; int previousPercent = -1, read;
                    while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                    {
                        downloaded += read;
                        if (downloaded > offer.Asset.Size) throw new InvalidDataException("The preview download exceeds its expected size.");
                        await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                        int percent = (int)(downloaded * 100 / offer.Asset.Size);
                        if (percent != previousPercent) { progress.Report($"Downloading {offer.Tag}… {percent}%"); previousPercent = percent; }
                    }
                }
                progress.Report("Verifying download and preparing the developer app…");
                await UpdateDownloadVerifier.VerifyAsync(archive, offer.Asset.Size, offer.Asset.Digest, timeout.Token).ConfigureAwait(false);
                await Task.Run(() => PreviewPackage.Extract(archive, staging, offer.Source, timeout.Token), timeout.Token).ConfigureAwait(false);
                await ValidateChannelAsync(Path.Combine(staging, "RiotAutoLogin.exe"), true, timeout.Token).ConfigureAwait(false);
                Directory.Move(staging, destination);
            }
            finally { if (File.Exists(archive)) File.Delete(archive); if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }
        else await ValidateChannelAsync(exe, true, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (copyProfile && !BuildChannel.IsDevelopment)
        {
            progress.Report("Preparing the separate developer profile…");
            string data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            await Task.Run(() => PreviewPackage.SeedProfile(Path.Combine(data, "RiotClientAutoLogin"), Path.Combine(data, "RiotClientAutoLogin-Dev")), token).ConfigureAwait(false);
        }
        var state = ReadState();
        if (!BuildChannel.IsDevelopment) state.StablePath = Environment.ProcessPath ?? throw new IOException("The stable app path is unavailable.");
        state.PreviewPath = exe; state.Tag = offer.Tag; SaveState(state);
        return exe;
    }
    internal static async Task ValidateChannelAsync(string exe, bool development, CancellationToken token)
    {
        exe = Path.GetFullPath(exe);
        string directory = Path.Combine(DirectoryPath, ".validate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string description = Path.Combine(directory, "build-channel.json");
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = directory, CreateNoWindow = true }; start.ArgumentList.Add("--describe-build");
            using var process = Process.Start(start) ?? throw new IOException("The selected app could not be validated.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(20));
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync().ConfigureAwait(false); } throw; }
            if (process.ExitCode != 0 || !File.Exists(description)) throw new InvalidDataException("The selected app did not identify its build channel.");
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(description, token).ConfigureAwait(false));
            var channel = json.RootElement;
            if (channel.GetProperty("development").GetBoolean() != development || channel.GetProperty("dataDirectory").GetString() != (development ? "RiotClientAutoLogin-Dev" : "RiotClientAutoLogin") ||
                channel.GetProperty("startupSuffix").GetString() != (development ? "-Dev" : "") ||
                development && (!channel.TryGetProperty("analytics", out var analytics) || analytics.ValueKind != JsonValueKind.True)) throw new InvalidDataException("The selected app uses the wrong profile or build channel.");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
