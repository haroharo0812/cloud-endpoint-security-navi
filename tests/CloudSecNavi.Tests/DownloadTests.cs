using System.Text;
using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Tests;

public class DownloadTests
{
    private static DownloadService Service(FakeFetcher f, Definition d, Func<DateTimeOffset>? clock = null) =>
        new(f, d, "tester") { NvdInterval = TimeSpan.Zero, Clock = clock ?? (() => DateTimeOffset.Now) };

    private static SourceDef Page(Definition d) => Analyzer.PageSources(d).Single(s => s.Url == TestData.PageUrl);

    [Fact]
    public async Task Page_first_same_changed_and_missing_anchor_are_recorded()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var f = new FakeFetcher();
        var md = TestData.PageUrl[..^5] + ".md";
        f.Set(md, TestData.PageMarkdown());
        var t = DateTimeOffset.Now;
        var svc = Service(f, d, () => t = t.AddSeconds(1));

        var r1 = (await svc.RunAsync([Page(d)], [store])).Single();
        Assert.Equal("初回", r1.Record!.Change);
        Assert.Equal(2, r1.Record.FactTotal);
        Assert.Equal(0, r1.Record.FactMissing);
        Assert.Equal(md, f.Calls[0]); // 公式 Markdown 版を取りに行く

        var r2 = (await svc.RunAsync([Page(d)], [store])).Single();
        Assert.Equal("変化なし", r2.Record!.Change);

        f.Set(md, TestData.PageMarkdown() + "\nNew paragraph.\n");
        var r3 = (await svc.RunAsync([Page(d)], [store])).Single();
        Assert.Equal("変化あり", r3.Record!.Change);

        f.Set(md, TestData.PageMarkdown(withAnchor2: false));
        var r4 = (await svc.RunAsync([Page(d)], [store])).Single();
        Assert.Equal("要確認", r4.Record!.Change);
        Assert.Equal(1, r4.Record.FactMissing);
        var missing = Assert.Single(r4.Checks, c => !c.Found);
        Assert.Equal("f2", missing.FactId);
        Assert.NotEmpty(missing.Nearest);

        var list = await store.ListDownloadsAsync();
        Assert.Equal(4, list.Count);
        var checks = await store.LoadFactChecksAsync(list[0]);
        Assert.Contains(checks, c => c.FactId == "f2" && !c.Found);
        var body = await store.LoadContentAsync(list[0]);
        Assert.Contains("What is AWS Client VPN", Encoding.UTF8.GetString(body!));
        Assert.True(File.Exists(Path.Combine(tmp.Path, list[0].ContentPath!)));
        Assert.EndsWith(".md", list[0].ContentPath);
        Assert.Contains(await store.ListOperationsAsync(), o => o.Action == "手動ダウンロード");
    }

    [Fact]
    public async Task Failed_fetch_is_recorded_without_content()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var r = (await Service(new FakeFetcher(), d).RunAsync([d.Source("kev")!], [store])).Single();
        Assert.Equal("失敗", r.Record!.Change);
        Assert.Contains("404", r.Record.Error);
        var saved = (await store.ListDownloadsAsync()).Single();
        Assert.Null(saved.ContentPath);
        Assert.Null(await store.LatestAsync("kev")); // 失敗は「前回」にしない
    }

    [Fact]
    public async Task Kev_new_items_and_pattern_matches()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var f = new FakeFetcher();
        var kev = Encoding.UTF8.GetString(TestData.FixtureBytes("kev.json"));
        // 1 回目は 1 件だけのカタログ
        var first = kev.Replace("\"count\":2", "\"count\":1");
        var cut = first.IndexOf(",\n{\"cveID\":\"CVE-2026-2222\"", StringComparison.Ordinal);
        first = first[..cut] + "]}";
        f.Set("https://example.com/kev.json", first);
        var r1 = (await Service(f, d).RunAsync([d.Source("kev")!], [store])).Single();
        Assert.Equal("初回", r1.Record!.Change);
        Assert.Equal(0, r1.Record.NewItemCount);
        var fortinet = Assert.Single(r1.Items);
        Assert.Contains("aws-client-vpn", fortinet.MatchedPatterns); // "VPN" で結び付く

        f.Set("https://example.com/kev.json", kev);
        var r2 = (await Service(f, d).RunAsync([d.Source("kev")!], [store])).Single();
        Assert.Equal("変化あり", r2.Record!.Change);
        Assert.Equal(1, r2.Record.NewItemCount);
        // 関係が無くても新着は残す
        Assert.Contains(r2.Items, i => i.Key == "CVE-2026-2222" && i.IsNew && i.MatchedPatterns.Count == 0);
        var saved = await store.LoadItemsAsync((await store.LatestAsync("kev"))!);
        Assert.Equal(2, saved.Count);
    }

    [Fact]
    public async Task Rss_keeps_only_related_items_and_marks_new()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var f = new FakeFetcher();
        f.Set("https://example.com/rss", TestData.FixtureBytes("rss2.xml"), "application/rss+xml");
        var r = (await Service(f, d).RunAsync([d.Source("msrc")!], [store])).Single();
        Assert.Equal(2, r.Record!.ItemCount);
        var item = Assert.Single(r.Items); // Excel は関係なし・新着でもない (初回) ので残さない
        Assert.Contains("Remote Desktop", item.MatchedKeywords);
        Assert.Empty(item.MatchedPatterns); // MSRC は Azure の情報源、方式は AWS なので結び付けない
    }

    [Fact]
    public async Task Service_tags_follow_download_page_link()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var f = new FakeFetcher();
        var json = "https://download.microsoft.com/download/7/1/d/x/ServiceTags_Public_20261019.json";
        f.Set("https://example.com/details", $"<html><a href=\"{json}\">x</a></html>", "text/html");
        f.Set(json, TestData.FixtureBytes("service-tags-1.json"));
        var r = (await Service(f, d).RunAsync([d.Source("tags")!], [store])).Single();
        Assert.True(r.Ok, r.Record?.Error);
        Assert.Equal(json, r.Record!.Url);
        Assert.Contains("変更番号 422", r.Record.Summary);
    }

    [Fact]
    public async Task Nvd_queries_each_keyword_and_bundles_results()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var store = new FileHistoryStore(tmp.Path);
        var f = new FakeFetcher();
        var resp = """
            {"resultsPerPage":1,"totalResults":1,"vulnerabilities":[{"cve":{"id":"CVE-2026-9999","published":"2026-10-01T00:00:00.000","lastModified":"2026-10-02T00:00:00.000",
            "descriptions":[{"lang":"en","value":"OpenVPN server flaw"}],"metrics":{"cvssMetricV31":[{"cvssData":{"baseScore":9.8,"baseSeverity":"CRITICAL"}}]},"configurations":[{"big":"x"}]}}]}
            """;
        f.Set("https://example.com/nvd?keywordSearch=", resp);
        var r = (await Service(f, d).RunAsync([d.Source("nvd")!], [store])).Single();
        Assert.True(r.Ok, r.Record?.Error);
        Assert.Equal(2, f.Calls.Count);
        Assert.Contains("keywordSearch=OpenVPN", f.Calls[0]);
        Assert.Contains("pubStartDate=", f.Calls[0]);
        var item = Assert.Single(r.Items); // 2 語で同じ CVE は 1 件にまとめる
        Assert.Equal("CVSS V31 9.8 CRITICAL", item.Severity);
        Assert.Contains("OpenVPN", item.Category);
        Assert.Contains("FortiOS", item.Category);
        var body = Encoding.UTF8.GetString((await store.LoadContentAsync(r.Record!))!);
        Assert.DoesNotContain("configurations", body); // 保存は要る部分だけ
    }

    [Fact]
    public async Task Both_stores_record_independently_and_unreachable_sql_is_reported()
    {
        using var tmp = new TempDir();
        var d = TestData.Small();
        var file = new FileHistoryStore(tmp.Path);
        var badSql = new SqlHistoryStore("Server=127.0.0.1,1;Database=x;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=1;");
        var f = new FakeFetcher();
        f.Set(TestData.PageUrl[..^5] + ".md", TestData.PageMarkdown());
        var outcomes = await Service(f, d).RunAsync([Page(d)], [file, badSql]);
        Assert.Contains(outcomes, o => o.Store == StoreKind.File && o.Ok);
        Assert.Contains(outcomes, o => o.Store == StoreKind.Sql && o.StoreError is not null);
        Assert.Single(await file.ListDownloadsAsync());
    }
}
