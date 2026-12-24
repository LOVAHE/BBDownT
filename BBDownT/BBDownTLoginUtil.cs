using QRCoder;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static BBDownT.BBDownTUtil;
using static BBDownT.Core.Logger;
using System.Text;
using System.Text.Json;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Linq;
using BBDownT.Core.Util;
using static BBDownT.Core.UiText;

namespace BBDownT;

internal enum QrLoginStatus { Waiting, Scanned, Expired, Success }

internal static class BBDownTLoginUtil
{
    internal static async Task<QrLoginStatus> WaitForQrLoginAsync(
        Func<Task<QrLoginStatus>> poll, Func<TimeSpan, Task> delay, TimeSpan interval,
        Action onScanned, int maxPolls = int.MaxValue)
    {
        var scanned = false;
        for (var count = 0; count < maxPolls; count++)
        {
            await delay(interval);
            var status = await poll();
            switch (status)
            {
                case QrLoginStatus.Waiting: break;
                case QrLoginStatus.Scanned:
                    if (!scanned) { onScanned(); scanned = true; }
                    break;
                case QrLoginStatus.Expired:
                case QrLoginStatus.Success: return status;
                default: throw new InvalidOperationException(T("登录接口返回了未知扫码状态", "The login API returned an unknown QR code status"));
            }
        }
        return QrLoginStatus.Waiting;
    }

    internal static void PrintQrCode(Uri url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url.AbsoluteUri, QRCodeGenerator.ECCLevel.Q);
        PrintQrCode(data);
    }

    private static void PrintQrCode(QRCodeData data)
    {
        try
        {
            Console.ForegroundColor = ConsoleColor.Black;
            Console.BackgroundColor = ConsoleColor.White;
            foreach (var row in CreateQrRows(data)) Console.WriteLine(row);
        }
        finally { Console.ResetColor(); }
    }

    internal static string[] CreateQrRows(QRCodeData data)
    {
        var matrix = data.ModuleMatrix;
        var rows = new string[(matrix.Count + 1) / 2];
        for (var y = 0; y < matrix.Count; y += 2)
        {
            var row = new char[matrix.Count];
            for (var x = 0; x < matrix.Count; x++)
            {
                var top = matrix[y][x];
                var bottom = y + 1 < matrix.Count && matrix[y + 1][x];
                row[x] = top ? bottom ? '█' : '▀' : bottom ? '▄' : ' ';
            }
            rows[y / 2] = new string(row);
        }
        return rows;
    }

    internal static async Task ShowQrCodeAsync(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        using var png = new PngByteQRCode(data);
        try
        {
            await File.WriteAllBytesAsync("qrcode.png", png.GetGraphic(7));
            qrCodeSaved = true;
            Log(T("生成二维码成功: qrcode.png, 请打开并扫描, 或扫描打印的二维码", "QR code saved to qrcode.png. Open and scan it, or scan the one printed below"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        PrintQrCode(data);
    }

    private static async Task<(string ResponseBody, string[] SetCookieHeaders)> GetLoginStatusAsync(string qrcodeKey)
    {
        string queryUrl = $"https://passport.bilibili.com/x/passport-login/web/qrcode/poll?qrcode_key={qrcodeKey}&source=main-fe-header";
        using var request = new HttpRequestMessage(HttpMethod.Get, queryUrl);
        HTTPUtil.ApplyWebRequestHeaders(request, queryUrl, sendCookie: false, forceAuthenticatedProfile: true);
        request.Headers.TryAddWithoutValidation("Referer", "https://www.bilibili.com/");
        request.Headers.CacheControl = CacheControlHeaderValue.Parse("no-cache");

        using var response = (await HTTPUtil.AppHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)).EnsureSuccessStatusCode();
        var responseBody = await response.Content.ReadAsStringAsync();
        var setCookieHeaders = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.ToArray()
            : [];
        return (responseBody, setCookieHeaders);
    }

    private static volatile bool qrCodeSaved;
    internal static volatile bool QrCodeShown;

    internal static void DeleteQrCodeIfShown()
    {
        if (!qrCodeSaved) return;
        qrCodeSaved = false;
        try { File.Delete("qrcode.png"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogWarn(T($"删除qrcode.png失败：{ErrorText.Describe(e)}", $"Couldn't delete qrcode.png: {ErrorText.Describe(e)}"));
        }
    }

    private static async Task<int> LoginWithQrCodeAsync(Func<Task<string>> getUrl, Func<Task<string>> poll,
        Func<string, QrLoginStatus> readStatus, Action<JsonElement> save, CancellationToken cancellationToken)
    {
        try
        {
            string url = await getUrl();
            Log(T("生成二维码...", "Generating the QR code..."));
            await ShowQrCodeAsync(url);
            QrCodeShown = true;
            var response = "";
            var status = await WaitForQrLoginAsync(async () =>
            {
                response = await poll();
                return readStatus(response);
            }, delay => Task.Delay(delay, cancellationToken), TimeSpan.FromSeconds(1), () => Log(T("扫码成功, 请确认...", "Scanned. Confirm the login on your phone...")));
            if (status == QrLoginStatus.Expired) { LogColor(T("二维码已过期, 请重新执行登录指令.", "The QR code has expired. Run the login command again.")); return 1; }
            using var loginDoc = JsonDocument.Parse(response);
            save(BilibiliApi.ReadPayload(loginDoc.RootElement, T("完成登录", "Completing login")));
            Log(T("登录成功", "Logged in"));
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { Log(T("已取消登录", "Sign-in canceled")); return 1; }
        catch (Exception e) { LogError(ErrorText.Describe(e)); return 1; }
        finally { DeleteQrCodeIfShown(); QrCodeShown = false; }
    }

    public static Task<int> LoginWEB(CancellationToken cancellationToken = default)
    {
        var qrcodeKey = "";
        string[] setCookieHeaders = [];
        return LoginWithQrCodeAsync(async () =>
        {
            AuthenticatedWebProfileStore.Configure();
            Log(T("获取登录地址...", "Getting the login URL..."));
            string loginUrl = "https://passport.bilibili.com/x/passport-login/web/qrcode/generate?source=main-fe-header";
            using var qrDocument = JsonDocument.Parse(await HTTPUtil.GetAuthenticatedWebSourceAsync(loginUrl));
            string url = BilibiliApi.ReadPayload(qrDocument.RootElement, T("获取登录二维码", "Getting login QR code")).GetProperty("url").ToString();
            qrcodeKey = GetQueryString("qrcode_key", url);
            return url;
        }, async () =>
        {
            (var responseBody, setCookieHeaders) = await GetLoginStatusAsync(qrcodeKey);
            return responseBody;
        }, ReadWebQrStatus, loginData =>
        {
            string cc = loginData.GetProperty("url").ToString();
            string? refreshToken = loginData.TryGetProperty("refresh_token", out var refreshTokenElement)
                ? refreshTokenElement.GetString() : null;
            var cookie = BBDownTCookieRefreshUtil.NormalizeLoginCookie(cc, refreshToken, setCookieHeaders);
            if (!BBDownTCookieRefreshUtil.HasRequiredLoginCookies(cookie))
                throw new InvalidOperationException(T("登录响应缺少SESSDATA或bili_jct，未覆盖现有Cookie文件。", "The login response is missing SESSDATA or bili_jct; the existing Cookie file was not overwritten."));
            LoginFiles.Default.Save("BBDownT.data", cookie);
        }, cancellationToken);
    }

    public static Task<int> LoginTV(CancellationToken cancellationToken = default)
    {
        string loginUrl = "https://passport.snm0516.aisee.tv/x/passport-tv-login/qrcode/auth_code";
        string pollUrl = "https://passport.bilibili.com/x/passport-tv-login/qrcode/poll";
        string deviceId = GetRandomString(20);
        string buvid = GetRandomString(37);
        string fingerprint = $"{DateTime.Now:yyyyMMddHHmmssfff}{GetRandomString(45)}";
        var parms = GetTVLoginParms(deviceId, buvid, fingerprint, "", AppKeys.UnixSeconds());
        return LoginWithQrCodeAsync(async () =>
        {
            Log(T("获取登录地址...", "Getting the login URL..."));
            using var qrDocument = JsonDocument.Parse(await PostFormAsync(loginUrl, parms));
            var qrData = BilibiliApi.ReadPayload(qrDocument.RootElement, T("获取登录二维码", "Getting login QR code"));
            string url = qrData.GetProperty("url").ToString();
            string authCode = qrData.GetProperty("auth_code").ToString();
            parms = GetTVLoginParms(deviceId, buvid, fingerprint, authCode, AppKeys.UnixSeconds());
            return url;
        }, () => PostFormAsync(pollUrl, parms), ReadTvQrStatus, loginData =>
        {
            string cc = loginData.GetProperty("access_token").ToString();
            LoginFiles.Default.Save("BBDownTTV.data", "access_token=" + cc);
        }, cancellationToken);
    }

    private static async Task<string> PostFormAsync(string url, Dictionary<string, string> parms)
    {
        using var response = await HTTPUtil.AppHttpClient.PostAsync(url, new FormUrlEncodedContent(parms));
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync());
    }

    internal static QrLoginStatus ReadWebQrStatus(string responseBody)
    {
        using var document = JsonDocument.Parse(responseBody);
        return ReadQrStatus(BilibiliApi.ReadPayload(document.RootElement, T("查询扫码状态", "Checking QR code status")), "86101");
    }

    internal static QrLoginStatus ReadTvQrStatus(string responseBody)
    {
        using var document = JsonDocument.Parse(responseBody);
        return ReadQrStatus(document.RootElement, "86039");
    }

    private static QrLoginStatus ReadQrStatus(JsonElement status, string waitingCode)
    {
        var code = status.GetProperty("code").ToString();
        if (code == waitingCode) return QrLoginStatus.Waiting;
        return code switch
        {
            "0" => QrLoginStatus.Success,
            "86090" => QrLoginStatus.Scanned,
            "86038" => QrLoginStatus.Expired,
            _ => throw BilibiliApi.GetError(status, T("查询扫码状态", "Checking QR code status"))
                ?? new InvalidOperationException(T("登录接口返回了未知扫码状态", "The login API returned an unknown QR code status"))
        };
    }
}
