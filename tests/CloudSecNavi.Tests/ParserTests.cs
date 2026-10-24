using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Official;

namespace CloudSecNavi.Tests;

public class ParserTests
{
    [Fact]
    public void Rss2_items_are_parsed_with_dates_and_clean_text()
    {
        var items = FeedParsers.ParseFeed(TestData.FixtureBytes("rss2.xml"));
        Assert.Equal(2, items.Count);
        Assert.Equal("CVE-2026-0001", items[0].Key);
        Assert.Equal("Fix for RDP", items[0].Summary);
        Assert.Equal(new DateTimeOffset(2026, 10, 23, 14, 0, 0, TimeSpan.Zero), items[0].Published!.Value.ToUniversalTime());
        // PDT の略号も読める
        Assert.Equal(new DateTimeOffset(2026, 10, 22, 14, 0, 0, TimeSpan.Zero), items[1].Published!.Value.ToUniversalTime());
    }

    [Fact]
    public void Rdf_and_atom_items_are_parsed()
    {
        var rdf = FeedParsers.ParseFeed(TestData.FixtureBytes("rdf.xml"));
        Assert.Single(rdf);
        Assert.Contains("Ivanti", rdf[0].Title);
        Assert.Equal("https://www.jpcert.or.jp/at/2026/at260001.html", rdf[0].Link);
        Assert.NotNull(rdf[0].Published);
        var atom = FeedParsers.ParseFeed(TestData.FixtureBytes("atom.xml"));
        Assert.Single(atom);
        Assert.Equal("https://azure.microsoft.com/updates/1", atom[0].Link);
        Assert.Equal("Security", atom[0].Category);
    }

    [Fact]
    public void External_entities_are_not_resolved()
    {
        // DTD は無視する設定なので、外部実体 (ローカルファイル) は展開されず、読み取りは失敗する (取り込みは「要確認」になる)
        Assert.Throws<System.Xml.XmlException>(() => FeedParsers.ParseFeed(TestData.FixtureBytes("xxe.xml")));
    }

    [Fact]
    public void Kev_items_mark_ransomware_use()
    {
        var (ver, items) = FeedParsers.ParseKev(TestData.FixtureBytes("kev.json"));
        Assert.Equal("2026.10.23", ver);
        Assert.Equal(2, items.Count);
        Assert.Contains("ランサムウェア", items[0].Severity);
        Assert.Equal("Fortinet / FortiOS", items[0].Category);
        Assert.Equal("https://nvd.nist.gov/vuln/detail/CVE-2026-1111", items[0].Link);
    }

    [Fact]
    public void Aws_ip_ranges_diff_reports_added_and_removed_for_watched_regions()
    {
        var a = Datasets.ParseAwsIpRanges(TestData.FixtureBytes("ip-ranges-1.json"));
        var b = Datasets.ParseAwsIpRanges(TestData.FixtureBytes("ip-ranges-2.json"));
        Assert.Equal(4, a.Total);
        Assert.Equal(3, a.Watched.Count);
        var first = Datasets.DiffAwsIpRanges(a, null);
        Assert.All(first, i => Assert.False(i.IsNew));
        var diff = Datasets.DiffAwsIpRanges(b, a);
        var item = Assert.Single(diff);
        Assert.Equal("EC2_INSTANCE_CONNECT", item.Category);
        Assert.Contains("+1 / -1", item.Title);
        Assert.Contains("3.112.85.128/27", item.Summary);
        Assert.True(item.IsNew);
    }

    [Fact]
    public void Service_tags_with_bom_are_parsed_and_diffed()
    {
        var a = Datasets.ParseServiceTags(TestData.FixtureBytes("service-tags-1.json"));
        var b = Datasets.ParseServiceTags(TestData.FixtureBytes("service-tags-2.json"));
        Assert.Equal(422, a.ChangeNumber);
        Assert.Equal(3, a.TagCount);
        Assert.Equal(2, a.Watched.Count); // ActionGroup は監視対象外
        var diff = Datasets.DiffServiceTags(b, a);
        var item = Assert.Single(diff);
        Assert.Equal("AzureFrontDoor.Backend", item.Category);
        Assert.Contains("10→11", item.Title);
        Assert.Contains("20.21.0.0/16", item.Summary);
    }

    [Fact]
    public void Service_tags_json_url_is_found_in_download_page()
    {
        var html = "<a href=\"https://download.microsoft.com/download/7/1/d/71d86715-5596-4529-9b13-da13a5de5b63/ServiceTags_Public_20261019.json\">Download</a>";
        Assert.Equal("https://download.microsoft.com/download/7/1/d/71d86715-5596-4529-9b13-da13a5de5b63/ServiceTags_Public_20261019.json", FeedParsers.FindServiceTagsJsonUrl(html));
        Assert.Null(FeedParsers.FindServiceTagsJsonUrl("<html>none</html>"));
    }

    [Theory]
    [InlineData("Windows RDP flaw", "RDP", true)]
    [InlineData("Wordpress plugin", "RDP", false)]
    [InlineData("Amazon WorkSpaces adds DCV", "DCV", true)]
    [InlineData("DCVX tool", "DCV", false)]
    [InlineData("AWS Client VPN now supports", "Client VPN", true)]
    [InlineData("aws client vpn", "Client VPN", true)]
    public void Short_keywords_need_word_boundaries(string text, string keyword, bool hit) =>
        Assert.Equal(hit, KeywordMatcher.Hit(text, keyword));

    [Fact]
    public void Official_text_matches_python_verifier_rules()
    {
        // verify_anchor.py と同じ: HTML はタグを外し、* ` \ と空白の違いは無視する
        var html = "<!DOCTYPE html><html><head><title>x</title></head><body><p>AWS **Client VPN** is a\n managed <a href='#'>client-based</a> VPN service</p><script>var a='hidden';</script></body></html>";
        var norm = OfficialText.Normalize(html, OfficialText.LooksLikeHtml(html));
        Assert.True(OfficialText.Contains(norm, "AWS Client VPN is a managed client-based VPN service"));
        Assert.False(OfficialText.Contains(norm, "hidden"));
        Assert.Equal("https://docs.aws.amazon.com/vpn/latest/a.md", OfficialText.FetchUrlOf("https://docs.aws.amazon.com/vpn/latest/a.html"));
        Assert.Equal("https://learn.microsoft.com/en-us/azure/x", OfficialText.FetchUrlOf("https://learn.microsoft.com/en-us/azure/x"));
    }

    [Fact]
    public void Line_diff_falls_back_to_counting_for_large_inputs()
    {
        var a = string.Join("\n", Enumerable.Range(0, 3000).Select(i => "line " + i));
        var b = string.Join("\n", Enumerable.Range(0, 3000).Select(i => i == 1500 ? "changed" : "line " + (i % 2 == 0 ? i : i + 100000)));
        var diff = LineDiff.Compute(a, b);
        var (added, removed) = LineDiff.Count(diff);
        Assert.True(added > 0 && removed > 0);
        Assert.Contains(diff, d => d.Kind == DiffKind.Added && d.Text == "changed");
    }
}
