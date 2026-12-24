using System.Text.Json;
using BBDownT.Core;

namespace BBDownT.Tests;

public class ParserResponseShapeTests
{
    [Theory]
    [InlineData("{\"data\":{\"v_voucher\":\"voucher-test\"}}", true)]
    [InlineData("{\"data\":{\"v_voucher\":\"\"}}", false)]
    [InlineData("{\"data\":{\"dash\":{}}}", false)]
    [InlineData("not-json", false)]
    public void IsRiskControlVoucherResponse_UsesJsonShape(string json, bool expected)
    {
        Assert.Equal(expected, Parser.IsRiskControlVoucherResponse(json));
    }

    [Theory]
    [InlineData("{\"data\":{\"dash\":{}}}", "dash")]
    [InlineData("{\"result\":{\"durl\":[]}}", "durl")]
    [InlineData("{\"result\":{\"video_info\":{\"dash\":{}}}}", "dash")]
    [InlineData("{\"dash\":{}}", "dash")]
    public void SelectResponseRoot_SupportsKnownEnvelopeShapes(string json, string expectedProperty)
    {
        using var document = JsonDocument.Parse(json);

        var root = Parser.SelectResponseRoot(document.RootElement);

        Assert.True(root.TryGetProperty(expectedProperty, out _));
    }

    [Theory]
    [InlineData("{\"is_preview\":1}", true)]
    [InlineData("{\"result\":{\"is_preview\":true}}", true)]
    [InlineData("{\"result\":{\"video_info\":{\"is_preview\":1}}}", true)]
    [InlineData("{\"data\":{\"video_info\":{\"is_preview\":true}}}", true)]
    [InlineData("{\"result\":{\"is_preview\":0,\"is_drm\":true}}", false)]
    [InlineData("{\"result\":{\"is_preview\":1.25}}", false)]
    [InlineData("{\"result\":\"success\",\"is_preview\":1}", true)]
    [InlineData("[]", false)]
    public void PreviewMetadata_RecognizesSupportedEnvelopesWithoutConfusingDrm(string json, bool expected)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal(expected, Parser.IsPreviewOnlyResponse(document.RootElement));
    }
}
