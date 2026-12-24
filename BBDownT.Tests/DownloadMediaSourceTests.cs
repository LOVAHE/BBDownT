namespace BBDownT.Tests;

public class DownloadMediaSourceTests
{
    private const string Url = "https://upos-sz-mirrorcoso1.bilivideo.com/upgcxcode/01/02/123/123-1-30080.m4s"
        + "?e=object-proof&platform=pc&mid=0&deadline=123&trid=trace-a&upsig=synthetic-secret-a"
        + "&uparams=e%2Cplatform%2Cmid&hdnts=auth-a";

    [Fact]
    public void RotatingAuthenticationAndSignedFieldOrder_KeepTheObjectHash()
    {
        var refreshed = Url.Replace("deadline=123", "deadline=456").Replace("trid=trace-a", "trid=trace-b")
            .Replace("upsig=synthetic-secret-a", "upsig=synthetic-secret-b").Replace("hdnts=auth-a", "hdnts=auth-b")
            .Replace("uparams=e%2Cplatform%2Cmid", "uparams=mid,platform,e");
        var hash = DownloadMediaSource.CreateObjectHash(Url);

        Assert.NotNull(hash);
        Assert.Matches("^[A-F0-9]{64}$", hash);
        Assert.Equal(hash, DownloadMediaSource.CreateObjectHash(refreshed));
        Assert.NotEqual(DownloadResumeState.SourceHash(Url), DownloadResumeState.SourceHash(refreshed));
    }

    [Fact]
    public void RealAddressFormat_KeepsTheObjectHashAfterANewSignature()
    {
        const string first = "http://upos-sz-mirrorcoso1.bilivideo.com/upgcxcode/38/87/123/123-1-30032.m4s?e=proof=&uipk=5&nbs=1&deadline=123"
            + "&gen=playurlv3&os=cosovbv&oi=1&trid=trace-au&mid=0&platform=pc&og=hw&upsig=secret-a"
            + "&uparams=e,uipk,nbs,deadline,gen,os,oi,trid,mid,platform,og&bvc=vod&nettype=0&bw=1000&lrs=0&V=v3.1.8"
            + "&build=0&dl=0&f=u_0_0&qn_dyeid=490b41da96a337b91c0096ebf86b2cc5&agrr=1&buvid=A&orderid=0,2";
        const string second = "http://upos-sz-mirrorcoso1.bilivideo.com/upgcxcode/38/87/123/123-1-30032.m4s?e=proof=&oi=1&nbs=1&uipk=5&mid=0"
            + "&gen=playurlv3&os=akam&og=hw&platform=pc&trid=trace-bu&deadline=456&upsig=secret-b"
            + "&uparams=e,oi,nbs,uipk,mid,gen,os,og,platform,trid,deadline&hdnts=exp=456~hmac=b&bvc=vod&nettype=0&bw=1000&lrs=0&V=v3.1.8.0"
            + "&f=u_0_0&agrr=1&buvid=B&build=0&dl=0&orderid=0,2";

        Assert.NotNull(DownloadMediaSource.CreateObjectHash(first));
        Assert.Equal(DownloadMediaSource.CreateObjectHash(first), DownloadMediaSource.CreateObjectHash(second));
    }

    [Fact]
    public void QueryOrderAndFragment_DoNotChangeTheObjectHash()
    {
        var split = Url.Split('?');
        var shuffled = split[0] + "?" + string.Join("&", split[1].Split('&').Reverse()) + "#fragment";

        Assert.Equal(DownloadMediaSource.CreateObjectHash(Url), DownloadMediaSource.CreateObjectHash(shuffled));
    }

    [Theory]
    [InlineData("upos-sz-mirrorcoso1.bilivideo.com", "upos-hz-mirrorakam.akamaized.net")]
    [InlineData("https://", "http://")]
    [InlineData("123-1-30080.m4s", "123-1-30064.m4s")]
    [InlineData("/01/", "/%30%31/")]
    [InlineData("e=object-proof", "e=other-proof")]
    [InlineData("uparams=e%2Cplatform%2Cmid", "uparams=e%2Cplatform")]
    public void OriginPathAndSemanticQueryChanges_ChangeTheObjectHash(string before, string after)
    {
        var changed = DownloadMediaSource.CreateObjectHash(Url.Replace(before, after));

        Assert.NotNull(changed);
        Assert.NotEqual(DownloadMediaSource.CreateObjectHash(Url), changed);
    }

    [Theory]
    [InlineData("oi")]
    [InlineData("os")]
    [InlineData("unknown")]
    public void AdditionalQueryValues_ArePreserved(string field)
    {
        Assert.NotEqual(DownloadMediaSource.CreateObjectHash(Url + "&" + field + "=first"),
            DownloadMediaSource.CreateObjectHash(Url + "&" + field + "=second"));
    }

    [Theory]
    [InlineData("https://", "ftp://")]
    [InlineData("https://", "https://user@")]
    [InlineData("/upgcxcode/01/", "/upgcxcode//")]
    [InlineData("/upgcxcode/01/", "/upgcxcode/../")]
    [InlineData("/upgcxcode/01/", "/upgcxcode/%2e%2e/")]
    [InlineData("/upgcxcode/01/", "/upgcxcode/01%2f02/")]
    [InlineData("/upgcxcode/01/", "/upgcxcode/%00/")]
    [InlineData("/upgcxcode/", "/other/")]
    [InlineData(".m4s?", ".html?")]
    [InlineData("platform=pc", "Platform=pc")]
    [InlineData("platform=pc", "plat%66orm=pc")]
    [InlineData("platform=pc", "platform=pc&platform=android")]
    [InlineData("platform=pc", "platform=pc&&extra=1")]
    [InlineData("platform=pc", "platform=p%ZZ")]
    [InlineData("platform=pc", "platform=p c")]
    [InlineData("trid=trace-a", "trid=")]
    [InlineData("uparams=e%2Cplatform%2Cmid", "uparams=e,platform,missing")]
    [InlineData("uparams=e%2Cplatform%2Cmid", "uparams=e,platform,platform")]
    [InlineData("uparams=e%2Cplatform%2Cmid", "uparams=e,,mid")]
    public void UnrecognizedOrAmbiguousSource_FallsBack(string before, string after)
        => Assert.Null(DownloadMediaSource.CreateObjectHash(Url.Replace(before, after)));

    [Theory]
    [InlineData("uparams")]
    [InlineData("upsig")]
    public void MissingSignatureMetadata_FallsBack(string field)
    {
        var split = Url.Split('?');
        var missing = split[0] + "?" + string.Join("&", split[1].Split('&')
            .Where(part => !part.StartsWith(field + "=", StringComparison.Ordinal)));

        Assert.Null(DownloadMediaSource.CreateObjectHash(missing));
    }

    [Fact]
    public void UnsignedHexQnDyeid_IsRecognizedAsRotatingTrace()
    {
        var first = Url + "&qn_dyeid=" + new string('a', 32);
        var second = Url + "&qn_dyeid=" + new string('b', 32);

        Assert.Equal(DownloadMediaSource.CreateObjectHash(first), DownloadMediaSource.CreateObjectHash(second));
        Assert.Equal(DownloadMediaSource.CreateObjectHash(Url), DownloadMediaSource.CreateObjectHash(first));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("gggggggggggggggggggggggggggggggg")]
    public void UnexpectedUnsignedQnDyeid_RemainsPartOfTheObjectHash(string value)
        => Assert.NotEqual(DownloadMediaSource.CreateObjectHash(Url), DownloadMediaSource.CreateObjectHash(Url + "&qn_dyeid=" + value));

    [Fact]
    public void SignedQnDyeid_RemainsPartOfTheObjectHash()
    {
        var signed = Url.Replace("uparams=e%2Cplatform%2Cmid", "uparams=e,platform,mid,qn_dyeid");

        Assert.NotEqual(DownloadMediaSource.CreateObjectHash(signed + "&qn_dyeid=" + new string('a', 32)),
            DownloadMediaSource.CreateObjectHash(signed + "&qn_dyeid=" + new string('b', 32)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VerifiedStorageRoutesAndUnsignedDeviceIdentifiers_KeepTheTargetObject(bool customHost)
    {
        var original = Url + "&os=cosovbv&buvid=first-device";
        if (customHost) original = original.Replace("upos-sz-mirrorcoso1.bilivideo.com", "media.example.test");
        var next = original.Replace("os=cosovbv", "os=akam").Replace("buvid=first-device", "buvid=second-device");

        var hash = DownloadMediaSource.CreateObjectHash(original);
        Assert.NotNull(hash);
        Assert.Equal(hash, DownloadMediaSource.CreateObjectHash(next));
        Assert.NotEqual(hash, DownloadMediaSource.CreateObjectHash(next.Replace("os=akam", "os=unverified-storage")));
    }

    [Fact]
    public void DeviceIdentifiersDeclaredInSignedScope_RemainScoped()
    {
        var url = Url.Replace("uparams=e%2Cplatform%2Cmid", "uparams=e,platform,mid,buvid") + "&buvid=first-device";
        Assert.NotEqual(DownloadMediaSource.CreateObjectHash(url),
            DownloadMediaSource.CreateObjectHash(url.Replace("buvid=first-device", "buvid=second-device")));
    }
}
