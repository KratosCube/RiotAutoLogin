using System;
using System.IO;
using System.Linq;

namespace RiotAutoLogin.Services;

// Exact allowlist, not a promise that a newer patch shares the protocol.
// Reusing a protocol requires independent real-replay validation first.
internal sealed record ReplayDecoderProfile(string Build,string Fingerprint,string Protocol,string CacheRevision);
internal static class ReplayDecoderProfiles
{
    internal static readonly ReplayDecoderProfile[] Supported={new(ReplayMapReader.Build,"8BBFCD5AF2BC92DB","rift-16.23","11")};
    internal static string SupportedBuilds=>string.Join(", ",Supported.Select(p=>p.Build));
    internal static ReplayDecoderProfile Resolve(string build,ReadOnlySpan<byte> fingerprint)
    {
        string hex=Convert.ToHexString(fingerprint);
        var profile=Supported.SingleOrDefault(p=>p.Build==build&&p.Fingerprint==hex);
        if(profile==null)throw new InvalidDataException("This replay is from League "+build+" and has no verified decoder profile. Supported: "+SupportedBuilds+". A new patch needs validation before it can be opened.");
        if(profile.Protocol!="rift-16.23")throw new InvalidDataException("The decoder for this replay profile is not installed.");
        return profile;
    }
}
