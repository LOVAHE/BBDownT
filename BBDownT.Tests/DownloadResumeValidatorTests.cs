using System.Net;
using System.Net.Http.Headers;

namespace BBDownT.Tests;

public class DownloadResumeValidatorTests
{
    [Fact]
    public void Matches_PrefersEntityTag()
    {
        var validator = new DownloadResumeValidator("\"entity-v1\"", null);
        using var matching = CreateResponse("\"entity-v1\"");
        using var changed = CreateResponse("\"entity-v2\"");

        Assert.True(validator.Matches(DownloadResumeValidator.FromResponse(matching)));
        Assert.False(validator.Matches(DownloadResumeValidator.FromResponse(changed)));
    }

    [Theory]
    [InlineData("\"7AB7C65AAC4D3C8E6FBE6575C1E6C497\"", "\"7ab7c65aac4d3c8e6fbe6575c1e6c497\"", true)]
    [InlineData("\"7AB7C65AAC4D3C8E6FBE6575C1E6C497\"", "\"7ab7c65aac4d3c8e6fbe6575c1e6c498\"", false)]
    [InlineData("\"Entity-V1\"", "\"entity-v1\"", false)]
    public void OnlyMd5TagsIgnoreLetterCase(string first, string second, bool same)
    {
        var validator = new DownloadResumeValidator(first, null);
        var other = new DownloadResumeValidator(second, DateTimeOffset.UnixEpoch);

        Assert.Equal(same, validator.Matches(other));
        Assert.Equal(same, validator.SameVersionAs(other));
        Assert.Equal(!same, validator.KnownChanged(other));
        Assert.Equal(same, validator.DiffersOnlyInCase(other));
        Assert.False(validator.DiffersOnlyInCase(validator));
    }

    private static HttpResponseMessage CreateResponse(string entityTag)
    {
        return new HttpResponseMessage(HttpStatusCode.PartialContent)
        {
            Headers = { ETag = EntityTagHeaderValue.Parse(entityTag) },
            Content = new ByteArrayContent([])
        };
    }
}
