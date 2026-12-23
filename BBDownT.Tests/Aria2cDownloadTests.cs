using System.Net;
using System.Net.Http.Headers;

namespace BBDownT.Tests;

public class Aria2cDownloadTests
{
    [Fact]
    public void EnsureAria2cDownloadSucceeded_AcceptsSuccessfulCompletedFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            BBDownTDownloadUtil.EnsureAria2cDownloadSucceeded(0, path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EnsureAria2cDownloadSucceeded_RejectsNonZeroExitEvenWhenOldFileExists()
    {
        var path = Path.GetTempFileName();
        try
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => BBDownTDownloadUtil.EnsureAria2cDownloadSucceeded(7, path));

            Assert.Contains("7", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EnsureAria2cDownloadSucceeded_RejectsMissingOutput()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bbdownt-{Guid.NewGuid():N}");

        Assert.Throws<InvalidOperationException>(
            () => BBDownTDownloadUtil.EnsureAria2cDownloadSucceeded(0, path));
    }

    [Theory]
    [InlineData("", new string[] { })]
    [InlineData("-x16 -s16", new[] { "-x16", "-s16" })]
    [InlineData("--all-proxy=\"http://127.0.0.1:7890\"", new[] { "--all-proxy=http://127.0.0.1:7890" })]
    [InlineData("\"a b\"\tc", new[] { "a b", "c" })]
    [InlineData("a\\\"b", new[] { "a\"b" })]
    [InlineData("a\\\\\"b c\"", new[] { "a\\b c" })]
    [InlineData("C:\\dir\\ \"\"", new[] { "C:\\dir\\", "" })]
    [InlineData("\"x\"\"y\"", new[] { "x\"y" })]
    public void ExtraArguments_KeepTheirPreviousSplitting(string arguments, string[] expected)
    {
        Assert.Equal(expected, BBDownTAria2c.SplitArguments(arguments));
    }

    [Fact]
    public void UrlAndOutputNames_StaySingleArgumentsEvenWithQuotes()
    {
        const string url = "https://upos.example.test/v.m4s?a=\" --on-download-complete=x \"";
        const string path = "/in-memory/out \" -d /etc \"/name \" --log=/tmp/x \".mp4";

        var args = BBDownTAria2c.BuildDownloadArguments(url, path, "", international: false);

        Assert.Equal(new[] { url, "-d", Path.GetDirectoryName(path)!, "-o", Path.GetFileName(path) }, args.TakeLast(5));
        Assert.DoesNotContain(args, argument => argument.StartsWith("--on-download-complete") || argument.StartsWith("--log"));
    }

    [Theory]
    [InlineData(22, new long[] { 0, 4096 })]
    [InlineData(7, new long[] { 0 })]
    public async Task RefusedWholeFileRequests_AreRetriedWithTheFileSize(int firstExitCode, long[] expectedSizes)
    {
        using var client = new HttpClient(new DelegateHandler(request =>
        {
            if (!request.IsSizeProbe()) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([1]) };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 0, 4096);
            return response;
        }));
        var sizes = new List<long>();

        var exitCode = await BBDownTDownloadUtil.RetryWithKnownSizeAsync("https://cdn.test/v.m4s", new(), size =>
        {
            sizes.Add(size ?? 0);
            return Task.FromResult(size is null ? firstExitCode : 0);
        }, code => code, client);

        Assert.Equal(expectedSizes, sizes);
        Assert.Equal(firstExitCode == 22 ? 0 : firstExitCode, exitCode);
    }

    [Fact]
    public void KnownSize_IsHandedOverWithTheUntouchedUrlAndName()
    {
        const string url = "https://upos.example.test/v.m4s?a=1&uparams=e,oi&b=<x>";
        const string path = "/in-memory/out/a & \"b\".mp4";

        var args = BBDownTAria2c.BuildDownloadArguments(url, path, "", international: false, size: 4096);
        var file = System.Xml.Linq.XElement.Parse(BBDownTAria2c.BuildMetalink(url, path, 4096)!).Elements().Single();

        Assert.Equal(new[] { "-M", "-", "-d", Path.GetDirectoryName(path)! }, args.TakeLast(4));
        Assert.DoesNotContain(url, args);
        Assert.Equal(Path.GetFileName(path), file.Attribute("name")!.Value);
        Assert.Equal(new[] { "4096", url }, file.Elements().Select(item => item.Value));
    }

    [Fact]
    public void MissingExtraArguments_AddNothing()
    {
        Assert.Equal(BBDownTAria2c.BuildDownloadArguments("https://upos.example.test/v.m4s", "out.mp4", "", international: false),
            BBDownTAria2c.BuildDownloadArguments("https://upos.example.test/v.m4s", "out.mp4", null!, international: false));
    }
}
