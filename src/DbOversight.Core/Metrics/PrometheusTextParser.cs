using System.Globalization;
using System.Text;

namespace DbOversight.Core.Metrics;

/// <summary>Parses the Prometheus text exposition format served by mongot on port 9946.</summary>
public static class PrometheusTextParser
{
    private static readonly IReadOnlyDictionary<string, string> NoLabels =
        System.Collections.Frozen.FrozenDictionary<string, string>.Empty;

    public static IReadOnlyList<MetricSample> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new List<MetricSample>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            if (TryParseLine(line, out var sample))
            {
                result.Add(sample);
            }
        }
        return result;
    }

    private static bool TryParseLine(string line, out MetricSample sample)
    {
        sample = null!;
        var i = 0;
        while (i < line.Length && line[i] != '{' && !char.IsWhiteSpace(line[i])) i++;
        var name = line[..i];
        if (name.Length == 0) return false;

        IReadOnlyDictionary<string, string> labels = NoLabels;
        if (i < line.Length && line[i] == '{')
        {
            if (!TryParseLabels(line, ref i, out labels)) return false;
        }

        var fields = line[i..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length is < 1 or > 2) return false;
        if (!TryParseValue(fields[0], out var value)) return false;

        sample = new MetricSample(name, labels, value);
        return true;
    }

    // i points at '{'; on success it points just past the closing '}'.
    private static bool TryParseLabels(string line, ref int i, out IReadOnlyDictionary<string, string> labels)
    {
        var dict = new Dictionary<string, string>();
        labels = dict;
        i++;
        while (true)
        {
            while (i < line.Length && (line[i] == ',' || char.IsWhiteSpace(line[i]))) i++;
            if (i >= line.Length) return false;
            if (line[i] == '}') { i++; return true; }

            var start = i;
            while (i < line.Length && line[i] != '=') i++;
            if (i + 1 >= line.Length || line[i + 1] != '"') return false;
            var key = line[start..i].Trim();
            i += 2;

            var value = new StringBuilder();
            var closed = false;
            while (i < line.Length)
            {
                var c = line[i++];
                if (c == '\\' && i < line.Length)
                {
                    var n = line[i++];
                    value.Append(n switch { 'n' => '\n', _ => n });
                }
                else if (c == '"') { closed = true; break; }
                else value.Append(c);
            }
            if (!closed || key.Length == 0) return false;
            dict[key] = value.ToString();
        }
    }

    private static bool TryParseValue(string token, out double value)
    {
        switch (token)
        {
            case "+Inf": value = double.PositiveInfinity; return true;
            case "-Inf": value = double.NegativeInfinity; return true;
            case "NaN": value = double.NaN; return true;
        }
        return double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
