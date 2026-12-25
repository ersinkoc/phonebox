using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class StockIntegrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phonebox-markets-").FullName;

    [Fact]
    public void NormalizesTheWatchlist()
    {
        var path = Path.Combine(_root, "config.json");
        File.WriteAllText(path, """
            {"stocks":[" SH000001 ","sh000001","HK00700","usAAPL","kr005930","tw3702","hk5","usMicrosoft","sh123456?","tw12"]}
            """);
        var cfg = new ConfigStore(path).Get();

        Assert.Equal(["sh000001", "hk00700", "usaapl", "kr005930", "tw3702"], cfg.Stocks);
    }

    [Fact]
    public async Task ChartRequestsOutsideTheWatchlistDoNotReachTheFeed()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        var stocks = new StockService(store, NullLogger<StockService>.Instance);
        var rejected = await stocks.MinutesAsync("sh000001");
        Assert.Null(rejected.Points);
        Assert.Equal("code not in watchlist", rejected.Error);
    }

    [Fact]
    public void PartialRefreshRetainsPreviousQuoteAndRejectsInvalidPrices()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["sh000001","hk00700"]}"""));
        using var feed = new QuoteFeed();
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);

        feed.Body = Quote("sh000001", "3375.21") + Quote("hk00700", "410.8");
        var first = stocks.Snapshot();
        Assert.Equal(2, first.Quotes.Count);
        Assert.Null(first.Error);

        Assert.Null(store.Save("""{"stocks":["sh000001","hk00700","usaapl"]}"""));
        feed.Body = Quote("sh000001", "3377.25") + Quote("usAAPL", "0");
        var partial = stocks.Snapshot();
        Assert.Equal("incomplete quotes", partial.Error);
        Assert.Equal(first.Updated, partial.Updated);
        Assert.Collection(partial.Quotes,
            quote => Assert.Equal(3377.25, quote.Price),
            quote => Assert.Equal(first.Quotes[1], quote));
    }

    [Fact]
    public void QuotesCarryEnglishNamesForUsAndHongKongSymbols()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usaapl","hk00700","sh000001"]}"""));
        using var feed = new QuoteFeed
        {
            Body = Quote("usAAPL", "355.58", "苹果", "Apple Inc.")
                + Quote("hk00700", "352.4", "腾讯控股", "TENCENT")
                + Quote("sh000001", "3375.21", "上证指数")
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);

        var snapshot = stocks.Snapshot();

        Assert.Collection(snapshot.Quotes,
            quote =>
            {
                Assert.Equal("苹果", quote.Name);
                Assert.Equal("Apple Inc.", quote.EnglishName);
            },
            quote =>
            {
                Assert.Equal("腾讯控股", quote.Name);
                Assert.Equal("TENCENT", quote.EnglishName);
            },
            quote =>
            {
                Assert.Equal("上证指数", quote.Name);
                Assert.Null(quote.EnglishName);
            });
    }

    [Fact]
    public void StockSourceTencentKeepsTheTencentFeedForUsCodes()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usnvda"],"stockSource":"tencent"}"""));
        using var feed = new QuoteFeed { Body = Quote("usNVDA", "130.10", "NVDA") };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);
        var snap = stocks.Snapshot();
        Assert.Equal("NVDA", snap.Quotes.Single().Name);
    }

    [Fact]
    public void StockSourceAutoUsesYahooWhenItAnswers()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usnvda"],"stockSource":"auto"}"""));
        using var feed = new QuoteFeed
        {
            Reply = uri => uri.Host.Contains("query1.finance.yahoo.com")
                ? """{"chart":{"result":[{"meta":{"shortName":"NVIDIA Corp","regularMarketPrice":130.1,"chartPreviousClose":128.9,"regularMarketChangePercent":0.93}}]}}"""
                : Quote("usNVDA", "1.0")
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);
        var snap = stocks.Snapshot();
        Assert.Equal("NVIDIA Corp", snap.Quotes.Single().Name);
        Assert.Equal(130.1, snap.Quotes.Single().Price);
    }

    private static string YahooJson(string shortName, double price, double prev) =>
        "{\"chart\":{\"result\":[{\"meta\":{\"shortName\":\"" + shortName
        + "\",\"regularMarketPrice\":" + price.ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"chartPreviousClose\":" + prev.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}}]}}";

    [Fact]
    public void StockSourceAutoPrefersYahooForCoveredCodes()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usaapl","sh600000"]}"""));
        var asked = new List<string>();
        using var feed = new QuoteFeed
        {
            Reply = uri =>
            {
                asked.Add(uri.Host);
                return uri.Host.Contains("yahoo", StringComparison.OrdinalIgnoreCase)
                    ? YahooJson("Apple Inc.", 355.58, 350.0)
                    : Quote("sh600000", "3375.21", "上证指数");
            }
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);
        var snapshot = stocks.Snapshot();
        Assert.Equal(2, snapshot.Quotes.Count);
        var us = snapshot.Quotes.First(q => q.Code == "usaapl");
        Assert.Equal("Apple Inc.", us.Name);
        Assert.True(asked.Any(h => h.Contains("yahoo", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void AFailingTWSEFeedDoesNotTakeTheSnapshotDown()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["tw2330","usnvda"]}"""));
        using var feed = new QuoteFeed
        {
            Reply = uri => uri.Host.Contains("twse", StringComparison.OrdinalIgnoreCase)
                ? throw new InvalidOperationException("twse blocked")
                : Quote("usNVDA", "130.10", "NVDA")
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);
        var snapshot = stocks.Snapshot();
        Assert.Single(snapshot.Quotes);
        Assert.Equal("usnvda", snapshot.Quotes[0].Code);
    }

    [Fact]
    public void StockSourceNormalizesGarbageToAuto()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":[],"stockSource":"garbage"}"""));
        Assert.Equal("auto", store.Get().StockSource);
        Assert.Null(store.Save("""{"stocks":[],"stockSource":"YAHOO"}"""));
        Assert.Equal("auto", store.Get().StockSource);
        Assert.Null(store.Save("""{"stocks":[],"stockSource":"yahoo"}"""));
        Assert.Equal("yahoo", store.Get().StockSource);
    }

    [Fact]
    public void StockSourceTencentNeverAsksYahoo()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usaapl","hk00700"],"stockSource":"tencent"}"""));
        var asked = new List<string>();
        using var feed = new QuoteFeed
        {
            Reply = uri =>
            {
                asked.Add(uri.Host);
                return uri.Host.Contains("yahoo", StringComparison.OrdinalIgnoreCase)
                    ? throw new InvalidOperationException("yahoo must not be asked in tencent mode")
                    : Quote("usAAPL", "10") + Quote("hk00700", "10");
            }
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);
        var snapshot = stocks.Snapshot();
        Assert.DoesNotContain(asked, h => h.Contains("yahoo", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(2, snapshot.Quotes.Count);
    }

    private static string Quote(string code, string price, string? name = null, string? englishName = null)
    {
        var fields = new string[47];
        // the real feed's first field is its own market code (1/51/62 A-share boards, 100 HK, 200 US, 352 KR);
        // the fixture mirrors that contract so the parser takes its market from the payload, not the prefix
        fields[0] = code.StartsWith("us") ? "200"
            : code.StartsWith("hk") ? "100"
            : code.StartsWith("kr") ? "352"
            : code.StartsWith("sh") ? "1"
            : code.StartsWith("sz") ? "51"
            : code.StartsWith("bj") ? "62"
            : "";
        fields[1] = name ?? code;
        fields[3] = price;
        fields[45] = "123456.78"; // market value, never a fallback share price
        if (englishName is not null) fields[46] = englishName;
        return $"v_{code}=\"{string.Join('~', fields)}\";\n";
    }

    [Fact]
    public async Task MinuteDataDropsInvalidPricesAndRejectsAnEmptySeries()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["sh000001","hk00700"]}"""));
        using var feed = new QuoteFeed
        {
            Body = """
                {"data":{
                  "sh000001":{"data":{"date":"20261125","data":["0930 0 0 0","0931 -1 0 0","0932 3375.21 0 0"]}},
                  "hk00700":{"data":{"date":"20261125","data":["0930 0 0 0"]}}
                }}
                """
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);

        var minutes = await stocks.MinutesAsync("sh000001");
        Assert.Null(minutes.Error);
        Assert.Equal(new object[] { "0932", 3375.21 }, Assert.Single(minutes.Points!));
        var unavailable = await stocks.MinutesAsync("hk00700");
        Assert.Null(unavailable.Points);
        Assert.NotNull(unavailable.Error);
    }

    [Fact]
    public async Task UsChartUsesTheFullSessionFeedWithTheProviderTickerCasing()
    {
        var store = new ConfigStore(Path.Combine(_root, "config.json"));
        Assert.Null(store.Save("""{"stocks":["usnvda"]}"""));
        using var feed = new QuoteFeed
        {
            Reply = uri => uri.PathAndQuery.EndsWith("/UsMinute/query?code=usNVDA", StringComparison.Ordinal)
                ? """{"data":{"usNVDA":{"data":{"date":"20261209","data":["0930 130.92 19150526","0931 131.10 20000000"]},"qt":{"usNVDA":["200","NVIDIA","NVDA","131.10","130.14"]}}}}"""
                : """{"data":{"usNVDA":{"data":{"date":"","data":["0931 131.10 20000000"]}}}}"""
        };
        using var http = new HttpClient(feed);
        var stocks = new StockService(store, NullLogger<StockService>.Instance, http);

        var minutes = await stocks.MinutesAsync("usnvda");

        Assert.Null(minutes.Error);
        Assert.Collection(minutes.Points!,
            point => Assert.Equal(new object[] { "0930", 130.92 }, point),
            point => Assert.Equal(new object[] { "0931", 131.10 }, point));
        Assert.Equal("20261209", minutes.Date);
        Assert.Equal(130.14, minutes.PrevClose);
    }

    private sealed class QuoteFeed : HttpMessageHandler
    {
        public string Body { get; set; } = "";
        public Func<Uri, string>? Reply { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.GetEncoding("GB18030").GetBytes(Reply?.Invoke(request.RequestUri!) ?? Body)) });
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
