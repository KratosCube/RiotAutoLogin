using System;
using System.Collections.Generic;
using System.Linq;

namespace RiotAutoLogin.Models;

// Small projection: JSON deserialization skips timeline payloads and unrelated stats.
// History has no skin-usage evidence, so it only chooses a champion.
internal sealed class AccountArtworkHistory
{
    public AccountArtworkHistory() { }
    public string Puuid { get; set; } = "";
    public Dictionary<string, AccountArtworkGame> Games { get; set; } = new();
    internal AccountArtworkProfile? MostPlayed()
    {
        var own = (Games ?? new()).Where(p => p.Value != null && p.Key == p.Value.Id && p.Value.Seconds > 0)
            .Select(p => p.Value.Players?.Where(x => x != null && x.Id == p.Value.OwnId).ToArray())
            .Where(p => p?.Length == 1).Select(p => p![0])
            .Where(p => !string.IsNullOrWhiteSpace(p.Champion) && (string.IsNullOrEmpty(Puuid) || string.IsNullOrEmpty(p.Puuid) || p.Puuid == Puuid)).ToArray();
        var most = own.GroupBy(p => p.Champion, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault();
        return most == null ? null : new(most.Key, most.Count(), own.Length);
    }
}
internal sealed class AccountArtworkGame
{
    public AccountArtworkGame() { }
    public string Id { get; set; } = "";
    public int Seconds { get; set; }
    public int OwnId { get; set; }
    public List<AccountArtworkPlayer> Players { get; set; } = new();
}
internal sealed class AccountArtworkPlayer
{
    public AccountArtworkPlayer() { }
    public int Id { get; set; }
    public string Puuid { get; set; } = "";
    public string Champion { get; set; } = "";
}
internal sealed record AccountArtworkProfile(string Champion, int Games, int SavedGames);
