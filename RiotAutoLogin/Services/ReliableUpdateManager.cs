using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace RiotAutoLogin.Services;

// Velopack 1.2.0's CloneableSeekableReader does not reset its cached position
// after seeking. Parallel archive readers can consequently read the wrong bytes.
// Limit only the native patch child to one Rayon worker; never change our process
// environment (which Riot Client and other children would otherwise inherit).
internal sealed class ReliableUpdateManager : UpdateManager
{
    public ReliableUpdateManager(IUpdateSource source, UpdateOptions? options = null, IVelopackLocator? locator = null)
        : base(source, options, locator) { }

    protected override async Task DownloadAndApplyDeltaUpdates(UpdateInfo updates, string targetFile,
        Action<int> progress, CancellationToken cancelToken)
    {
        cancelToken.ThrowIfCancellationRequested();
        var updater = Locator.UpdateExePath;
        if (string.IsNullOrEmpty(updater) || !File.Exists(updater))
            throw new FileNotFoundException("Cannot find the updater for delta reconstruction.", updater);
        var deltas = updates.DeltasToTarget.OrderBy(asset => asset.Version).ToArray();
        for (int i = 0; i < deltas.Length; i++)
        {
            var delta = deltas[i];
            var path = PackagePath(delta);
            int index = i;
            await Source.DownloadReleaseEntry(Log, delta, path,
                value => progress((int)((index + value / 100.0) * 70 / deltas.Length)), cancelToken).ConfigureAwait(false);
            await VerifyPackageChecksumAsync(delta, path).ConfigureAwait(false);
            cancelToken.ThrowIfCancellationRequested();
        }

        var start = new ProcessStartInfo(updater)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment["RAYON_NUM_THREADS"] = "1";
        foreach (var argument in new[] { "patch", "--old", PackagePath(updates.BaseRelease!), "--output", targetFile })
            start.ArgumentList.Add(argument);
        if (!string.IsNullOrEmpty(Locator.RootAppDir))
        {
            start.ArgumentList.Add("--root");
            start.ArgumentList.Add(Locator.RootAppDir);
        }
        foreach (var delta in deltas)
        {
            start.ArgumentList.Add("--delta");
            start.ArgumentList.Add(PackagePath(delta));
        }

        cancelToken.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("Cannot start the delta updater.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(output, errors).ConfigureAwait(false);
            cancelToken.ThrowIfCancellationRequested();
            throw new TimeoutException("Delta reconstruction exceeded five minutes.");
        }
        Log.Log(VelopackLogLevel.Debug, await output.ConfigureAwait(false), null);
        Log.Log(VelopackLogLevel.Debug, await errors.ConfigureAwait(false), null);
        cancelToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new IOException($"Delta reconstruction failed with exit code {process.ExitCode}.");
        progress(100);
    }

    private string PackagePath(VelopackAsset asset)
    {
        var name = asset.FileName;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." ||
            name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name != Path.GetFileName(name))
            throw new InvalidDataException("Invalid update package filename.");
        return Path.Combine(Locator.PackagesDir ?? throw new InvalidOperationException("Missing package cache."), name);
    }
}
