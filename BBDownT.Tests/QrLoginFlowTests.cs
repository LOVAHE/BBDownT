using BBDownT.Core.Util;

namespace BBDownT.Tests;

public class QrLoginFlowTests
{
    [Fact]
    public async Task SharedPolling_NotifiesScanOnceAndStopsAtSuccess()
    {
        var statuses = new Queue<QrLoginStatus>([
            QrLoginStatus.Waiting, QrLoginStatus.Scanned, QrLoginStatus.Scanned,
            QrLoginStatus.Success, QrLoginStatus.Expired
        ]);
        var scanned = 0;
        var delays = new List<TimeSpan>();
        var result = await BBDownTLoginUtil.WaitForQrLoginAsync(
            () => Task.FromResult(statuses.Dequeue()),
            interval => { delays.Add(interval); return Task.CompletedTask; },
            TimeSpan.FromSeconds(2), () => scanned++, 10);

        Assert.Equal(QrLoginStatus.Success, result);
        Assert.Equal(1, scanned);
        Assert.Equal(4, delays.Count);
        Assert.All(delays, interval => Assert.Equal(TimeSpan.FromSeconds(2), interval));
        Assert.Single(statuses);
    }

    [Theory]
    [InlineData("""{"code":0,"data":{"code":86101,"message":"未扫码"}}""", "Waiting")]
    [InlineData("""{"code":0,"data":{"code":86090,"message":"二维码已扫码未确认"}}""", "Scanned")]
    [InlineData("""{"code":0,"data":{"code":86038,"message":"二维码已失效"}}""", "Expired")]
    [InlineData("""{"code":0,"data":{"code":0,"message":"","url":"https://example.invalid/"}}""", "Success")]
    public void WebPolling_MapsDocumentedStatuses(string response, string expected)
    {
        Assert.Equal(expected, BBDownTLoginUtil.ReadWebQrStatus(response).ToString());
    }

    [Theory]
    [InlineData("""{"code":86039,"message":"二维码尚未确认"}""", "Waiting")]
    [InlineData("""{"code":86090,"message":"二维码已扫码未确认"}""", "Scanned")]
    [InlineData("""{"code":86038,"message":"二维码已失效"}""", "Expired")]
    [InlineData("""{"code":0,"message":"0","data":{"access_token":"synthetic"}}""", "Success")]
    public void TvPolling_MapsDocumentedStatuses(string response, string expected)
    {
        Assert.Equal(expected, BBDownTLoginUtil.ReadTvQrStatus(response).ToString());
    }

    [Fact]
    public void Polling_UnknownStatusIsAnErrorRatherThanSuccess()
    {
        var web = Assert.Throws<BilibiliApiException>(() => BBDownTLoginUtil.ReadWebQrStatus(
            """{"code":0,"data":{"code":86099,"message":"未知状态"}}"""));
        var tv = Assert.Throws<BilibiliApiException>(() => BBDownTLoginUtil.ReadTvQrStatus(
            """{"code":-3,"message":"API校验密匙错误"}"""));

        Assert.Equal(86099, web.Code);
        Assert.Equal("查询扫码状态失败：未知状态（错误码 86099）", web.Message);
        Assert.Equal(-3, tv.Code);
        Assert.Equal("查询扫码状态失败：API校验密匙错误（错误码 -3）", tv.Message);
        Assert.Throws<InvalidOperationException>(() => BBDownTLoginUtil.ReadTvQrStatus("""{"code":"pending"}"""));
    }

    [Theory]
    [InlineData("", "bade74707e7cbba79bd4d9924d1a9c3e")]
    [InlineData("auth-code", "e19c7713650bed82cbdb87313bb414b8")]
    public void TvLoginParameters_KeepTheirOrderAndSignature(string authCode, string sign)
    {
        var parms = BBDownTUtil.GetTVLoginParms("device", "buvid", "fingerprint", authCode, "1700000000");

        Assert.Equal("appkey,auth_code,bili_local_id,build,buvid,channel,device,device_id,device_name,device_platform,"
            + "fingerprint,guid,local_fingerprint,local_id,mobi_app,networkstate,platform,sys_ver,ts,sign",
            string.Join(',', parms.Keys));
        Assert.Equal(sign, parms["sign"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QrCode_IsPrintedEvenWhenThePngCannotBeSaved(bool writable)
    {
        using var files = new MediaTestDirectory();
        var png = Path.Combine(files.Root, "qrcode.png");
        if (!writable) files.CreateDirectory("qrcode.png");
        var directory = Environment.CurrentDirectory;
        var console = Console.Out;
        using var output = new StringWriter();
        try
        {
            Environment.CurrentDirectory = files.Root;
            Console.SetOut(output);
            await BBDownTLoginUtil.ShowQrCodeAsync("https://example.invalid/login");
            Assert.Equal(writable, File.Exists(png));
            BBDownTLoginUtil.DeleteQrCodeIfShown();
            BBDownTLoginUtil.DeleteQrCodeIfShown();
        }
        finally
        {
            Console.SetOut(console);
            Environment.CurrentDirectory = directory;
        }

        Assert.Contains("█", output.ToString());
        Assert.Equal(writable, output.ToString().Contains("qrcode.png"));
        Assert.False(File.Exists(png));
    }
}
