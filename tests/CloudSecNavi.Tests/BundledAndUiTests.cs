using CloudSecNavi.App;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Diagram;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Report;

namespace CloudSecNavi.Tests;

/// <summary>埋め込みの定義 (事前調査の結果) の品質と、画面が全タブ開けること。</summary>
public class BundledAndUiTests
{
    private static readonly Definition D = Definition.Bundled();

    [Fact]
    public void Bundled_definition_is_valid()
    {
        var r = DefinitionValidator.Validate(D);
        Assert.True(r.Ok, string.Join("\n", r.Errors.Take(30)));
        Assert.True(r.Warnings.Count == 0, string.Join("\n", r.Warnings.Take(30)));
    }

    [Fact]
    public void Bundled_definition_covers_both_clouds_and_all_devices()
    {
        Assert.True(D.Patterns.Count(p => p.Cloud == "AWS") >= 8);
        Assert.True(D.Patterns.Count(p => p.Cloud == "Azure") >= 8);
        Assert.Equal(DefinitionValidator.DeviceIds, D.Devices.Select(x => x.Id));
        foreach (var p in D.Patterns)
        {
            Assert.All(DefinitionValidator.DeviceIds, id => Assert.NotNull(p.Support(id)));
            Assert.True(p.Controls.Count >= 6, p.Id + " controls");
            Assert.True(p.Logs.Count >= 3, p.Id + " logs");
            Assert.True(p.BuildSteps.Count >= 5, p.Id + " steps");
            Assert.True(p.Threats.Count >= 3, p.Id + " threats");
            Assert.True(p.Facts.Count >= 8, p.Id + " facts");
            Assert.NotEmpty(p.WatchKeywords);
            Assert.Contains(p.Hops, h => h.Kind == "device");
            Assert.Contains(p.Hops, h => h.Kind == "workload");
            Assert.All(p.Controls, c => Assert.False(string.IsNullOrEmpty(c.FactRef), $"{p.Id} {c.Id} の裏付けが無い"));
        }
        Assert.Contains(D.PlatformLogs, l => l.Cloud == "AWS");
        Assert.Contains(D.PlatformLogs, l => l.Cloud == "Azure");
        Assert.Contains(D.PlatformControls, c => c.Cloud == "AWS");
        Assert.Contains(D.PlatformControls, c => c.Cloud == "Azure");
    }

    [Fact]
    public void Bundled_facts_point_to_official_sites_only()
    {
        foreach (var f in D.AllFacts)
        {
            var host = new Uri(f.Url).Host;
            Assert.True(host.EndsWith("amazon.com", StringComparison.Ordinal) || host.EndsWith("microsoft.com", StringComparison.Ordinal) || host.EndsWith("amazonaws.com", StringComparison.Ordinal),
                $"{f.Id}: {f.Url}");
            Assert.True(f.Anchor.Split(' ').Length >= 4, $"{f.Id} の一節が短すぎる: {f.Anchor}");
        }
    }

    [Fact]
    public void Bundled_sources_are_https_and_cover_security_feeds()
    {
        Assert.Contains(D.Sources, s => s.Kind == "kev");
        Assert.Contains(D.Sources, s => s.Kind == "nvd");
        Assert.Contains(D.Sources, s => s.Kind == "aws-ip-ranges");
        Assert.Contains(D.Sources, s => s.Kind == "azure-service-tags");
        Assert.All(D.Sources, s => Assert.StartsWith("https://", s.Url));
        Assert.NotEmpty(D.NvdKeywords);
    }

    [Fact]
    public void Every_bundled_pattern_renders_and_reports()
    {
        foreach (var p in D.Patterns)
        {
            foreach (var dev in D.Devices)
            {
                var scene = DiagramLayout.Build(p, dev.Id, dev);
                Assert.True(scene.Width > 0 && scene.Height > 0);
            }
            System.Xml.Linq.XDocument.Parse(SvgWriter.Write(DiagramLayout.Build(p)));
            var html = HtmlReport.Write(p, D, new HtmlReport.Options(null, new HashSet<string>(), new FactStatusBook(), [], DateTimeOffset.Now, "t"));
            Assert.Contains(p.Name, html);
        }
    }

    [Fact]
    public void Main_form_opens_every_tab()
    {
        Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                using var tmp = new TempDir();
                var settings = Path.Combine(tmp.Path, "settings.json");
                new AppSettings { DataRoot = Path.Combine(tmp.Path, "data") }.Save(settings);
                var state = new AppState(settings);
                using var form = new MainForm(state, System.Diagnostics.Stopwatch.StartNew());
                form.CreateControl();
                foreach (TabPage page in form.Tabs.TabPages)
                {
                    form.Ensure(page);
                    Assert.Single(page.Controls);
                }
                // 方式と端末を切り替えても落ちない
                foreach (var p in state.Definition.Patterns.Take(4))
                    foreach (var dev in new[] { "ios", null, "onprem" })
                        state.Select(p.Id, dev);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(error);
    }
}
