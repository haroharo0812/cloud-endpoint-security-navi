using CloudSecNavi.Core;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Tests;

public class DefinitionTests
{
    [Fact]
    public void Small_definition_is_valid_and_roundtrips()
    {
        var d = TestData.Small();
        var r = DefinitionValidator.Validate(d);
        Assert.True(r.Ok, string.Join("\n", r.Errors));
        var again = Definition.Parse(d.ToJson());
        Assert.Equal(d.ToJson(), again.ToJson());
        Assert.True(DefinitionDiff.Compute(d, again).IsEmpty);
    }

    [Fact]
    public void Validator_reports_broken_references_and_values()
    {
        var d = TestData.Small();
        var p = d.Patterns[0];
        p.Controls[0].FactRef = "nope";
        p.Controls[1].Level = "最重要";
        p.Threats[0].Mitigations.Add("c9");
        p.Devices[0].Support = "たぶん";
        d.Patterns.Add(TestData.Small().Patterns[0]);
        d.Sources[0].Url = "http://insecure.example.com";
        var r = DefinitionValidator.Validate(d);
        Assert.False(r.Ok);
        Assert.Contains(r.Errors, e => e.Contains("'nope'"));
        Assert.Contains(r.Errors, e => e.Contains("最重要"));
        Assert.Contains(r.Errors, e => e.Contains("c9"));
        Assert.Contains(r.Errors, e => e.Contains("たぶん"));
        Assert.Contains(r.Errors, e => e.Contains("重複"));
        Assert.Contains(r.Errors, e => e.Contains("https"));
    }

    [Fact]
    public void Diff_lists_added_removed_and_changed()
    {
        var a = TestData.Small();
        var b = a.Clone();
        b.Patterns[0].Summary = "変更";
        b.Patterns[0].Facts[1].Anchor = "new anchor text";
        b.Sources.RemoveAt(0);
        b.Sources.Add(new SourceDef { Id = "new", Name = "新規", Kind = "rss", Url = "https://example.com/n" });
        var diff = DefinitionDiff.Compute(a, b);
        Assert.Contains(diff.ChangedPatterns, x => x.StartsWith("aws-client-vpn"));
        Assert.Contains(diff.ChangedFacts, x => x.StartsWith("f2"));
        Assert.Contains(diff.RemovedSources, x => x.StartsWith("kev"));
        Assert.Contains(diff.AddedSources, x => x.StartsWith("new"));
        Assert.NotEmpty(diff.Lines());
    }

    [Fact]
    public async Task Apply_increments_version_and_records_history_in_files()
    {
        using var tmp = new TempDir();
        var mgr = new DefinitionManager(tmp.Path);
        var store = new FileHistoryStore(tmp.Path);
        var cur = TestData.Small();
        var next = cur.Clone();
        next.Patterns[0].Summary = "直した";
        var r = await mgr.ApplyAsync(cur, next, "取り込み", "テスト", "tester", store, null);
        Assert.Equal(2, r.Definition.Version);
        Assert.True(File.Exists(mgr.CurrentPath));
        Assert.Equal("直した", mgr.LoadCurrent().Patterns[0].Summary);
        Assert.False(mgr.UsingBundled);
        var versions = await store.ListDefinitionVersionsAsync();
        Assert.Equal(2, versions.Count);
        Assert.Equal("取り込み", versions[0].Action);
        Assert.Equal("初期", versions[1].Action);
        Assert.Equal(1, versions[1].Version);
        var json = await store.LoadDefinitionJsonAsync(versions[1]);
        Assert.Equal(1, Definition.Parse(json!).Version);
        Assert.Contains((await store.ListOperationsAsync()), o => o.Action == "定義の更新");

        // 元に戻す (内容は v1、版は 3)
        var back = await mgr.ApplyAsync(r.Definition, Definition.Parse(json!), "元に戻す", "v1", "tester", store, null);
        Assert.Equal(3, back.Definition.Version);
        Assert.Equal("社外端末から VPC へ", back.Definition.Patterns[0].Summary);
    }

    [Fact]
    public async Task Apply_rejects_invalid_definition_without_changing_anything()
    {
        using var tmp = new TempDir();
        var mgr = new DefinitionManager(tmp.Path);
        var cur = TestData.Small();
        var bad = cur.Clone();
        bad.Patterns[0].Cloud = "GCP";
        await Assert.ThrowsAsync<InvalidDataException>(() => mgr.ApplyAsync(cur, bad, "取り込み", "x", "t", new FileHistoryStore(tmp.Path), null));
        Assert.False(File.Exists(mgr.CurrentPath));
    }

    [Fact]
    public void Broken_current_file_falls_back_to_bundled_with_warning()
    {
        using var tmp = new TempDir();
        var mgr = new DefinitionManager(tmp.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(mgr.CurrentPath)!);
        File.WriteAllText(mgr.CurrentPath, "{ this is not json");
        var d = mgr.LoadCurrent();
        Assert.True(mgr.UsingBundled);
        Assert.NotNull(mgr.LoadWarning);
        Assert.NotEmpty(d.Patterns);
    }

    [Fact]
    public void Fact_status_keeps_acknowledgement_while_still_missing()
    {
        var book = new FactStatusBook();
        var at = DateTimeOffset.Now;
        book.Update([new FactCheckRecord { FactId = "f1", Found = false, Nearest = ["x"] }], at, StoreKind.File);
        Assert.True(book.NeedsReview("f1"));
        book.Facts["f1"].AcknowledgedAt = at;
        Assert.False(book.NeedsReview("f1"));
        book.Update([new FactCheckRecord { FactId = "f1", Found = false }], at.AddDays(1), StoreKind.Sql);
        Assert.False(book.NeedsReview("f1"));
        book.Update([new FactCheckRecord { FactId = "f1", Found = true }], at.AddDays(2), StoreKind.File);
        Assert.False(book.NeedsReview("f1"));
        book.Update([new FactCheckRecord { FactId = "f1", Found = false }], at.AddDays(3), StoreKind.File);
        Assert.True(book.NeedsReview("f1"));
        Assert.StartsWith("要確認", book.StatusText("f1"));
        Assert.Equal("未確認", book.StatusText("zz"));
    }

    [Fact]
    public void Settings_default_connection_string_survives_json()
    {
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "s.json");
        var s = new AppSettings();
        s.Checked["p"] = ["c1"];
        s.Save(path);
        var t = AppSettings.Load(path);
        Assert.Equal(s.ConnectionString, t.ConnectionString);
        Assert.Contains(@".\SQLEXPRESS", t.ConnectionString);
        Assert.Equal(["c1"], t.Checked["p"]);
        File.WriteAllText(path, "{broken");
        Assert.Equal(new AppSettings().ConnectionString, AppSettings.Load(path).ConnectionString);
        Assert.True(File.Exists(path + ".bak"));
    }
}
