using System.Globalization;
using System.Text;
using DbOversight.Core.Search;

namespace DbOversight.Core.Metrics;

public enum ChartUnit { Number, Bytes, Percent }

/// <summary>One line of a chart.</summary>
/// <param name="Points">The points drawn. All lines keep the same moments, so their values can be compared.</param>
/// <param name="Path">An SVG path, empty when the line has no points.</param>
/// <param name="Current">The newest value, or null when the readings have stopped.</param>
public sealed record ChartSeries(IReadOnlyList<MetricPoint> Points, string Path, double? Current);

/// <summary>
/// Where the lines of one time chart go. The value axis always starts at zero, so a small wobble never looks like a
/// big change, and all lines share it.
/// </summary>
/// <param name="From">Left edge: the start of the range, or the first point when there is less history than that.</param>
public sealed record ChartLayout(DateTimeOffset From, DateTimeOffset To, double Max, IReadOnlyList<ChartSeries> Series)
{
    /// <summary>A long history is cut into this many slices of time, and only the ends of each slice's swing are drawn.</summary>
    private const int Slices = 120;

    /// <summary>Used until there are enough points to see how often a line is recorded.</summary>
    private static readonly TimeSpan DefaultGap = TimeSpan.FromSeconds(90);

    public bool IsEmpty => Series.All(s => s.Points.Count < 2);

    public static ChartLayout Build(
        IReadOnlyList<IReadOnlyList<MetricPoint>> series, DateTimeOffset now, TimeSpan range,
        double width, double height, ChartUnit unit = ChartUnit.Number, double? fixedMax = null)
    {
        ArgumentNullException.ThrowIfNull(series);
        var start = now - range;
        var visible = series
            .Select(s => s.Where(p => double.IsFinite(p.Value) && p.Timestamp >= start && p.Timestamp <= now).ToArray())
            .ToArray();
        var all = visible.SelectMany(p => p).ToArray();
        var from = all.Length == 0 ? start : all.Min(p => p.Timestamp);
        var highest = all.Length == 0 ? 0 : all.Max(p => p.Value);
        // A value above a fixed limit (a limit that was lowered, say) must still fit on the chart.
        var max = fixedMax is { } f && f > 0 && highest <= f ? f : NiceMax(highest, unit);

        var gaps = visible.Select(GapAfter).ToArray();
        var afterGap = visible.Select((points, i) => StartsAfterGap(points, gaps[i])).ToArray();
        var kept = visible.Any(p => p.Length > 2 * Slices) ? Moments(visible, afterGap, from, now) : null;
        var lines = visible.Select((points, i) =>
        {
            var drawn = kept is null ? points : points.Where(p => kept.Contains(p.Timestamp)).ToArray();
            var isCurrent = points.Length > 0 && now - points[^1].Timestamp <= gaps[i];
            return new ChartSeries(drawn, Path(drawn, afterGap[i], from, now, max, width, height), isCurrent ? points[^1].Value : null);
        }).ToArray();
        return new ChartLayout(from, now, max, lines);
    }

    public static string Format(double value, ChartUnit unit) => unit switch
    {
        ChartUnit.Bytes => DisplayFormat.Bytes(value),
        ChartUnit.Percent => value.ToString("0.#", CultureInfo.InvariantCulture) + "%",
        _ => value.ToString(Math.Abs(value) >= 100 ? "#,0" : "0.##", CultureInfo.InvariantCulture),
    };

    /// <summary>The next round number at or above the value, counted in KB, MB or GB for bytes.</summary>
    private static double NiceMax(double value, ChartUnit unit)
    {
        if (value <= 0) return 1;
        double scale = 1;
        if (unit == ChartUnit.Bytes)
        {
            while (value / scale >= 1024) scale *= 1024;
        }
        var v = value / scale;
        var power = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var step in (ReadOnlySpan<double>)[1, 2, 3, 4, 5, 6, 8, 10])
        {
            if (v <= step * power * (1 + 1e-9)) return step * power * scale;
        }
        return 10 * power * scale;
    }

    /// <summary>Longer than this between two points means that readings were missed.</summary>
    private static TimeSpan GapAfter(MetricPoint[] points)
    {
        if (points.Length < 3) return DefaultGap;
        var usual = points.Skip(1).Select((p, i) => p.Timestamp - points[i].Timestamp).Order().ElementAt((points.Length - 1) / 2);
        return 3 * usual;
    }

    private static HashSet<DateTimeOffset> StartsAfterGap(MetricPoint[] points, TimeSpan gap) =>
        points.Skip(1).Where((p, i) => p.Timestamp - points[i].Timestamp > gap).Select(p => p.Timestamp).ToHashSet();

    /// <summary>
    /// The moments worth drawing: the lowest and highest of every line in each slice, both sides of every gap, and the
    /// newest. So thinning never hides a peak, a dip or an outage.
    /// </summary>
    private static HashSet<DateTimeOffset> Moments(
        MetricPoint[][] lines, HashSet<DateTimeOffset>[] afterGap, DateTimeOffset from, DateTimeOffset to)
    {
        var slice = (to - from) / Slices;
        var kept = new HashSet<DateTimeOffset>();
        for (var line = 0; line < lines.Length; line++)
        {
            var points = lines[line];
            if (points.Length == 0) continue;
            foreach (var group in points.GroupBy(p => (int)((p.Timestamp - from) / slice)))
            {
                kept.Add(group.MinBy(p => p.Value).Timestamp);
                kept.Add(group.MaxBy(p => p.Value).Timestamp);
            }
            for (var i = 1; i < points.Length; i++)
            {
                if (!afterGap[line].Contains(points[i].Timestamp)) continue;
                kept.Add(points[i - 1].Timestamp);
                kept.Add(points[i].Timestamp);
            }
            kept.Add(points[^1].Timestamp);
        }
        return kept;
    }

    private static string Path(
        IReadOnlyList<MetricPoint> points, HashSet<DateTimeOffset> afterGap, DateTimeOffset from, DateTimeOffset to,
        double max, double width, double height)
    {
        var span = (to - from).TotalSeconds;
        var sb = new StringBuilder();
        for (var i = 0; i < points.Count; i++)
        {
            var x = span <= 0 ? 0 : (points[i].Timestamp - from).TotalSeconds / span * width;
            var y = height - Math.Clamp(points[i].Value / max, 0, 1) * height;
            var at = string.Create(CultureInfo.InvariantCulture, $"{x:0.##},{y:0.##}");
            var starts = i == 0 || afterGap.Contains(points[i].Timestamp);
            if (starts)
            {
                // Drawing to the same place makes a dot, so a lone point between two gaps still shows.
                sb.Append(i == 0 ? "" : " ").Append('M').Append(at).Append(" L").Append(at);
            }
            else
            {
                sb.Append(" L").Append(at);
            }
        }
        return sb.ToString();
    }
}
