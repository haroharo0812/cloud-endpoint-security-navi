using System.Text;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Store;
using Microsoft.Data.SqlClient;

namespace CloudSecNavi.Tests;

/// <summary>この PC の SQL Server Express (.\SQLEXPRESS) に検証用 DB を作って確かめる。つながらなければ飛ばす。</summary>
public sealed class SqlFixture : IDisposable
{
    public const string Db = "CloudSecNaviTestDb";
    public string? ConnectionString { get; }
    public string? SkipReason { get; }

    public SqlFixture()
    {
        var cs = $@"Server=.\SQLEXPRESS;Database={Db};Integrated Security=true;TrustServerCertificate=true;Connect Timeout=5;";
        try
        {
            Drop(cs);
            ConnectionString = cs;
        }
        catch (SqlException ex)
        {
            SkipReason = "SQL Server に接続できない: " + ex.Message;
        }
    }

    private static void Drop(string cs)
    {
        var master = new SqlConnectionStringBuilder(cs) { InitialCatalog = "master" };
        using var cn = new SqlConnection(master.ConnectionString);
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandText = $"IF DB_ID('{Db}') IS NOT NULL BEGIN ALTER DATABASE [{Db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Db}]; END";
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        if (ConnectionString is null) return;
        SqlConnection.ClearAllPools();
        try
        {
            Drop(ConnectionString);
        }
        catch (SqlException)
        {
        }
    }
}

[CollectionDefinition("sql")]
public class SqlCollection : ICollectionFixture<SqlFixture>;

[Collection("sql")]
public class SqlStoreTests(SqlFixture fx)
{
    private SqlHistoryStore? Store() => fx.ConnectionString is null ? null : new SqlHistoryStore(fx.ConnectionString);

    [Fact]
    public async Task Schema_is_created_twice_without_error_and_download_roundtrips()
    {
        var store = Store();
        if (store is null) return; // SQL Server が無い環境では確かめない
        await store.EnsureReadyAsync();
        await store.EnsureReadyAsync();
        Assert.Contains("あり", await store.TestAsync());

        var d = TestData.Small();
        var f = new FakeFetcher();
        f.Set(TestData.PageUrl[..^5] + ".md", TestData.PageMarkdown(withAnchor2: false));
        var t = DateTimeOffset.Now;
        var svc = new DownloadService(f, d, "tester") { Clock = () => t = t.AddSeconds(1) };
        var page = Analyzer.PageSources(d).Single(s => s.Url == TestData.PageUrl);
        var o1 = (await svc.RunAsync([page], [store])).Single();
        Assert.True(o1.StoreError is null, o1.StoreError);
        Assert.Equal("要確認", o1.Record!.Change);
        Assert.Equal(StoreKind.Sql, o1.Record.Store);

        var latest = await store.LatestAsync(page.Id);
        Assert.NotNull(latest);
        Assert.Equal(o1.Record.Key, latest!.Key);
        var body = await store.LoadContentAsync(latest);
        Assert.Equal(TestData.PageMarkdown(withAnchor2: false), Encoding.UTF8.GetString(body!));
        var checks = await store.LoadFactChecksAsync(latest);
        Assert.Equal(2, checks.Count);
        Assert.Contains(checks, c => c.FactId == "f2" && !c.Found && c.Nearest.Count > 0);

        var o2 = (await svc.RunAsync([page], [store])).Single();
        Assert.Equal("要確認", o2.Record!.Change);
        Assert.Equal(o1.Record.Sha256, o2.Record.PrevSha256);
        Assert.True((await store.ListDownloadsAsync(page.Id)).Count >= 2);
        Assert.Contains(await store.ListOperationsAsync(), o => o.Action == "手動ダウンロード");
    }

    [Fact]
    public async Task Feed_items_definitions_and_assessments_roundtrip()
    {
        var store = Store();
        if (store is null) return;
        await store.EnsureReadyAsync();
        var d = TestData.Small();
        var f = new FakeFetcher();
        f.Set("https://example.com/kev.json", TestData.FixtureBytes("kev.json"));
        var o = (await new DownloadService(f, d, "tester").RunAsync([d.Source("kev")!], [store])).Single();
        Assert.True(o.Ok, o.StoreError ?? o.Record?.Error);
        var items = await store.LoadItemsAsync(o.Record!);
        Assert.Contains(items, i => i.Key == "CVE-2026-1111" && i.MatchedPatterns.Contains("aws-client-vpn") && i.Published is not null);

        using var tmp = new TempDir();
        var mgr = new DefinitionManager(tmp.Path);
        var next = d.Clone();
        next.Patterns[0].Summary = "SQL へ";
        var r = await mgr.ApplyAsync(d, next, "取り込み", "SQL テスト", "tester", new FileHistoryStore(tmp.Path), store);
        Assert.Empty(r.StoreErrors);
        var versions = await store.ListDefinitionVersionsAsync();
        Assert.Contains(versions, v => v.Version == 2 && v.Action == "取り込み");
        var json = await store.LoadDefinitionJsonAsync(versions.First(v => v.Version == 2));
        Assert.Contains("SQL へ", json);

        await store.SaveAssessmentAsync(new AssessmentRecord { PatternId = "p", PatternName = "P", SavedAt = DateTimeOffset.Now, Operator = "t", Score = 5, MaxScore = 9, Checked = ["c1", "platform:x"], Note = "メモ" });
        var a = (await store.ListAssessmentsAsync("p")).First();
        Assert.Equal(["c1", "platform:x"], a.Checked);
        Assert.Equal("メモ", a.Note);
    }

    [Fact]
    public void Gzip_roundtrip()
    {
        var data = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("日本語と English ", 1000)));
        var z = SqlHistoryStore.Gzip(data);
        Assert.True(z.Length < data.Length / 5);
        Assert.Equal(data, SqlHistoryStore.Gunzip(z));
    }
}
