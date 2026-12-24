namespace BBDownT.Tests;

public class DownloadResumeValidatorTests
{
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
}
