using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed record StockQuote(
    string Code, string Name, double Price, double PrevClose,
    double Change, double ChangePct, string Market, string Time, string? EnglishName = null,
    string? NativeName = null, string? Currency = null);

/// <summary>Live quotes for the Stocks widget. Yahoo Finance is the source for the codes it covers
/// (US, KR, TW, HK); Tencent's qt.gtimg.cn answers the A-share markets and any code Yahoo fails for,
/// for the watchlist in Config.Stocks. Quotes are fetched on demand and cached for ~15 s;
/// a failed fetch serves the last good answer with a flag.</summary>
public sealed partial class StockService(ConfigStore config, ILogger<StockService> log)
{
    private const int TimeoutMs = 6000;

    static StockService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private readonly Lock _gate = new();
    private readonly HttpClient _http = Http;
    private Dictionary<string, StockQuote> _cache = [];
    private long _lastAttempt;
    private long _updatedAt;
    private string? _error;
    private string _symbolsKey = "";

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromMilliseconds(TimeoutMs), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        return client;
    }

    internal StockService(ConfigStore config, ILogger<StockService> log, HttpClient http) : this(config, log)
        => _http = http;

    [GeneratedRegex(@"v_(\w+)=""([^""]*)""")]
    private static partial Regex LineRe();

    [GeneratedRegex(@"\A(?:(?:sh|sz|bj)[0-9]{6}|hk[0-9]{5}|kr[0-9]{6}|tw[0-9]{4,6}[a-z]?|us[a-z][a-z0-9]{0,7})\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    private static bool IsTaiwan(string code) => code.StartsWith("tw", StringComparison.Ordinal);

    /// <summary>Feed market code to the canonical grouping label. The vocabulary per source is closed and
    /// observed from the feeds themselves (Yahoo meta.exchangeName, Tencent's first field, TWSE's ex); an
    /// unrecognised code passes through raw rather than being silently coerced, so a new exchange forms its
    /// own visible group instead of being mislabelled. The user's code prefix routes which feed to query;
    /// it never decides the grouping — the feed's own payload does.</summary>
    private static string CanonicalMarket(string feedMarket) => feedMarket switch
    {
        // Yahoo meta.exchangeName: NMS/NYQ (US boards), KSC (Korea), TAI (TW), HKG (HK)
        "NMS" or "NYQ" or "NAS" or "NGM" or "NGS" => "US",
        "KSC" or "KOS" => "KR",
        "TAI" or "TWO" => "TW",
        "HKG" => "HK",
        // Tencent's first field: 1/51/62 (SH/SZ/BJ), 100 HK, 200 US, 352 KR
        "1" or "51" or "62" => "A",
        "100" => "HK",
        "200" => "US",
        "352" => "KR",
        // TWSE item ex: tse (TWSE) / otc (TPEx)
        "tse" or "otc" => "TW",
        _ => feedMarket,
    };

    internal static string? NormalizeCode(string? code)
    {
        var value = code?.Trim().ToLowerInvariant();
        return value is not null && CodePattern().IsMatch(value) ? value : null;
    }

    /// <summary>
    /// The Yahoo Finance symbol of a watchlist code (US: plain ticker, KR: <c>.KS</c>, TW: <c>.TW</c>, HK: <c>.HK</c>),
    /// or null when Yahoo has no page for it (the A-share markets).
    /// </summary>
    internal static string? YahooSymbol(string? code)
    {
        var n = NormalizeCode(code);
        return n is null ? null : n[..2] switch
        {
            "us" => n[2..].ToUpperInvariant(),
            "kr" => n[2..] + ".KS",
            "tw" => n[2..] + ".TW",
            "hk" => n[2..] + ".HK",
            _ => null,
        };
    }

    /// <summary>Opens a watchlist symbol's Yahoo Finance page on this computer; an error message, or null.</summary>
    public string? Open(string? code)
    {
        var n = NormalizeCode(code);
        if (n is null || !config.Get().Stocks.Contains(n, StringComparer.Ordinal)) return "That symbol is not in the watchlist";
        var symbol = YahooSymbol(n);
        if (symbol is null) return "Yahoo has no page for this symbol";
        try { FeedMonitor.OpenInBrowser(new Uri("https://finance.yahoo.com/quote/" + Uri.EscapeDataString(symbol) + "/")); }
        catch (Exception ex) { log.LogWarning("stocks: could not open the quote page: {Msg}", ex.Message); return "Could not open it on the computer"; }
        log.LogInformation("stock quote opened from the phone: {Symbol}", symbol);
        return null;
    }

    /// <summary>Quotes for the watchlist saved on the agent.</summary>
    public (List<StockQuote> Quotes, long Updated, string? Error) Snapshot()
    {
        var list = config.Get().Stocks.ToArray();
        if (list.Length == 0) return ([], 0, null);

        var key = string.Join(",", list);
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (key != _symbolsKey || now - _lastAttempt > 15_000)
            {
                foreach (var stale in _cache.Keys.Except(list).ToList()) _cache.Remove(stale);
                Fetch(list, now);
                _symbolsKey = key;
                _lastAttempt = now;
            }
            var quotes = list.Select(c => _cache.TryGetValue(c, out var q) ? q : null).Where(q => q is not null).Cast<StockQuote>().ToList();
            return (quotes, _updatedAt, _error);
        }
    }

    private void Fetch(string[] symbols, long now)
    {
        var next = new Dictionary<string, StockQuote>();
        // The stock source is a setting (stockSource): "auto" and "yahoo" lead with Yahoo for the codes it covers
        // (US, KR, TW, HK) and keep Tencent/TWSE for the A-share markets; "tencent" keeps the legacy split.
        // A code whose first source fails falls back to the other one.
        var source = config.Get().StockSource;
        var yahoo = source == "tencent" ? [] : symbols.Where(s => YahooSymbol(s) is not null).ToArray();
        var tencent = source == "tencent" ? symbols.Where(s => !IsTaiwan(s)).ToArray()
            : symbols.Where(s => !IsTaiwan(s) && YahooSymbol(s) is null).ToArray();
        var got = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in FetchYahoo(yahoo)) { next[q.Code] = q; got.Add(q.Code); }
        var missed = yahoo.Where(c => !got.Contains(c)).ToArray();
        if (missed.Any(c => !IsTaiwan(c)))
        {
            // one batched Tencent request for every covered code Yahoo failed, not one per code
            foreach (var q in FetchTencentBatch(missed.Where(c => !IsTaiwan(c)).ToArray())) next[q.Code] = q;
        }
        foreach (var c in missed.Where(IsTaiwan))
        {
            var q = FetchTaiwan(c);
            if (q is not null) next[q.Code] = q;
        }
        if (source == "tencent")
            foreach (var tw in symbols.Where(IsTaiwan))
            {
                var q = FetchTaiwan(tw);
                if (q is not null) next[q.Code] = q;
            }
        // the name in the system language's script comes from the feed that speaks it: Tencent answers
        // Chinese for the US/A-share/HK codes it covers; whatever no feed answers in the panel's language
        // falls back to English in the widget — a rule, not a name table, so unseen symbols are covered too
        foreach (var (code, name) in FetchTencentNames(next.Keys.ToArray()))
            if (next.TryGetValue(code, out var named)) next[code] = named with { NativeName = name };
        try
        {
            if (tencent.Length > 0)
            {
                var url = "https://qt.gtimg.cn/q=" + string.Join(",", tencent.Select(Sanitize));
                var bytes = _http.GetByteArrayAsync(url).ConfigureAwait(false).GetAwaiter().GetResult();
                // qt.gtimg.cn answers in GB18030 (some HK names use chars outside GB2312)
                var text = Encoding.GetEncoding("GB18030").GetString(bytes);
                foreach (Match m in LineRe().Matches(text))
                {
                    var q = Parse(m.Groups[1].Value, m.Groups[2].Value.Split('~'));
                    if (q is not null && tencent.Contains(q.Code, StringComparer.Ordinal)) next[q.Code] = q;
                }
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "stock fetch failed");
        }
        if (next.Count == 0)
        {
            _error = "no quotes";
            return;
        }
        foreach (var (code, q) in next) _cache[code] = q;
        if (next.Count == symbols.Length)
        {
            _updatedAt = now;
            _error = null;
        }
        else _error = "incomplete quotes";
    }

    /// <summary>Yahoo Finance quotes for the codes Yahoo covers, all at once; a code Yahoo fails for returns nothing
    /// and the caller falls back to the old source for it.</summary>
    private List<StockQuote> FetchYahoo(IReadOnlyList<string> codes)
    {
        if (codes.Count == 0) return [];
        var pending = codes.Select(async c =>
        {
            try { return await FetchYahooOneAsync(c).ConfigureAwait(false); }
            catch (Exception ex) { log.LogDebug("yahoo quote fetch failed: {Msg}", ex.Message); return null; }
        }).ToList();
        var quotes = new List<StockQuote>();
        foreach (var p in pending)
        {
            var q = p.GetAwaiter().GetResult();
            if (q is not null) quotes.Add(q);
        }
        return quotes;
    }

    private async Task<StockQuote?> FetchYahooOneAsync(string code)
    {
        var symbol = YahooSymbol(code);
        if (symbol is null) return null;
        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?range=1d&interval=1d";
        var json = await _http.GetStringAsync(url).ConfigureAwait(false);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var results = doc.RootElement.GetProperty("chart").GetProperty("result");
        if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0) return null;
        var meta = results[0].GetProperty("meta");
        var price = ParseJsonD(meta, "regularMarketPrice");
        if (price <= 0) return null;
        var prev = ParseJsonD(meta, "chartPreviousClose");
        if (prev <= 0) prev = ParseJsonD(meta, "previousClose");
        var name = meta.TryGetProperty("shortName", out var sn) && sn.ValueKind == JsonValueKind.String ? sn.GetString() : code;
        if (string.IsNullOrWhiteSpace(name)) name = code;
        var currency = meta.TryGetProperty("currency", out var cur) && cur.ValueKind == JsonValueKind.String ? cur.GetString() : null;
        var pct = ParseJsonD(meta, "regularMarketChangePercent");
        if (pct == 0 && prev > 0) pct = (price - prev) / prev * 100;
        // the market comes from the feed's own exchange field, not from the user's code prefix
        var feedMarket = meta.TryGetProperty("exchangeName", out var ex) && ex.ValueKind == JsonValueKind.String ? ex.GetString() ?? "" : "";
        if (feedMarket.Length == 0 && meta.TryGetProperty("fullExchangeName", out var fx) && fx.ValueKind == JsonValueKind.String)
            feedMarket = fx.GetString() ?? "";
        var market = CanonicalMarket(feedMarket);
        return new StockQuote(code, name, price, prev, price - prev, pct, market, "", Currency: currency);
    }

    /// <summary>Tencent's own name field for the codes it answers (Chinese for US/A-share/HK, English for KR):
    /// the companion the widget picks from by script, for any symbol the feed covers — no name table.</summary>
    private Dictionary<string, string> FetchTencentNames(string[] codes)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (codes.Length == 0) return names;
        try
        {
            var url = "https://qt.gtimg.cn/q=" + string.Join(",", codes.Select(Sanitize));
            var bytes = _http.GetByteArrayAsync(url).ConfigureAwait(false).GetAwaiter().GetResult();
            var text = Encoding.GetEncoding("GB18030").GetString(bytes);
            foreach (Match m in LineRe().Matches(text))
            {
                var code = NormalizeCode(m.Groups[1].Value);
                var f = m.Groups[2].Value.Split('~');
                if (code is not null && f.Length > 1 && f[1].Trim().Length > 0) names[code] = f[1].Trim();
            }
        }
        catch (Exception ex)
        {
            log.LogDebug("stock names fetch failed: {Msg}", ex.Message);
        }
        return names;
    }

    /// <summary>One batched qt.gtimg.cn request for the codes Yahoo failed: the fallback when a source is down.</summary>
    private List<StockQuote> FetchTencentBatch(string[] codes)
    {
        var quotes = new List<StockQuote>();
        if (codes.Length == 0) return quotes;
        try
        {
            var url = "https://qt.gtimg.cn/q=" + string.Join(",", codes.Select(Sanitize));
            var bytes = _http.GetByteArrayAsync(url).ConfigureAwait(false).GetAwaiter().GetResult();
            var text = Encoding.GetEncoding("GB18030").GetString(bytes);
            foreach (Match m in LineRe().Matches(text))
            {
                var q = Parse(m.Groups[1].Value, m.Groups[2].Value.Split('~'));
                if (q is not null && codes.Contains(q.Code, StringComparer.Ordinal)) quotes.Add(q);
            }
        }
        catch (Exception ex)
        {
            log.LogDebug("tencent fallback fetch failed: {Msg}", ex.Message);
        }
        return quotes;
    }

    private StockQuote? FetchTaiwan(string code)
    {
        try
        {
            return FetchTaiwanUnsafe(code);
        }
        catch (Exception ex)
        {
            // TWSE rate-limits and blocks foreign addresses: a failure must not take the whole snapshot down
            log.LogDebug("taiwan quote fetch failed: {Msg}", ex.Message);
            return null;
        }
    }

    private StockQuote? FetchTaiwanUnsafe(string code)
    {
        var local = code[2..].ToUpperInvariant();
        var symbol = "tse_" + local + ".tw";
        var url = "https://mis.twse.com.tw/stock/api/getStockInfo.jsp?ex_ch=" + Uri.EscapeDataString(symbol);
        var bytes = _http.GetByteArrayAsync(url).ConfigureAwait(false).GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(bytes);
        if (!doc.RootElement.TryGetProperty("msgArray", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var c = item.TryGetProperty("c", out var cp) && cp.ValueKind == JsonValueKind.String ? cp.GetString() : null;
            if (!string.Equals(c, local, StringComparison.OrdinalIgnoreCase)) continue;
            var price = ParseJsonD(item, "z");
            if (price <= 0) price = ParseJsonD(item, "pz");
            if (price <= 0) return null;
            var prev = ParseJsonD(item, "y");
            if (prev <= 0) prev = price;
            var change = price - prev;
            var pct = prev > 0 ? change / prev * 100 : 0;
            var name = item.TryGetProperty("n", out var np) && np.ValueKind == JsonValueKind.String ? np.GetString()?.Trim() : null;
            var time = item.TryGetProperty("%", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() ?? "" : "";
            var date = item.TryGetProperty("d", out var dp) && dp.ValueKind == JsonValueKind.String ? dp.GetString() ?? "" : "";
            // TWSE's own exchange field says which house listed it
            var ex = item.TryGetProperty("ex", out var xp) && xp.ValueKind == JsonValueKind.String ? xp.GetString() ?? "" : "tse";
            return new StockQuote(code, string.IsNullOrWhiteSpace(name) ? code : name, price, prev, change, pct,
                CanonicalMarket(ex.Length > 0 ? ex : "tse"), string.IsNullOrEmpty(date) ? time : $"{date} {time}");
        }
        return null;
    }

    private static double ParseJsonD(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number)
            return v.TryGetDouble(out var n) && double.IsFinite(n) ? n : 0;
        if (v.ValueKind == JsonValueKind.String &&
            double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
            return d;
        return 0;
    }

    /// <summary>Intraday minute prices ("分时图") for one symbol, as [hhmm, price] pairs,
    /// plus the previous close (the 0% baseline). Served through the agent so the phone
    /// never talks to the quote feed itself.</summary>
    public Task<MinuteResult> MinutesAsync(string code)
    {
        var selected = NormalizeCode(code);
        var watchlist = config.Get().Stocks;
        if (selected is null || !watchlist.Contains(selected, StringComparer.Ordinal))
            return Task.FromResult(new MinuteResult(null, 0, "", 0, "code not in watchlist"));
        lock (_minuteGate)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var stale in _minutes.Keys.Except(watchlist).ToList()) _minutes.Remove(stale);
            foreach (var stale in _lastGood.Keys.Except(watchlist).ToList()) _lastGood.Remove(stale);
            if (_minutes.TryGetValue(selected, out var cached) && now - cached.Attempted < 30_000)
                return cached.Request;
            var fetch = FetchMinutesAsync(selected, now);
            _ = fetch.ContinueWith(t =>
            {
                if (t is { Status: TaskStatus.RanToCompletion, Result.Points: { Count: >= 2 } })
                {
                    lock (_minuteGate) _lastGood[selected] = t.Result;
                }
            }, TaskScheduler.Default);
            _minutes[selected] = (now, fetch);
            return fetch;
        }
    }

    public sealed record MinuteResult(List<object[]>? Points, double PrevClose, string Date, long Updated, string? Error);
    private readonly Lock _minuteGate = new();
    private readonly Dictionary<string, (long Attempted, Task<MinuteResult> Request)> _minutes = [];
    // the last good series per code: a failed fetch serves it flagged stale instead of blanking the tile
    private readonly Dictionary<string, MinuteResult> _lastGood = [];

    /// <summary>The trend graph follows the configured stock source the same way the quotes do: "yahoo" leads
    /// every code Yahoo covers, "tencent" leads the legacy split. A code the lead source cannot answer — Yahoo
    /// has no A-share pages, Tencent has no TW minute series and keeps only the last minute for some markets —
    /// falls back to the other source, so the graph is never emptier than the feeds allow.</summary>
    private async Task<MinuteResult> FetchMinutesAsync(string code, long now)
    {
        var lead = config.Get().StockSource == "tencent" ? "tencent" : "yahoo";
        var yahooOk = YahooSymbol(code) is not null;
        if (lead == "yahoo" && yahooOk)
        {
            var r = await TryMinutes(FetchYahooMinutesAsync(code, now));
            if (r is not null) return r;
            log.LogWarning("stock minutes: {Code}: yahoo failed, falling back to tencent", code);
        }
        var t = await TryMinutes(FetchTencentMinutesAsync(code, now));
        if (t is not null) return t;
        if (yahooOk && lead != "yahoo")
        {
            var r = await TryMinutes(FetchYahooMinutesAsync(code, now));
            if (r is not null) return r;
            log.LogWarning("stock minutes: {Code}: tencent failed, falling back to yahoo", code);
        }
        var good = _lastGood.TryGetValue(code, out var last) ? last with { Error = "stale" } : null;
        return good ?? new(null, 0, "", 0, "fetch failed");
    }

    /// <summary>Runs one source's minute fetch: null when it fails or answers with no usable price, so the
    /// dispatcher can fall through to the other source; a single valid price still serves (the widget draws
    /// its own placeholder under two points).</summary>
    private async Task<MinuteResult?> TryMinutes(Task<MinuteResult> fetch)
    {
        try
        {
            var r = await fetch.ConfigureAwait(false);
            return r.Points is { Count: >= 1 } ? r : null;
        }
        catch (Exception ex)
        {
            log.LogDebug("stock minutes fetch failed: {Error}", ex.GetType().Name);
            return null;
        }
    }

    private async Task<MinuteResult> FetchTencentMinutesAsync(string code, long now)
    {
        // The general endpoint returns only the most recent minute for US symbols.
        // Both feeds include the qt block with the previous close.
        var marketPath = code.StartsWith("us", StringComparison.Ordinal) ? "UsMinute" : "minute";
        var symbol = Sanitize(code);
        var url = $"https://proxy.finance.qq.com/ifzqgtimg/appstock/app/{marketPath}/query?code={symbol}";
        var json = await _http.GetStringAsync(url);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var node = doc.RootElement.GetProperty("data").GetProperty(symbol);
        var root = node.GetProperty("data");
        var date = root.TryGetProperty("date", out var dt) ? dt.GetString() ?? "" : "";
        var pts = new List<object[]>();
        foreach (var row in root.GetProperty("data").EnumerateArray())
        {
            // each row: "hhmm price volume amount"
            var parts = row.GetString()?.Split(' ') ?? [];
            if (parts.Length >= 2 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var p) && double.IsFinite(p) && p > 0)
                pts.Add([parts[0], p]);
        }
        if (pts.Count == 0) throw new InvalidDataException("No usable minute prices");
        double prev = 0;
        if (node.TryGetProperty("qt", out var qt) &&
            qt.TryGetProperty(symbol, out var qa) && qa.GetArrayLength() > 4 &&
            double.TryParse(qa[4].GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var pv) && double.IsFinite(pv) && pv > 0)
            prev = pv;
        return new MinuteResult(pts, prev, date, now, null);
    }

    private async Task<MinuteResult> FetchYahooMinutesAsync(string code, long now)
    {
        var local = code[2..].ToUpperInvariant();
        // the symbol mapping lives in YahooSymbol (us plain, kr .KS, tw .TW, hk .HK); a kr/other binary
        // here would send us and hk codes to a .TW symbol that Yahoo answers with nothing
        var symbol = YahooSymbol(code) ?? local + ".TW";
        var url = $"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?range=1d&interval=1m";
        var json = await _http.GetStringAsync(url);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var results = doc.RootElement.GetProperty("chart").GetProperty("result");
        if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
            throw new InvalidDataException("no chart result");
        var root = results[0];
        var meta = root.GetProperty("meta");
        var offset = TimeSpan.FromSeconds(meta.TryGetProperty("gmtoffset", out var gm) && gm.TryGetInt32(out var g) ? g : 0);
        var prev = ParseJsonD(meta, "chartPreviousClose");
        if (prev <= 0) prev = ParseJsonD(meta, "previousClose");
        var pts = new List<object[]>();
        var date = "";
        if (root.TryGetProperty("timestamp", out var tsNode) && tsNode.ValueKind == JsonValueKind.Array &&
            root.TryGetProperty("indicators", out var ind) && ind.TryGetProperty("quote", out var quotes) &&
            quotes.ValueKind == JsonValueKind.Array && quotes.GetArrayLength() > 0 &&
            quotes[0].TryGetProperty("close", out var closes) && closes.ValueKind == JsonValueKind.Array)
        {
            var stamps = tsNode.EnumerateArray().ToArray();
            var values = closes.EnumerateArray().ToArray();
            var count = Math.Min(stamps.Length, values.Length);
            for (var i = 0; i < count; i++)
            {
                if (!stamps[i].TryGetInt64(out var sec)) continue;
                if (values[i].ValueKind != JsonValueKind.Number || !values[i].TryGetDouble(out var price)) continue;
                if (!double.IsFinite(price) || price <= 0) continue;
                var localTime = DateTimeOffset.FromUnixTimeSeconds(sec).ToOffset(offset);
                if (date.Length == 0) date = localTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                pts.Add([localTime.ToString("HHmm", CultureInfo.InvariantCulture), price]);
            }
        }
        if (pts.Count == 0) throw new InvalidDataException("No usable minute prices");
        if (prev <= 0) prev = ParseJsonD(meta, "regularMarketPrice");
        return new MinuteResult(pts, prev, date, now, null);
    }

    private static string Sanitize(string code) =>
        // the feed expects lowercase exchange prefixes and a plain symbol
        code.StartsWith("us") ? "us" + code[2..].ToUpperInvariant() : code;

    private static StockQuote? Parse(string code, string[] f)
    {
        // fields: 1 name, 3 price, 4 prev close, 31 change, 32 change %, 30 quote time (A-shares)
        var normalized = NormalizeCode(code);
        if (normalized is null || f.Length < 34) return null;
        try
        {
            var name = f[1].Trim();
            var price = ParseD(f[3]);
            var prev = ParseD(f[4]);
            if (price <= 0) return null;
            var change = ParseD(f[31]);
            var pct = ParseD(f[32]);
            // Tencent's own first field is its market code (1/51/62 A-share boards, 100 HK, 200 US, 352 KR)
            var market = CanonicalMarket(f.Length > 0 ? f[0].Trim() : "");
            var englishName = (market is "HK" or "US" or "KR") && f.Length > 46 ? f[46].Trim() : "";
            return new StockQuote(normalized, name, price, prev, change, pct, market, f[30],
                englishName.Length > 0 ? englishName : null);
        }
        catch { return null; }
    }

    private static double ParseD(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : 0;
}
