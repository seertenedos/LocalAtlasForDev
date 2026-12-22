using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class PrometheusTextParserTests
{
    [Fact]
    public void Parses_plain_sample()
    {
        var samples = PrometheusTextParser.Parse("up 1\n");
        var s = Assert.Single(samples);
        Assert.Equal("up", s.Name);
        Assert.Equal(1d, s.Value);
        Assert.Empty(s.Labels);
    }

    [Fact]
    public void Parses_labels_and_ignores_comments_and_blank_lines()
    {
        const string text = """
            # HELP mongot_index_size bytes
            # TYPE mongot_index_size gauge

            mongot_index_size{index="idx1",db="app"} 2048
            """;
        var s = Assert.Single(PrometheusTextParser.Parse(text));
        Assert.Equal("mongot_index_size", s.Name);
        Assert.Equal(2048d, s.Value);
        Assert.Equal("idx1", s.Labels["index"]);
        Assert.Equal("app", s.Labels["db"]);
    }

    [Fact]
    public void Handles_escaped_quotes_and_commas_inside_label_values()
    {
        var s = Assert.Single(PrometheusTextParser.Parse("m{a=\"x,\\\"y\\\"\",b=\"2\"} 5"));
        Assert.Equal("x,\"y\"", s.Labels["a"]);
        Assert.Equal("2", s.Labels["b"]);
    }

    [Theory]
    [InlineData("m +Inf", double.PositiveInfinity)]
    [InlineData("m -Inf", double.NegativeInfinity)]
    [InlineData("m 1.5e3", 1500d)]
    public void Parses_special_values(string line, double expected)
        => Assert.Equal(expected, Assert.Single(PrometheusTextParser.Parse(line)).Value);

    [Fact]
    public void Parses_nan()
        => Assert.True(double.IsNaN(Assert.Single(PrometheusTextParser.Parse("m NaN")).Value));

    [Fact]
    public void Ignores_optional_timestamp()
        => Assert.Equal(7d, Assert.Single(PrometheusTextParser.Parse("m 7 1700000000000")).Value);

    [Theory]
    [InlineData("garbage")]
    [InlineData("m{unterminated 1")]
    [InlineData("m notanumber")]
    public void Skips_malformed_lines(string line)
        => Assert.Empty(PrometheusTextParser.Parse(line));

    [Fact]
    public void Null_input_is_rejected()
        => Assert.Throws<ArgumentNullException>(() => PrometheusTextParser.Parse(null!));
}
