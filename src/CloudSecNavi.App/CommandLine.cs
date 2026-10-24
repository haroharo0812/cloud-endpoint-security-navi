using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App;

/// <summary>
/// 画面を開かずに手動ダウンロードする (コマンドから手動で実行する用。自動実行の仕組みは持たない)。
///   CloudSecNavi.exe --download file|sql|both [--only id1,id2 | --group sec|news|ip|page|all]
/// 結果は標準出力に 1 行ずつ出す。終了コードは失敗件数 (0 = すべて成功)。
/// </summary>
public static class CommandLine
{
    public static int Download(AppState state, string target, string? only, string? group)
    {
        var kinds = target switch
        {
            "file" => new[] { StoreKind.File },
            "sql" => [StoreKind.Sql],
            "both" => [StoreKind.File, StoreKind.Sql],
            _ => throw new ArgumentException("--download は file / sql / both のどれか"),
        };
        var all = state.Definition.Sources.Where(s => s.Enabled).Concat(Analyzer.PageSources(state.Definition)).ToList();
        List<SourceDef> picked;
        if (only is not null)
        {
            var ids = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
            picked = all.Where(s => ids.Contains(s.Id)).ToList();
        }
        else
        {
            picked = (group ?? "all") switch
            {
                "page" => all.Where(s => s.Kind == "page").ToList(),
                "ip" => all.Where(s => s.Kind is "aws-ip-ranges" or "azure-service-tags").ToList(),
                "sec" => all.Where(s => s.Kind is "kev" or "nvd" || s.Publisher is "JPCERT/CC" or "IPA" || s.Id.Contains("security", StringComparison.Ordinal) || s.Id.Contains("msrc", StringComparison.Ordinal)).ToList(),
                "news" => all.Where(s => s.Id is "aws-whats-new" or "azure-updates").ToList(),
                "feeds" => all.Where(s => s.Kind != "page").ToList(),
                _ => all,
            };
        }
        Console.WriteLine($"手動ダウンロード: {picked.Count} 件 → {string.Join(" と ", kinds.Select(StoreNames.Name))} (定義 v{state.Definition.Version})");
        using var fetcher = new HttpFetcher(state.Settings.MaxDownloadMb);
        var svc = new DownloadService(fetcher, state.Definition, state.Settings.EffectiveOperator) { NvdDays = state.Settings.NvdDays };
        var progress = new SyncProgress(Console.WriteLine);
        var outcomes = svc.RunAsync(picked, kinds.Select(state.Store).ToList(), progress).GetAwaiter().GetResult();
        foreach (var o in outcomes.Where(o => o.Checks.Count > 0).GroupBy(o => o.Source.Id).Select(g => g.First()))
            state.Facts.Update(o.Checks, o.Record!.FetchedAt, o.Store);
        state.Facts.Save(state.DataRoot);
        var failed = outcomes.Count(o => !o.Ok);
        Console.WriteLine($"終了: 成功 {outcomes.Count - failed} / 失敗 {failed} ・ 一節の不一致 {outcomes.Sum(o => o.Checks.Count(c => !c.Found))} 件");
        return failed;
    }

    /// <summary>その場で呼ぶ IProgress (Progress&lt;T&gt; は同期コンテキストが無いと順序が崩れるため)。</summary>
    private sealed class SyncProgress(Action<string> write) : IProgress<string>
    {
        public void Report(string value) => write(value);
    }
}
