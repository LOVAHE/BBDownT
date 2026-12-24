using BBDownT.Core.Fetcher;
using static BBDownT.Core.UiText;

namespace BBDownT.Core;

public static class FetcherFactory
{
    /// <summary>
    /// 根据不同场景获取不同的Info解析器
    /// </summary>
    /// <returns>IFetcher</returns>
    public static IFetcher CreateFetcher(string aidOri, bool useIntlApi) => aidOri switch
    {
        _ when aidOri.StartsWith("intl:") => useIntlApi ? new IntlBangumiInfoFetcher()
            : throw new ArgumentException(T("国际站链接请使用 -intl 解析", "Use -intl to parse international (Bstation) links")),
        _ when aidOri.StartsWith("cheese") => new CheeseInfoFetcher(),
        _ when aidOri.StartsWith("ep") => useIntlApi ? new IntlBangumiInfoFetcher() : new BangumiInfoFetcher(),
        _ when aidOri.StartsWith("mid") => new SpaceVideoFetcher(),
        _ when aidOri.StartsWith("listBizId") => new MediaListFetcher(),
        _ when aidOri.StartsWith("seriesBizId") => new SeriesListFetcher(),
        _ when aidOri.StartsWith("favId") => new FavListFetcher(),
        _ => new NormalInfoFetcher()
    };
}
