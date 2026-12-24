namespace BBDownT.Tests;

public class QualityNamesTests
{
    [Fact]
    public void DfnPriority_AcceptsEnglishAndChineseNames()
    {
        var priority = Program.ParseDfnPriority("4k, 1080P+, 杜比视界，1080P 高码率, 720p");

        Assert.Equal(0, priority["4K 超清"]);
        Assert.Equal(1, priority["1080P 高码率"]);
        Assert.Equal(2, priority["杜比视界"]);
        Assert.Equal(3, priority["720P 高清"]);
        Assert.Equal(4, priority.Count);
    }
}
