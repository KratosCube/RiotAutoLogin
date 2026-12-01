using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

// Static Data Dragon catalogs do not consume the Riot API key's request budget.
internal static class PerformanceAssets
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, (DateTime Retry, Dictionary<string, string> Names)> Catalogs = new();
    internal static async Task<Dictionary<string, string>> NamesAsync(string patch)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Catalogs.TryGetValue(patch, out var saved) && saved.Retry > DateTime.UtcNow) return saved.Names;
            var names = new Dictionary<string, string>();
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), BuildChannel.DataDirectoryName, "PerformanceAssets");
            string safePatch = string.Join("-", patch.Split('.').Where(p => p.All(char.IsDigit)));
            string path = Path.Combine(directory, safePatch + "-v2.json");
            try
            {
                if (File.Exists(path)) names = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path).ConfigureAwait(false)) ?? new();
                else
                {
                    using var versions = JsonDocument.Parse(await Http.GetStringAsync("https://ddragon.leagueoflegends.com/api/versions.json").ConfigureAwait(false));
                    string? version = versions.RootElement.EnumerateArray().Select(v => v.GetString()).FirstOrDefault(v => v?.StartsWith(patch + ".", StringComparison.Ordinal) == true);
                    if (version == null) throw new IOException("No catalog for this patch.");
                    using var items = JsonDocument.Parse(await Http.GetStringAsync($"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/item.json").ConfigureAwait(false));
                    foreach (var item in items.RootElement.GetProperty("data").EnumerateObject()) if (int.TryParse(item.Name, out int id)) names["item:" + id] = PerformanceParser.Text(item.Value, "name");
                    using var runes = JsonDocument.Parse(await Http.GetStringAsync($"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/runesReforged.json").ConfigureAwait(false));
                    foreach (var style in runes.RootElement.EnumerateArray())
                        foreach (var slot in style.GetProperty("slots").EnumerateArray())
                            foreach (var rune in slot.GetProperty("runes").EnumerateArray()) names["rune:" + PerformanceParser.Number(rune, "id")] = PerformanceParser.Text(rune, "name");
                    using var spells = JsonDocument.Parse(await Http.GetStringAsync($"https://ddragon.leagueoflegends.com/cdn/{version}/data/en_US/summoner.json").ConfigureAwait(false));
                    foreach (var spell in spells.RootElement.GetProperty("data").EnumerateObject())
                        if (int.TryParse(PerformanceParser.Text(spell.Value, "key"), out int spellId)) names["spell:" + spellId] = PerformanceParser.Text(spell.Value, "name");
                    Directory.CreateDirectory(directory);
                    string temp = path + ".tmp"; await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(names)).ConfigureAwait(false); File.Move(temp, path, true);
                }
                Catalogs[patch] = (DateTime.MaxValue, names);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or TaskCanceledException or InvalidOperationException or KeyNotFoundException)
            { Catalogs[patch] = (DateTime.UtcNow.AddMinutes(5), names); }
            return names;
        }
        finally { Gate.Release(); }
    }
}
