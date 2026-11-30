using System;
using System.Threading;
using System.Threading.Tasks;

namespace RiotAutoLogin.Services;

internal static class AutoPickService
{
    internal static async Task<bool> PickAsync(AutoPickSettings settings, string actionId,
        Func<int, string, bool, bool> select, CancellationToken token,
        Func<int, CancellationToken, Task>? delay = null)
    {
        int primary = settings.PickChampionId, secondary = settings.SecondaryChampionId;
        int hoverDelay = settings.PickHoverDelayMs, lockDelay = settings.PickLockDelayMs;
        bool instant = settings.InstantLock;
        delay ??= Task.Delay;
        if (primary <= 0) return false;
        if (hoverDelay > 0) await delay(hoverDelay, token);
        token.ThrowIfCancellationRequested();
        int selected = primary;
        if (!select(primary, actionId, false))
        {
            if (secondary <= 0 || secondary == primary || !select(secondary, actionId, false)) return false;
            selected = secondary;
        }
        if (!instant && lockDelay <= 0) return true; // Hover-only preference.
        if (!instant) await delay(lockDelay, token);
        token.ThrowIfCancellationRequested();
        return select(selected, actionId, true);
    }
}
