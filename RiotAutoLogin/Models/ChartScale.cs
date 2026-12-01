using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record ChartScale(double Minimum, double Maximum, double Step)
{
    public static ChartScale Create(IEnumerable<double> values, bool zero = true, double? minimum = null, double? maximum = null)
    {
        var finite = values.Where(double.IsFinite).ToArray();
        double low = minimum ?? (finite.Length == 0 ? 0 : finite.Min()), high = maximum ?? (finite.Length == 0 ? 1 : finite.Max());
        if (zero) { if (!minimum.HasValue) low = Math.Min(0, low); if (!maximum.HasValue) high = Math.Max(0, high); }
        if (high <= low) { if (!maximum.HasValue) high = low + Math.Max(1, Math.Abs(low) * .1); else low = high - 1; }
        double raw = (high - low) / 5, power = Math.Pow(10, Math.Floor(Math.Log10(raw))), fraction = raw / power;
        double step = (fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 2.5 ? 2.5 : fraction <= 5 ? 5 : 10) * power;
        return new(minimum ?? Math.Floor(low / step) * step, maximum ?? Math.Ceiling(high / step) * step, step);
    }
    public double[] Ticks() => Enumerable.Range(0, Math.Min(20, (int)Math.Round((Maximum - Minimum) / Step) + 1))
        .Select(i => Minimum + i * Step).Where(v => v <= Maximum + Step * .001).ToArray();
    public string Label(double value)
    {
        int precision = Step < 1 ? Math.Min(4, Math.Max(0, (int)Math.Ceiling(-Math.Log10(Step)))) : 0;
        if (Step / Math.Pow(10, Math.Floor(Math.Log10(Step))) == 2.5 && Step < 10) precision++;
        return value.ToString("N" + precision, CultureInfo.CurrentCulture);
    }
}
