using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class DisplayFormatTests
{
    [Theory]
    [InlineData(null, "–")]
    [InlineData(0d, "0 B")]
    [InlineData(1023d, "1023 B")]
    [InlineData(53938d, "52.7 KB")]
    [InlineData(5d * 1024 * 1024, "5.0 MB")]
    [InlineData(3.5d * 1024 * 1024 * 1024, "3.5 GB")]
    public void Bytes(double? value, string expected) => Assert.Equal(expected, DisplayFormat.Bytes(value));

    [Theory]
    [InlineData(null, "–")]
    [InlineData(500d, "500")]
    [InlineData(1234567d, "1,234,567")]
    public void Count(double? value, string expected) => Assert.Equal(expected, DisplayFormat.Count(value));

    [Theory]
    [InlineData(null, "–")]
    [InlineData(0d, "0 ms")]
    [InlineData(1250d, "1.3 s")]
    [InlineData(125000d, "2.1 min")]
    public void Lag(double? value, string expected) => Assert.Equal(expected, DisplayFormat.Lag(value));

    [Theory]
    [InlineData(SearchIndexStatus.Ready, "ok")]
    [InlineData(SearchIndexStatus.Pending, "busy")]
    [InlineData(SearchIndexStatus.Building, "busy")]
    [InlineData(SearchIndexStatus.Deleting, "busy")]
    [InlineData(SearchIndexStatus.Stale, "warn")]
    [InlineData(SearchIndexStatus.Failed, "bad")]
    [InlineData(SearchIndexStatus.DoesNotExist, "bad")]
    [InlineData(SearchIndexStatus.Unknown, "warn")]
    public void Status_tone(SearchIndexStatus status, string tone) => Assert.Equal(tone, DisplayFormat.StatusTone(status));

    [Theory]
    [InlineData(SearchIndexStatus.DoesNotExist, "DOES NOT EXIST")]
    [InlineData(SearchIndexStatus.Ready, "READY")]
    public void Status_label_matches_atlas_wording(SearchIndexStatus status, string label) => Assert.Equal(label, DisplayFormat.StatusLabel(status));

    [Theory]
    [InlineData(SearchIndexType.Search, "Search")]
    [InlineData(SearchIndexType.VectorSearch, "Vector search")]
    public void Type_label(SearchIndexType type, string label) => Assert.Equal(label, DisplayFormat.TypeLabel(type));
}
