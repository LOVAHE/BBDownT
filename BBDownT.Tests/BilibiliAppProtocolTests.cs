using BBDownT.Core;
using BBDownT.Core.Protobuf;
using Google.Protobuf;

namespace BBDownT.Tests;

public class BilibiliAppProtocolTests
{
    [Fact]
    public void Payload_RequestsCompatibilityProfileMaximumQuality()
    {
        var framed = AppHelper.GetPayload(
            1,
            2,
            PlayViewReq.Types.CodeType.Code265);

        var request = PlayViewReq.Parser.ParseFrom(AppHelper.ReadMessage(framed));

        Assert.Equal(129, request.Qn);
    }

    [Fact]
    public void DanmakuMessages_UseTheAppFieldNumbers()
    {
        Assert.Equal("100718012003", Convert.ToHexString(
            new DanmakuSegmentRequest { Oid = 7, Type = 1, SegmentIndex = 3 }.ToByteArray()));

        var entry = DanmakuSegment.Parser.ParseFrom(Convert.FromHexString(
            "0A19080110DC0B1805201928FF01320261623A0162400948055801")).Entries.Single();

        Assert.Equal((1, 1500, 5, 25, 255u, "ab", "b", 9, 5, 1), (entry.Id, entry.Progress, entry.Mode, entry.FontSize,
            entry.Color, entry.SenderHash, entry.Content, entry.SentAt, entry.Weight, entry.Pool));
    }

    [Fact]
    public void Headers_UseCompatibilityProfileAuthority()
    {
        var headers = AppHelper.GetHeader();

        Assert.Equal("grpc.biliapi.net", headers["Host"]);
    }
}
