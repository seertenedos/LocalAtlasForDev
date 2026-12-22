namespace DbOversight.Core.Metrics;

/// <summary>
/// Short chart titles for recorded mongot series. Raw keys such as
/// <c>mongot:mongot_jvm_gc_pause_seconds_count{Scope=jvm,action=end of minor GC,...}/s</c> are far too long for a chart
/// caption; the full key stays on the chart as a tooltip.
/// </summary>
public static class ChartTitles
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["process_cpu_usage"] = "mongot CPU",
        ["system_load_average_1m"] = "Load average (1 min)",
        ["jvm_gc_pause_seconds_count"] = "mongot GC pauses",
    };

    public static string For(string seriesKey)
    {
        ArgumentNullException.ThrowIfNull(seriesKey);
        if (!seriesKey.StartsWith(MetricNames.MongotPrefix, StringComparison.Ordinal))
        {
            return seriesKey;
        }
        var key = seriesKey[MetricNames.MongotPrefix.Length..];
        var rate = key.EndsWith("/s", StringComparison.Ordinal) ? "/s" : "";
        key = key[..^rate.Length];

        var brace = key.IndexOf('{');
        var name = brace < 0 ? key : key[..brace];
        if (name.StartsWith("mongot_", StringComparison.Ordinal))
        {
            name = name["mongot_".Length..];
        }
        var labels = brace < 0 ? new Dictionary<string, string>() : ParseLabels(key[(brace + 1)..].TrimEnd('}'));
        labels.Remove("Scope");

        string title;
        IEnumerable<string> details;
        if (name == "jvm_memory_used_bytes")
        {
            title = labels.GetValueOrDefault("area") == "nonheap" ? "mongot non-heap" : "mongot heap";
            details = labels.TryGetValue("id", out var id) ? [id] : [];
        }
        else if (name == "jvm_gc_pause_seconds_count")
        {
            title = Known[name];
            details = new[] { GcAction(labels.GetValueOrDefault("action")), labels.GetValueOrDefault("cause") }
                .Where(v => !string.IsNullOrEmpty(v))!;
        }
        else
        {
            title = Known.GetValueOrDefault(name) ?? name.Replace('_', ' ');
            details = labels.Values;
        }

        var tail = string.Join(", ", details);
        return tail.Length == 0 ? title + rate : $"{title}{rate}: {tail}";
    }

    private static string? GcAction(string? action) => action switch
    {
        "end of minor GC" => "minor",
        "end of major GC" => "major",
        _ => action,
    };

    private static Dictionary<string, string> ParseLabels(string text)
    {
        // KeyFor joins sorted name=value pairs with ','. Values never contain '=' in mongot's output; a ',' inside a
        // value is re-joined onto the previous value.
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string? last = null;
        foreach (var part in text.Split(','))
        {
            var eq = part.IndexOf('=');
            if (eq > 0)
            {
                last = part[..eq];
                result[last] = part[(eq + 1)..];
            }
            else if (last is not null)
            {
                result[last] += "," + part;
            }
        }
        return result;
    }
}
