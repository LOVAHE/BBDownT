using BBDownT.Core;
using BBDownT.Core.Protobuf;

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
    public void Headers_UseCompatibilityProfileAuthority()
    {
        var headers = AppHelper.GetHeader();

        Assert.Equal("grpc.biliapi.net", headers["Host"]);
    }
}
