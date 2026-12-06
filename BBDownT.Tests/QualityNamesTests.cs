using BBDownT.Core;

namespace BBDownT.Tests;

public class QualityNamesTests
{
    [Theory]
    [InlineData("8K 超高清", "8K")]
    [InlineData("杜比视界", "Dolby Vision")]
    [InlineData("HDR 真彩", "HDR")]
    [InlineData("1080P 高帧率", "1080P60")]
    [InlineData("1080P 高码率", "1080P+")]
    [InlineData("1080P 高清", "1080P")]
    [InlineData("480P 清晰", "480P")]
    [InlineData("HDR Vivid", "HDR Vivid")]
    [InlineData("720P HD", "720P HD")]
    public void Display_ShowsShortEnglishNames(string name, string english)
    {
        var previous = UiText.English;
        try
        {
            UiText.English = true;
            Assert.Equal(english, QualityNames.Display(name));
            UiText.English = false;
            Assert.Equal(name, QualityNames.Display(name));
        }
        finally
        {
            UiText.English = previous;
        }
    }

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
