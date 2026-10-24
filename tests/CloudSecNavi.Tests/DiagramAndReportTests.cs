using System.Xml.Linq;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Diagram;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Report;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Tests;

public class DiagramAndReportTests
{
    [Fact]
    public void Layout_puts_main_path_left_to_right_and_side_hops_above()
    {
        var p = TestData.Small().Patterns[0];
        var scene = DiagramLayout.Build(p, selectedHop: "h3");
        var boxes = scene.Shapes.OfType<BoxShape>().Where(b => b.HopId is not null).ToList();
        Assert.Equal(5, boxes.Count);
        var main = boxes.Where(b => b.HopId != "h5").ToList();
        Assert.True(main.Zip(main.Skip(1)).All(x => x.First.X < x.Second.X));
        var side = boxes.Single(b => b.HopId == "h5");
        Assert.True(side.Y < main[0].Y);
        Assert.True(side.Dashed);
        Assert.Equal(3.5f, boxes.Single(b => b.HopId == "h3").StrokeWidth);
        Assert.Equal("h2", scene.HitTest(main[1].X + 5, main[1].Y + 5));
        Assert.Null(scene.HitTest(-5, -5));
        Assert.Contains(scene.Shapes.OfType<ChipShape>(), c => c.Text.Contains("相互証明書認証"));
        Assert.Contains(scene.Shapes.OfType<ChipShape>(), c => c.Text.Contains("接続ログ"));
    }

    [Fact]
    public void Conditional_device_shows_band_and_review_mark()
    {
        var d = TestData.Small();
        var p = d.Patterns[0];
        var scene = DiagramLayout.Build(p, "ios", d.Device("ios"), null, id => id == "f1");
        Assert.Contains(scene.Shapes.OfType<TextShape>(), t => t.Text.Contains("条件付き"));
        Assert.Contains(scene.Shapes.OfType<ChipShape>(), c => c.Text.StartsWith("※"));
    }

    [Fact]
    public void Svg_is_well_formed_and_escapes_text()
    {
        var p = TestData.Small().Patterns[0];
        p.Hops[0].Name = "端末 <script>&";
        var svg = SvgWriter.Write(DiagramLayout.Build(p));
        var doc = XDocument.Parse(svg);
        Assert.Equal("svg", doc.Root!.Name.LocalName);
        Assert.DoesNotContain("<script>", svg);
        Assert.Contains("&lt;script&gt;&amp;", svg);
    }

    [Fact]
    public void Wrap_respects_width_and_line_limit()
    {
        var lines = DiagramLayout.Wrap("あいうえおかきくけこさしすせそたちつてと", 10, 50, 2);
        Assert.Equal(2, lines.Count);
        Assert.EndsWith("…", lines[1]);
        Assert.All(lines, l => Assert.True(DiagramLayout.TextWidth(l, 10) <= 50 + 10));
    }

    [Fact]
    public void Assessment_scores_weights_and_threat_coverage()
    {
        var d = TestData.Small();
        var p = d.Patterns[0];
        var none = Assessor.Evaluate(p, d, new HashSet<string>());
        Assert.Equal(0, none.Score);
        Assert.Equal(3 + 2 + 1 + 3, none.MaxScore); // 方式 3 件 + AWS 共通 1 件 (必須)
        Assert.Equal(2, none.MissingRequired);
        Assert.Equal(2, none.Uncovered.Count);
        Assert.StartsWith("要対応", none.Grade);

        var some = Assessor.Evaluate(p, d, new HashSet<string> { "c1", "c2", Assessor.PlatformPrefix + "aws-root-mfa" });
        Assert.Equal(8, some.Score);
        Assert.Equal(0, some.MissingRequired);
        Assert.Empty(some.Uncovered);
        Assert.Single(some.Partial);
        Assert.Equal(89, some.Percent);
        Assert.Equal("良好", some.Grade);
    }

    [Fact]
    public void Report_has_all_sections_and_external_links_open_in_new_tab()
    {
        var d = TestData.Small();
        var p = d.Patterns[0];
        var html = HtmlReport.Write(p, d, new HtmlReport.Options("ios", new HashSet<string> { "c1" }, new FactStatusBook(),
            [new FeedItem { Title = "CVE-1", Link = "https://nvd.nist.gov/vuln/detail/CVE-1", IsNew = true, MatchedPatterns = [p.Id] }], DateTimeOffset.Now, "tester"));
        foreach (var s in new[] { "1. 概要", "2. 図解", "3. 端末ごとの可否", "4. NW 経路", "5. セキュリティ対策と評価", "6. 脅威と対策", "7. ログ", "8. 構築手順", "9. 制約", "10. 関連する脆弱性", "11. 出典" })
            Assert.Contains(s, html);
        Assert.Contains("<svg", html);
        var links = System.Text.RegularExpressions.Regex.Matches(html, "<a href=\"https?://[^\"]+\"[^>]*>");
        Assert.NotEmpty(links);
        Assert.All(links, m => Assert.Contains("target=\"_blank\" rel=\"noopener\"", m.Value));
        Assert.Contains("ルートの MFA", html); // 共通対策
        Assert.Contains("CloudTrail", html);   // 共通ログ
    }
}
