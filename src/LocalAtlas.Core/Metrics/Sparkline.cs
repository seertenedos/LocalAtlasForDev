using System.Globalization;
using System.Text;

namespace LocalAtlas.Core.Metrics;

/// <summary>Builds an SVG path for a small time-series chart.</summary>
public static class Sparkline
{
    public static string Path(IReadOnlyList<MetricPoint> points, double width, double height,
        double? fixedMin = null, double? fixedMax = null)
    {
        var pts = points.Where(p => double.IsFinite(p.Value)).ToArray();
        if (pts.Length < 2)
        {
            return "";
        }
        var t0 = pts[0].Timestamp;
        var span = (pts[^1].Timestamp - t0).TotalSeconds;
        var min = fixedMin ?? pts.Min(p => p.Value);
        var max = fixedMax ?? pts.Max(p => p.Value);
        var range = max - min;

        var sb = new StringBuilder();
        for (var i = 0; i < pts.Length; i++)
        {
            var x = span <= 0 ? 0 : (pts[i].Timestamp - t0).TotalSeconds / span * width;
            var y = range <= 0 ? height / 2 : height - (pts[i].Value - min) / range * height;
            sb.Append(i == 0 ? 'M' : ' ').Append(i == 0 ? "" : "L")
              .Append(x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
              .Append(y.ToString("0.##", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
