using System.Globalization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed record VideoParseResult(
    string VideoKind,
    string CleanTitle,
    int? Season,
    int? Episode,
    int? EndEpisode,
    int? Year,
    string? EpisodeHint,
    bool ShouldLookupOnline);

/// <summary>
/// Cross-platform classifier and smart title/filename normalizer that distinguishes videos (movies, TV episodes,
/// streaming sites, local video players) from music and extracts clean searchable titles, season/episode numbers,
/// and release years.
/// </summary>
public static partial class VideoDetector
{
    private static readonly HashSet<string> MusicApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Spotify", "Apple Music", "YouTube Music", "Tidal", "Deezer", "SoundCloud",
        "foobar2000", "MusicBee", "AIMP", "Winamp", "Internet Radio", "Sonos", "Qobuz",
    };

    private static readonly HashSet<string> VideoApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "VLC", "mpv", "MPC-HC", "MPC-BE", "PotPlayer", "KMPlayer", "GOM", "Stremio",
        "Plex", "Jellyfin", "Emby", "Kodi", "Netflix", "Disney+", "Prime Video",
        "HBO", "Max", "Apple TV", "Crunchyroll", "Movies & TV", "Infuse", "IINA",
    };

    private static readonly HashSet<string> BrowserApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Chrome", "Edge", "Firefox", "Zen", "Brave", "Opera", "Vivaldi", "YouTube", "Media Player",
    };

    private static readonly HashSet<string> UpperAcronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "FBI", "CIA", "CSI", "NCIS", "SWAT", "SHIELD", "II", "III", "IV", "VI", "VII", "VIII", "IX",
        "USA", "UK", "NYC", "LA", "TV", "HBO", "DC", "UFC", "WWE", "F1", "GTA", "AI", "VR", "3D",
    };

    private static readonly HashSet<string> MinorWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "as", "at", "but", "by", "for", "from", "in", "into", "nor", "of", "on", "or", "the", "to", "with",
    };

    /// <summary>Returns "video" or "music" for a media reading.</summary>
    public static string Classify(
        string app,
        string? sourceId,
        string title,
        string artist,
        string album,
        long durMs,
        string? playbackTypeHint,
        bool notMusic = false,
        string? subtitle = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return "music";
        var combined = string.IsNullOrWhiteSpace(subtitle) ? title : $"{title} {subtitle}";
        var hasVideoExt = VideoExtRx().IsMatch(title);
        var hasAudioExt = AudioExtRx().IsMatch(title);
        var hasEpisode = HasEpisodeToken(combined);
        var hasReleaseTags = ReleaseTagRx().IsMatch(combined);
        var hasSiteSuffix = StreamingSiteSuffixRx().IsMatch(combined);

        // 1. Explicit music apps stay music unless it is literally a video episode file.
        if (MusicApps.Contains(app) || IsMusicSourceId(sourceId))
            return (hasVideoExt && hasEpisode) ? "video" : "music";

        // 2. Dedicated video apps (except when VLC/mpv plays a local audio file).
        if (VideoApps.Contains(app) || IsVideoSourceId(sourceId) || notMusic)
            return (hasAudioExt && !hasVideoExt && !hasEpisode) ? "music" : "video";

        // 3. Strong title/filename video signals (covers browsers & generic Media Player).
        if (hasVideoExt || hasEpisode || hasReleaseTags || hasSiteSuffix)
            return "video";

        // 4. YouTube / browser music guard: keep music videos, Topic channels and lyric videos as music.
        var isMusicOnWeb = MusicArtistRx().IsMatch(artist ?? "")
            || MusicTitleRx().IsMatch(title);
        if (isMusicOnWeb && durMs is > 0 and < 10 * 60_000)
            return "music";

        // 5. OS-reported playback type (Windows GSMTC).
        if (string.Equals(playbackTypeHint, "video", StringComparison.OrdinalIgnoreCase))
            return isMusicOnWeb && durMs is > 0 and < 8 * 60_000 ? "music" : "video";

        // 6. Browser / Media Player long-form heuristic.
        if (BrowserApps.Contains(app) && durMs >= 12 * 60_000 && string.IsNullOrWhiteSpace(album))
            return "video";

        return "music";
    }

    private static bool IsMusicSourceId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var l = id.ToLowerInvariant();
        return l.Contains("spotify") || l.Contains("applemusic") || l.Contains("youtubemusic")
            || l.Contains("tidal") || l.Contains("deezer") || l.Contains("soundcloud")
            || l.Contains("foobar2000") || l.Contains("musicbee");
    }

    private static bool IsVideoSourceId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        var l = id.ToLowerInvariant();
        return l.Contains("zunevideo") || l.Contains("video.ui") || l.Contains("mpv")
            || l.Contains("mpc-hc") || l.Contains("mpc-be") || l.Contains("potplayer")
            || l.Contains("stremio") || l.Contains("jellyfin") || l.Contains("plex")
            || l.Contains("netflix") || l.Contains("disney") || l.Contains("primevideo")
            || l.Contains("amazonvideo") || l.Contains("crunchyroll") || l.Contains("infuse")
            || l.Contains("iina") || l.Contains("kmplayer") || l.Contains("gomplayer")
            || Regex.IsMatch(l, "(?<![a-z0-9])vlc");
    }

    private static bool HasEpisodeToken(string text) =>
        SeasonEpRx().IsMatch(text)
        || AltEpRx().IsMatch(text)
        || LongSeasonEpRx().IsMatch(text)
        || ArabicEpRx().IsMatch(text)
        || StandaloneEpRx().IsMatch(text);

    /// <summary>Parses and cleans a messy video title/filename into a searchable title, season/episode, and year.</summary>
    public static VideoParseResult Normalize(string rawTitle, string? rawArtist = null, string? rawAlbum = null, string? app = null)
    {
        var original = (rawTitle ?? "").Trim();
        if (original.Length == 0)
            return new("video", "", null, null, null, null, null, false);

        var work = StripPath(original);
        work = VideoExtRx().Replace(work, "");
        work = AudioExtRx().Replace(work, "");
        work = PlayerSuffixRx().Replace(work, "");
        work = StreamingSiteSuffixRx().Replace(work, "");
        work = YouTubeSuffixRx().Replace(work, "");

        // Preserve parenthesized year before removing other leading/trailing bracket clutter.
        int? year = null;
        int? season = null;
        int? episode = null;
        int? endEpisode = null;
        string? episodeHint = null;
        var cutIndex = work.Length;

        // Strip leading release group tags like [SubsPlease], [Erai-raws], [YTS.MX].
        work = LeadingBracketRx().Replace(work, "").Trim();

        // Check if title itself is just "S1:E3 Episode Name" while Artist or Album holds the show name.
        var leadingEpMatch = LeadingEpisodeOnlyRx().Match(work);
        var altShow = PickShowFromMetadata(rawArtist, rawAlbum, app);
        if (leadingEpMatch.Success && !string.IsNullOrWhiteSpace(altShow))
        {
            if (int.TryParse(leadingEpMatch.Groups["s"].Value, out var ls) && ls is >= 0 and <= 99) season = ls;
            if (int.TryParse(leadingEpMatch.Groups["e"].Value, out var le) && le is >= 0 and <= 2000) episode = le;
            episodeHint = CleanFragment(leadingEpMatch.Groups["rest"].Value);
            work = altShow;
        }

        // Detect season & episode tokens in title.
        if (season is null && episode is null)
        {
            var epMatch = TryMatchEpisode(work, out var s, out var e, out var ee);
            if (epMatch is not null)
            {
                season = s;
                episode = e;
                endEpisode = ee;
                cutIndex = Math.Min(cutIndex, epMatch.Index);

                var after = work[(epMatch.Index + epMatch.Length)..];
                var tagInAfter = CutTokenRx().Match(after);
                var hintRaw = tagInAfter.Success ? after[..tagInAfter.Index] : after;
                hintRaw = BracketJunkRx().Replace(hintRaw, " ");
                var cleanedHint = CleanFragment(hintRaw);
                if (cleanedHint.Length >= 2 && !OnlyJunkHint(cleanedHint))
                    episodeHint = cleanedHint;
            }
        }

        // Check artist/album fallback for episode token when title lacks one.
        if (season is null && episode is null && (!string.IsNullOrWhiteSpace(rawArtist) || !string.IsNullOrWhiteSpace(rawAlbum)))
        {
            var meta = $"{rawArtist} {rawAlbum}";
            var metaEp = TryMatchEpisode(meta, out var ms, out var me, out var mee);
            if (metaEp is not null)
            {
                season = ms;
                episode = me;
                endEpisode = mee;
            }
        }

        // Look for release year (bracketed anywhere after title start, or bare before release tags / end).
        var bracketYear = BracketYearRx().Match(work);
        if (bracketYear.Success && bracketYear.Index > 0)
        {
            if (int.TryParse(bracketYear.Groups["y"].Value, out var by) && IsValidYear(by))
            {
                year = by;
                cutIndex = Math.Min(cutIndex, bracketYear.Index);
            }
        }
        else
        {
            var bareYear = BareYearRx().Match(work);
            while (bareYear.Success)
            {
                if (bareYear.Index > 1 && int.TryParse(bareYear.Groups["y"].Value, out var by) && IsValidYear(by))
                {
                    var beforeYear = work[..bareYear.Index].Trim(' ', '.', '_', '-', '(');
                    var afterYear = work[(bareYear.Index + bareYear.Length)..];
                    if (beforeYear.Length >= 2 && (afterYear.Trim().Length == 0 || ReleaseTagRx().IsMatch(afterYear) || bareYear.Index < cutIndex))
                    {
                        year = by;
                        cutIndex = Math.Min(cutIndex, bareYear.Index);
                        break;
                    }
                }
                bareYear = bareYear.NextMatch();
            }
        }

        // Truncate at first release/quality/encoding token (1080p, BluRay, WEB-DL, x264, etc.).
        var tagMatch = CutTokenRx().Match(work);
        if (tagMatch.Success && tagMatch.Index > 1)
            cutIndex = Math.Min(cutIndex, tagMatch.Index);

        var titlePart = cutIndex < work.Length ? work[..cutIndex] : work;
        titlePart = BracketJunkRx().Replace(titlePart, " ");
        titlePart = CleanSeparators(titlePart);

        // If cleaning wiped the title, fall back to artist/album or stripped raw title.
        if (titlePart.Length < 2 && !string.IsNullOrWhiteSpace(altShow))
            titlePart = CleanSeparators(altShow);
        if (titlePart.Length == 0)
            titlePart = CleanSeparators(StripPath(original));

        titlePart = SmartTitleCase(titlePart);

        var kind = (season is not null || episode is not null) ? "episode"
            : (year is not null || ReleaseTagRx().IsMatch(original) || VideoExtRx().IsMatch(original)) ? "movie"
            : "video";

        var shouldLookup = titlePart.Length >= 2 && titlePart.Length <= 120;
        return new(kind, titlePart, season, episode, endEpisode, year, episodeHint, shouldLookup);
    }

    private static string? PickShowFromMetadata(string? artist, string? album, string? app)
    {
        foreach (var candidate in new[] { album, artist })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            var trimmed = candidate.Trim();
            if (string.Equals(trimmed, app, StringComparison.OrdinalIgnoreCase)) continue;
            if (trimmed.Contains(" - Topic", StringComparison.OrdinalIgnoreCase)) continue;
            if (trimmed.Length >= 2) return trimmed;
        }
        return null;
    }

    private static Match? TryMatchEpisode(string text, out int? season, out int? episode, out int? endEpisode)
    {
        season = null; episode = null; endEpisode = null;

        var m = SeasonEpRx().Match(text);
        if (m.Success)
        {
            season = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
            episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture);
            if (m.Groups["ee"].Success && int.TryParse(m.Groups["ee"].Value, out var ee) && ee > episode)
                endEpisode = ee;
            return m;
        }

        m = AltEpRx().Match(text);
        if (m.Success)
        {
            season = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
            episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture);
            return m;
        }

        m = LongSeasonEpRx().Match(text);
        if (m.Success)
        {
            season = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
            episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture);
            return m;
        }

        m = ArabicEpRx().Match(text);
        if (m.Success)
        {
            if (m.Groups["s"].Success) season = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
            if (m.Groups["e"].Success) episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture);
            return m;
        }

        m = StandaloneSeasonRx().Match(text);
        if (m.Success)
        {
            season = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
            return m;
        }

        m = StandaloneEpRx().Match(text);
        if (m.Success)
        {
            season = 1;
            episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture);
            return m;
        }

        return null;
    }

    private static string StripPath(string s)
    {
        var idx = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
        return idx >= 0 && idx < s.Length - 1 ? s[(idx + 1)..] : s;
    }

    private static string CleanSeparators(string s)
    {
        var result = s.Replace('_', ' ');

        // Convert dots to spaces when dot-separated filename style is used, preserving abbreviations like Mr. or S.W.A.T.
        var dotCount = result.Count(c => c == '.');
        var spaceCount = result.Count(c => c == ' ');
        if (dotCount >= 2 || (dotCount >= 1 && spaceCount == 0))
        {
            result = result.Replace('.', ' ');
            // Restore common abbreviations
            result = Regex.Replace(result, @"\b(Mr|Mrs|Ms|Dr|St)\s+(?=[A-Z])", "$1. ", RegexOptions.IgnoreCase);
        }

        // Normalize surrounding dashes, pipes, colons, bullets and whitespace.
        result = Regex.Replace(result, @"\s+", " ").Trim();
        result = result.Trim(' ', '-', '–', '—', '|', ':', ';', ',', '.', '·', '(', ')', '[', ']');
        return result;
    }

    private static string CleanFragment(string s)
    {
        var result = CleanSeparators(s);
        if (result.Length > 80) result = result[..80].Trim();
        return result;
    }

    private static bool OnlyJunkHint(string s) =>
        ReleaseTagRx().IsMatch(s) || Regex.IsMatch(s, @"^\d+$|^proper$|^repack$|^internal$|^uncut$|^extended$|^remastered$", RegexOptions.IgnoreCase);

    private static bool IsValidYear(int y) => y >= 1900 && y <= DateTime.UtcNow.Year + 2;

    private static string SmartTitleCase(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return s;
        // Preserve mixed case titles that already have proper capitalization.
        var hasLower = s.Any(char.IsLower);
        var hasUpper = s.Any(char.IsUpper);
        if (hasLower && hasUpper) return s;

        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (UpperAcronyms.Contains(w.TrimEnd('.')))
            {
                words[i] = w.ToUpperInvariant();
                continue;
            }
            if (i > 0 && MinorWords.Contains(w))
            {
                words[i] = w.ToLowerInvariant();
                continue;
            }
            words[i] = char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..].ToLowerInvariant() : "");
        }
        return string.Join(' ', words);
    }

    [GeneratedRegex(@"\.(mkv|mp4|avi|mov|webm|m4v|ts|wmv|flv|mpg|mpeg)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex VideoExtRx();

    [GeneratedRegex(@"\.(mp3|flac|wav|ogg|opus|aac|m4a|wma|alac)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AudioExtRx();

    [GeneratedRegex(@"(?:^|[\s._\-\(\[])S(?<s>\d{1,2})[\s._\-]*E(?<e>\d{1,3})(?:[\s\-]*E(?<ee>\d{1,3}))?(?=$|[\s._\-\)\]:,])", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonEpRx();

    [GeneratedRegex(@"(?:^|[\s._\-])(?<s>\d{1,2})x(?<e>\d{2,3})(?=$|[\s._\-\)\]:,])", RegexOptions.IgnoreCase)]
    private static partial Regex AltEpRx();

    [GeneratedRegex(@"\b(?:Season|Staffel|Saison|Temporada)\s*(?<s>\d{1,2})\s*[\-,:·\s]+\s*(?:Episode|Ep\.?|Folge|Cap\.?)\s*(?<e>\d{1,3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex LongSeasonEpRx();

    [GeneratedRegex(@"(?:الموسم\s*(?<s>\d{1,2}).*?)?(?:الحلقة\s*(?<e>\d{1,3}))", RegexOptions.IgnoreCase)]
    private static partial Regex ArabicEpRx();

    [GeneratedRegex(@"(?:^|[\s._\-])(?:Season)\s*(?<s>\d{1,2})(?=$|[\s._\-\)\]:,])", RegexOptions.IgnoreCase)]
    private static partial Regex StandaloneSeasonRx();

    [GeneratedRegex(@"(?:^|[\s._\-])(?:Ep(?:isode)?\.?\s*)(?<e>\d{1,3})(?=$|[\s._\-\)\]:,])", RegexOptions.IgnoreCase)]
    private static partial Regex StandaloneEpRx();

    [GeneratedRegex(@"^\s*(?:S(?<s>\d{1,2})\s*[:.\-]?\s*E(?<e>\d{1,3})|Season\s*(?<s>\d{1,2})\s*Episode\s*(?<e>\d{1,3}))[\s:.\-–—]*(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingEpisodeOnlyRx();

    [GeneratedRegex(@"\b(2160p|1080p|720p|480p|360p|4K|UHD|Blu[\s.\-]?Ray|BDRip|BRRip|WEB[\s.\-]?DL|WEBRip|HDRip|DVDRip|HDTV|REMUX|x264|x265|H\.?264|H\.?265|HEVC|AV1|10bit|8bit|HDR10\+?|HDR|Dolby[\s.\-]?Vision|DV|Atmos|TrueHD|DTS[\s.\-]?HD|DDP?5\.?1|DD5\.?1|AAC2?\.?0|AAC|FLAC|AC3|Dual[\s.\-]?Audio|Multi[\s.\-]?Sub|PROPER|REPACK|EXTENDED|UNRATED|DIRECTORS\.?CUT|YIFY|YTS|RARBG|SubsPlease|Erai-raws)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseTagRx();

    [GeneratedRegex(@"(?:^|[\s._\-\(\[])(2160p|1080p|720p|480p|4K|UHD|Blu[\s.\-]?Ray|BDRip|BRRip|WEB[\s.\-]?DL|WEBRip|HDRip|DVDRip|HDTV|REMUX|x264|x265|H\.?264|H\.?265|HEVC|AV1|10bit|HDR10\+?|Dolby[\s.\-]?Vision|Atmos|TrueHD|DDP?5\.?1|DD5\.?1|AAC|AC3|Dual[\s.\-]?Audio|PROPER|REPACK|EXTENDED|UNRATED|YIFY|YTS|RARBG)(?=$|[\s._\-\)\]])", RegexOptions.IgnoreCase)]
    private static partial Regex CutTokenRx();

    [GeneratedRegex(@"[\(\[](?<y>19\d\d|20\d\d)[\)\]]")]
    private static partial Regex BracketYearRx();

    [GeneratedRegex(@"(?:^|[\s._\-])(?<y>19\d\d|20\d\d)(?=$|[\s._\-\)\]])")]
    private static partial Regex BareYearRx();

    [GeneratedRegex(@"^\s*(?:\[[^\]]{2,30}\]\s*)+")]
    private static partial Regex LeadingBracketRx();

    [GeneratedRegex(@"\[[^\]]*\]|\((?:dual audio|multi[- ]?sub|10bit|hevc|x26[45]|1080p|720p|2160p|4k|web[- ]?dl|bluray|yts[^)]*|yify|extended|unrated|remastered)[^)]*\)?", RegexOptions.IgnoreCase)]
    private static partial Regex BracketJunkRx();

    [GeneratedRegex(@"\s*[-–—|]\s*(?:VLC media player|MPC-HC|MPC-BE|PotPlayer|Media Player|Movies & TV|mpv|KMPlayer|GOM Player)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PlayerSuffixRx();

    [GeneratedRegex(@"\s*[-–—|]\s*(?:Netflix|Disney\+|Prime Video|Amazon Prime|HBO Max|Max|Apple TV\+?|Crunchyroll|Plex|Jellyfin|Emby|Stremio|Shahid|Watch\s*It|Hulu|Paramount\+?|Peacock)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex StreamingSiteSuffixRx();

    [GeneratedRegex(@"\s*[-–—|]\s*YouTube\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeSuffixRx();

    [GeneratedRegex(@"(-\s*Topic$|VEVO$)", RegexOptions.IgnoreCase)]
    private static partial Regex MusicArtistRx();

    [GeneratedRegex(@"\b(official\s+(?:music\s+)?video|official\s+audio|lyric(?:s|\s+video)|visualizer|audio\s+only)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MusicTitleRx();
}
