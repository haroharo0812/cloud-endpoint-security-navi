using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App.Tabs;

/// <summary>
/// ⑥情報の手動更新: 公式の更新情報・脆弱性情報・IP 範囲・定義の裏付けになっている公式ページを、
/// 利用者が選んで「ファイルへ」「SQL Server へ」「両方へ」ダウンロードする。自動では取りに行かない。
/// 取得結果は保存先ごとに前回分と比べ、新着・方式に関係する項目・一節の不一致を出す。
/// </summary>
public sealed class UpdateTab : UserControl
{
    private readonly AppState _state;
    private readonly ListView _sources = Ui.List(("情報源", 300), ("発行元", 110), ("信頼の根拠", 170), ("種類", 110), ("前回 (ファイル)", 210), ("前回 (SQL Server)", 210));
    private readonly TextBox _log = Ui.ReadOnlyText(mono: true);
    private readonly ListView _results = Ui.List(("情報源", 230), ("保存先", 80), ("結果", 70), ("要約", 600));
    private readonly ListView _items = Ui.List(("公開日", 86), ("新着", 40), ("項目", 430), ("深刻度", 160), ("関係する方式", 240), ("一致した語", 160), ("情報源", 150));
    private readonly CheckBox _onlyRelated = new() { Text = "方式に関係するものと新着だけ", Checked = true, AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly List<Control> _runButtons = [];
    private Button? _cancelButton;
    private CancellationTokenSource? _cts;
    private List<DownloadOutcome> _last = [];

    public UpdateTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _sources.CheckBoxes = true;
        _items.DoubleClick += (_, _) =>
        {
            if (_items.SelectedItems.Count == 1 && _items.SelectedItems[0].Tag is FeedItem i && i.Link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) Ui.Open(i.Link);
        };
        _onlyRelated.CheckedChanged += (_, _) => FillItems();

        var toFile = Ui.Button("ファイルへダウンロード", async (_, _) => await RunAsync([StoreKind.File]));
        var toSql = Ui.Button("SQL Server へダウンロード", async (_, _) => await RunAsync([StoreKind.Sql]));
        var toBoth = Ui.Button("両方へダウンロード", async (_, _) => await RunAsync([StoreKind.File, StoreKind.Sql]));
        _cancelButton = Ui.Button("中止", (_, _) => _cts?.Cancel());
        _cancelButton.Enabled = false;
        _runButtons.AddRange([toFile, toSql, toBoth]);

        var bar1 = Ui.Bar(
            Ui.Label("選んだ情報源を"), toFile, toSql, toBoth, _cancelButton,
            Ui.Label("　選択:"),
            Ui.Button("セキュリティ情報", (_, _) => CheckGroup("sec")),
            Ui.Button("クラウドの更新情報", (_, _) => CheckGroup("news")),
            Ui.Button("IP 範囲", (_, _) => CheckGroup("ip")),
            Ui.Button("公式ページ (裏付け)", (_, _) => CheckGroup("page")),
            Ui.Button("すべて", (_, _) => CheckAll(true)),
            Ui.Button("解除", (_, _) => CheckAll(false)),
            Ui.Button("SQL Server の前回を読む", async (_, _) => await LoadSqlLatestAsync()));

        var right = Ui.Split(Orientation.Horizontal, 0.42f);
        right.Panel1.Controls.Add(_log);
        right.Panel2.Controls.Add(_results);
        var top = Ui.Split(Orientation.Vertical, 0.55f);
        top.Panel1.Controls.Add(_sources);
        top.Panel2.Controls.Add(right);

        var itemPanel = new Panel { Dock = DockStyle.Fill };
        itemPanel.Controls.Add(_items);
        itemPanel.Controls.Add(Ui.Bar(Ui.Label("今回の新着・関係する項目 (ダブルクリックで出典を開く)", bold: true), _onlyRelated,
            Ui.Label("NVD は検索語ごとに 6.5 秒あけて問い合わせる (API キーなしの上限 30 秒 5 回)")));

        var split = Ui.Split(Orientation.Horizontal, 0.55f);
        split.Panel1.Controls.Add(top);
        split.Panel2.Controls.Add(itemPanel);
        Controls.Add(split);
        Controls.Add(bar1);

        _state.DefinitionChanged += () => _ = FillSourcesAsync();
        _ = FillSourcesAsync();
        _log.Text = "ここでの取得はすべて手動です。起動時や定期的に自動で取りに行くことはありません。\r\n"
                    + "取得した本文は、選んだ保存先 (ファイル = データフォルダ、SQL Server = 設定の接続先) に履歴として残り、保存先ごとに前回分と比べます。\r\n"
                    + "公式ページは、定義の裏付け (英文の一節) がまだ載っているかを確かめ、無ければ「要確認」にします。定義そのものは自動では変えません (「定義」タブで手動で直す)。\r\n";
    }

    private static string GroupOf(SourceDef s) => s.Kind switch
    {
        "kev" or "nvd" => "sec",
        "page" => "page",
        "aws-ip-ranges" or "azure-service-tags" => "ip",
        _ => s.Publisher is "JPCERT/CC" or "IPA" or "CISA" || s.Id.Contains("security", StringComparison.OrdinalIgnoreCase) || s.Id.Contains("msrc", StringComparison.OrdinalIgnoreCase) ? "sec" : "news",
    };

    private static readonly Dictionary<string, string> GroupNames = new()
    {
        ["sec"] = "脆弱性・セキュリティ情報",
        ["news"] = "クラウドの更新情報",
        ["ip"] = "IP 範囲 (SG・NSG・FW 許可リストの根拠)",
        ["page"] = "公式ドキュメント (定義の裏付けの一節を確認)",
    };

    private List<SourceDef> AllSources() =>
        _state.Definition.Sources.Where(s => s.Enabled).Concat(Analyzer.PageSources(_state.Definition)).ToList();

    private async Task FillSourcesAsync()
    {
        var sources = AllSources();
        var latest = new Dictionary<string, DownloadRecord>();
        try
        {
            foreach (var r in await _state.FileStore.ListDownloadsAsync(max: 5000))
                if (!latest.ContainsKey(r.SourceId)) latest[r.SourceId] = r;
        }
        catch (IOException)
        {
        }
        _sources.BeginUpdate();
        _sources.Items.Clear();
        _sources.Groups.Clear();
        foreach (var (key, name) in GroupNames) _sources.Groups.Add(new ListViewGroup(key, $"{name} ({sources.Count(s => GroupOf(s) == key)})"));
        foreach (var s in sources)
        {
            latest.TryGetValue(s.Id, out var f);
            var item = new ListViewItem([s.Name, s.Publisher, s.Trust, KindName(s.Kind), Brief(f), ""], _sources.Groups[GroupOf(s)])
            {
                Tag = s,
                ToolTipText = s.Url + (s.Description.Length > 0 ? "\n" + s.Description : ""),
                Checked = GroupOf(s) != "page",
            };
            _sources.Items.Add(item);
        }
        _sources.EndUpdate();
    }

    private static string KindName(string k) => k switch
    {
        "kev" => "KEV (JSON)",
        "nvd" => "NVD API",
        "rss" => "RSS",
        "aws-ip-ranges" => "IP 範囲 (JSON)",
        "azure-service-tags" => "サービス タグ",
        "page" => "公式ページ",
        _ => k,
    };

    private static string Brief(DownloadRecord? r) =>
        r is null ? "未取得" : $"{r.FetchedAt.ToLocalTime():MM/dd HH:mm} {r.Change}";

    private void CheckGroup(string g)
    {
        foreach (ListViewItem i in _sources.Items) i.Checked = i.Tag is SourceDef s && GroupOf(s) == g;
    }

    private void CheckAll(bool on)
    {
        foreach (ListViewItem i in _sources.Items) i.Checked = on;
    }

    private void Log(string s)
    {
        _log.AppendText(s + "\r\n");
    }

    private async Task LoadSqlLatestAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.SqlStore;
            await store.EnsureReadyAsync();
            var latest = new Dictionary<string, DownloadRecord>();
            foreach (var r in await store.ListDownloadsAsync(max: 5000))
                if (!latest.ContainsKey(r.SourceId)) latest[r.SourceId] = r;
            foreach (ListViewItem i in _sources.Items)
                if (i.Tag is SourceDef s) i.SubItems[5].Text = Brief(latest.GetValueOrDefault(s.Id));
            Log($"SQL Server ({store.Location}) の前回分を読みました。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "SQL Server を読めませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task RunAsync(StoreKind[] kinds)
    {
        var selected = _sources.Items.Cast<ListViewItem>().Where(i => i.Checked).Select(i => (SourceDef)i.Tag!).ToList();
        if (selected.Count == 0)
        {
            Ui.Info(this, "ダウンロード", "情報源を 1 つ以上選んでください。");
            return;
        }
        var where = string.Join(" と ", kinds.Select(StoreNames.Name));
        var nvd = selected.Any(s => s.Kind == "nvd") ? $"\nNVD は検索語 {_state.Definition.NvdKeywords.Count} 個を順に問い合わせるため約 {Math.Ceiling(_state.Definition.NvdKeywords.Count * 6.5 / 60)} 分かかります。" : "";
        if (!Ui.Confirm(this, "手動ダウンロード", $"{selected.Count} 件の情報源をダウンロードし、{where}に履歴を残します。{nvd}\nよろしいですか。")) return;

        _cts = new CancellationTokenSource();
        foreach (var b in _runButtons) b.Enabled = false;
        _cancelButton!.Enabled = true;
        _log.Clear();
        Log($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} 手動ダウンロード開始 ({selected.Count} 件 → {where})");
        var stores = kinds.Select(_state.Store).ToList();
        var progress = new Progress<string>(Log);
        try
        {
            using var fetcher = new HttpFetcher(_state.Settings.MaxDownloadMb);
            var svc = new DownloadService(fetcher, _state.Definition, _state.Settings.EffectiveOperator) { NvdDays = _state.Settings.NvdDays };
            _last = await Task.Run(() => svc.RunAsync(selected, stores, progress, _cts.Token));
            // 一節の確認結果は、どちらの保存先に保存したかによらず画面の「要確認」に反映する
            foreach (var o in _last.Where(o => o.Checks.Count > 0).GroupBy(o => o.Source.Id).Select(g => g.First()))
                _state.Facts.Update(o.Checks, o.Record!.FetchedAt, o.Store);
            _state.SaveFacts();
            var ok = _last.Count(o => o.Ok);
            Log($"{DateTime.Now:HH:mm:ss} 終了: 成功 {ok} / 失敗 {_last.Count - ok}");
        }
        catch (OperationCanceledException)
        {
            Log("中止しました (それまでに取得した分は保存済み)。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log("エラー: " + ex.Message);
            Ui.Error(this, "ダウンロードできませんでした", ex);
        }
        finally
        {
            foreach (var b in _runButtons) b.Enabled = true;
            _cancelButton.Enabled = false;
            _cts.Dispose();
            _cts = null;
        }
        FillResults();
        FillItems();
        await FillSourcesAsync();
        if (kinds.Contains(StoreKind.Sql)) await LoadSqlLatestAsync();
    }

    private void FillResults()
    {
        _results.BeginUpdate();
        _results.Items.Clear();
        foreach (var o in _last)
        {
            var change = o.StoreError is not null ? "保存失敗" : o.Record?.Change ?? "";
            var summary = o.StoreError ?? (o.Record?.Error is { } e ? e : o.Record?.Summary ?? "");
            var item = new ListViewItem([o.Source.Name, StoreNames.Name(o.Store), change, summary]) { UseItemStyleForSubItems = false, ToolTipText = summary };
            item.SubItems[2].BackColor = change switch
            {
                "変化なし" => Ui.OkBack,
                "変化あり" or "初回" => Ui.CondBack,
                _ => Ui.NgBack,
            };
            _results.Items.Add(item);
        }
        _results.EndUpdate();
        Ui.AutoWidth(_results);
    }

    private void FillItems()
    {
        var names = _state.Definition.Patterns.ToDictionary(p => p.Id, p => p.Name);
        var rows = _last.GroupBy(o => o.Source.Id).Select(g => g.First())
            .SelectMany(o => o.Items.Select(i => (o.Source, Item: i)))
            .Where(x => !_onlyRelated.Checked || x.Item.IsNew || x.Item.MatchedPatterns.Count > 0)
            .OrderByDescending(x => x.Item.IsNew).ThenByDescending(x => x.Item.MatchedPatterns.Count > 0).ThenByDescending(x => x.Item.Published)
            .Take(3000);
        _items.BeginUpdate();
        _items.Items.Clear();
        foreach (var (src, i) in rows)
        {
            var item = new ListViewItem([
                i.Published?.ToLocalTime().ToString("yyyy-MM-dd") ?? "",
                i.IsNew ? "新" : "",
                i.Title,
                i.Severity,
                string.Join("、", i.MatchedPatterns.Select(id => names.GetValueOrDefault(id, id))),
                string.Join(", ", i.MatchedKeywords),
                src.Name,
            ]) { Tag = i, ToolTipText = i.Summary, UseItemStyleForSubItems = false };
            if (i.IsNew) item.SubItems[1].BackColor = Ui.CondBack;
            if (i.Severity.Contains("ランサムウェア", StringComparison.Ordinal) || i.Severity.Contains("CRITICAL", StringComparison.Ordinal)) item.SubItems[3].ForeColor = Ui.Ng;
            _items.Items.Add(item);
        }
        _items.EndUpdate();
    }
}
