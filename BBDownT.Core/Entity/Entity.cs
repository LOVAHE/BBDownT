using BBDownT.Core.Util;

namespace BBDownT.Core.Entity;

public static class Entity
{
    public class Page(int index, string aid, string cid, string epid, string title, int dur, long pubTime,
        string? cover = null, string? desc = null, string? ownerName = null, string? ownerMid = null)
    {
        public int index = index;
        public string aid = aid;
        public string cid = cid;
        public string epid = epid;
        public string title = title;
        public int dur = dur;
        public long pubTime = pubTime;
        public string? cover = cover;
        public string? desc = desc;
        public string? ownerName = ownerName;
        public string? ownerMid = ownerMid;
        public string bvid => string.IsNullOrEmpty(aid) ? "" : BilibiliBvConverter.Encode(long.Parse(aid));
        internal string DownloadId => string.IsNullOrEmpty(aid) ? $"intl_{epid}" : aid;
        public List<ViewPoint> points = new();

        public Page(int index, Page page) : this(index, page.aid, page.cid, page.epid, page.title, page.dur, page.pubTime,
            page.cover, page.desc, page.ownerName, page.ownerMid)
        {
            points = new(page.points);
        }

        public override bool Equals(object? obj)
            => obj is Page page && (aid, cid, epid) == (page.aid, page.cid, page.epid);

        public override int GetHashCode() => HashCode.Combine(aid, cid, epid);
    }

    public class ViewPoint
    {
        public required string title;
        public required int start;
        public required int end;
    }

    public class Video
    {
        public required string id;
        public required string dfn;
        public required string baseUrl;
        public string? res;
        public string? fps;
        public required string codecs;
        public long bandwith;
        public int dur;
        public double size;
        public bool unwatermarked;
        public IReadOnlyList<string> urls = [];

        public override bool Equals(object? obj)
            => obj is Video video && (id, dfn, res, fps, codecs, bandwith, dur)
                == (video.id, video.dfn, video.res, video.fps, video.codecs, video.bandwith, video.dur);

        public override int GetHashCode() => HashCode.Combine(id, dfn, res, fps, codecs, bandwith, dur);
    }

    public class Audio
    {
        public required string id;
        public required string dfn;
        public required string baseUrl;
        public required string codecs;
        public required long bandwith;
        public required int dur;
        public IReadOnlyList<string> urls = [];
        
        // E-AC-3 => EAC3
        public string shortCodecs => codecs.ToUpper().Replace("-", string.Empty);

        public override bool Equals(object? obj)
            => obj is Audio audio && (id, dfn, codecs, bandwith, dur)
                == (audio.id, audio.dfn, audio.codecs, audio.bandwith, audio.dur);

        public override int GetHashCode() => HashCode.Combine(id, dfn, codecs, bandwith, dur);
    }

    public class Subtitle
    {
        public required string lan;
        public required string url;
        public required string path;
        public string? id;
        public string? lanDoc;
        public int? type;
        public int? aiType;

        // Alternative encodings of one logical subtitle track. This is local
        // selection metadata, not part of the public subtitle JSON contract.
        internal string? FormatVariantGroup { get; set; }

        public bool IsAi => type.HasValue ? type == 1 : lan.StartsWith("ai-", StringComparison.OrdinalIgnoreCase);
    }

    public class Clip
    {
        public required int index;
        public required long from;
        public required long to;
    }

    public class AudioMaterial(string title, string personName, string path)
    {
        public string title = title;
        public string personName = personName;
        public string path = path;

        public AudioMaterial(AudioMaterialInfo info) : this(info.title, info.personName, info.path)
        {
        }
    }

    public class AudioMaterialInfo
    {
        public required string title;
        public required string personName;
        public required string path;
        public required List<Audio> audio;
    }
}
