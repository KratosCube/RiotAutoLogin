using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class Packet309ClockChecks
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    internal static byte[] Payload(float clock)
    {
        var payload = Enumerable.Repeat((byte)0x55, 20).ToArray();
        payload[0] = 0x88; payload[1] = 0x18;
        var raw = BitConverter.GetBytes(clock);
        if (!BitConverter.IsLittleEndian) Array.Reverse(raw);
        for (int i = 0; i < 4; i++) payload[i + 2] = unchecked((byte)(raw[i] + 0x7e));
        return payload;
    }

    internal static async Task Run(string directory, PerformanceMatch match)
    {
        var literal = Convert.FromHexString("88187e7efebd");
        Check(ReplayMapReader.TryPacket309Clock(literal, out float value) && value == 1,
            "Decode the literal packet-309 clock without interpreting its body.");
        Check(!ReplayMapReader.TryPacket309Clock(literal.AsSpan(0, 5), out _), "Reject a truncated internal clock.");
        var audit = new ReplayMapReader.Packet309ClockAudit();
        audit.Observe(literal, 1);
        audit.Observe(literal, MathF.BitIncrement(1));
        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        audit.Observe(Payload(negativeZero), 0);
        audit.Observe(Payload(negativeZero), negativeZero);
        audit.Observe(Payload(float.NaN), 1);
        Check(audit.Observed == 5 && audit.Matched == 2 && audit.ClockConflicts == 2 && audit.Unparsed == 1,
            "Preserve one-ULP and signed-zero differences; a nonfinite clock remains unparsed.");

        string file = Path.Combine(directory, "packet309.rofl");
        string cache = Path.Combine(directory, "packet309-cache");
        ReplayMapFixture.Write(file, compressed: true, packet309Clocks: true);
        var fresh = await ReplayMapCache.LoadAsync(file, match, default, cache);
        var clocks = fresh.Packet309Clocks;
        Check(clocks is { Observed: 6, Matched: 2, Unparsed: 3, ClockConflicts: 1 },
            "Audit only gameplay channel-2 packet 309 from the compressed transport, retaining unknown/conflicting clocks.");
        Check(fresh.Wards.Count == 1 && fresh.Players[0].Samples.Count == 2,
            "Clock diagnostics must not replace gameplay time or change map observations.");
        var cached = await ReplayMapCache.LoadAsync(file, match, default, cache);
        Check(cached.Packet309Clocks == null && cached.Wards.Count == fresh.Wards.Count,
            "Cache hits preserve map data without inventing a fresh packet-clock audit.");
    }
}
