using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RiotAutoLogin.Services;

internal static class ReplayMapFiles
{
    // Every Match-v5 platform, rather than a special case for EUW.
    private static readonly Regex MatchName = new(@"^(BR1|EUN1|EUW1|JP1|KR|LA1|LA2|NA1|OC1|TR1|RU|PH2|SG2|TH2|TW2|VN2|ME1)_\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static bool HasMatchName(string stem) => MatchName.IsMatch(stem.Replace('-', '_'));
    internal static string? Find(string directory, string matchId)
    {
        if (!HasMatchName(matchId)) return null;
        try
        {
            // Only inspect file names in this directory, never decode unrelated
            // replays or recursively search a user's Documents folder.
            return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(p => string.Equals(Path.GetExtension(p), ".rofl", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFileNameWithoutExtension(p).Replace('-', '_'), matchId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
