using System.Text;
using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App.Tabs;

/// <summary>
/// ⑦履歴: ファイル / SQL Server それぞれに残した履歴 (ダウンロード・定義の版・評価・操作) を読む。
/// ダウンロードは前回分との差分、保存した本文、一節の確認結果、項目を確かめられる。
/// </summary>
public sealed class HistoryTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _store = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    private readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly ListView _list = Ui.List(("日時", 130), ("対象", 260), ("結果", 70), ("要約", 520), ("操作者", 90));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly Label _where = Ui.Label("");
    private List<DownloadRecord> _downloads = [];

    public HistoryTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _store.Items.AddRange(["ファイル", "SQL Server"]);
        _store.SelectedIndex = state.Settings.HistoryView == "Sql" ? 1 : 0;
        _kind.Items.AddRange(["ダウンロード", "定義の版", "セキュリティ評価", "操作"]);
        _kind.SelectedIndex = 0;
        _kind.SelectedIndexChanged += (_, _) => _source.Enabled = _kind.SelectedIndex == 0;
        _list.SelectedIndexChanged += async (_, _) => await ShowDetailAsync();
        _list.DoubleClick += async (_, _) => await CompareAsync();

        var buttons = Ui.Bar(
            Ui.Button("前回と比べる", async (_, _) => await CompareAsync()),
            Ui.Button("保存した本文を開く", async (_, _) => await OpenContentAsync()),
            Ui.Button("項目・一節の結果を一覧", async (_, _) => await ShowItemsAsync()),
            Ui.Button("この版の定義を書き出す", async (_, _) => await ExportDefinitionAsync()),
            Ui.Button("データフォルダを開く", (_, _) =>
            {
                Directory.CreateDirectory(_state.DataRoot);
                Ui.Open(_state.DataRoot);
            }));
        var detailPanel = new Panel { Dock = DockStyle.Fill };
        detailPanel.Controls.Add(_detail);
        detailPanel.Controls.Add(buttons);

        var split = Ui.Split(Orientation.Horizontal, 0.58f);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(detailPanel);
        Controls.Add(split);
        Controls.Add(Ui.Bar(Ui.Label("保存先"), _store, Ui.Label("種類"), _kind, Ui.Label("情報源"), _source,
            Ui.Button("読み込む", async (_, _) => await LoadAsync()), _where));
        _state.DefinitionChanged += FillSources;
        FillSources();
    }

    private StoreKind Kind => _store.SelectedIndex == 1 ? StoreKind.Sql : StoreKind.File;

    private void FillSources()
    {
        _source.Items.Clear();
        _source.Items.Add("(すべて)");
        foreach (var s in _state.Definition.Sources.Concat(Analyzer.PageSources(_state.Definition))) _source.Items.Add(new SourceItem(s.Id, s.Name));
        _source.SelectedIndex = 0;
    }

    private sealed record SourceItem(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>画面を開いたときに一度だけ、ファイルの履歴を読む (SQL Server は「読み込む」を押したときだけ)。</summary>
    public async Task LoadFileHistoryOnceAsync()
    {
        if (Kind == StoreKind.File && _list.Items.Count == 0) await LoadAsync();
    }

    public async Task LoadAsync()
    {
        var store = _state.Store(Kind);
        _where.Text = $"{StoreNames.Name(Kind)}: {store.Location}";
        _list.BeginUpdate();
        _list.Items.Clear();
        _downloads = [];
        try
        {
            Cursor = Cursors.WaitCursor;
            if (Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            switch (_kind.SelectedIndex)
            {
                case 0:
                    var sid = (_source.SelectedItem as SourceItem)?.Id;
                    _downloads = await store.ListDownloadsAsync(sid, 2000);
                    foreach (var r in _downloads)
                    {
                        var item = new ListViewItem([r.FetchedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), r.SourceName, r.Change, r.Error ?? r.Summary, r.Operator])
                        {
                            Tag = r,
                            UseItemStyleForSubItems = false,
                        };
                        item.SubItems[2].BackColor = r.Change switch { "変化なし" => Ui.OkBack, "変化あり" or "初回" => Ui.CondBack, _ => Ui.NgBack };
                        _list.Items.Add(item);
                    }
                    break;
                case 1:
                    foreach (var v in await store.ListDefinitionVersionsAsync())
                        _list.Items.Add(new ListViewItem([v.AppliedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), $"v{v.Version} {v.Action}", v.Action, v.Reason + " / " + v.Summary.Split('\n')[0], v.Operator]) { Tag = v });
                    break;
                case 2:
                    foreach (var a in await store.ListAssessmentsAsync())
                        _list.Items.Add(new ListViewItem([a.SavedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), a.PatternName, $"{a.Score}/{a.MaxScore}", $"必須の未実施 {a.MissingRequired} 件 ・ {a.Note}", a.Operator]) { Tag = a });
                    break;
                default:
                    foreach (var o in await store.ListOperationsAsync(2000))
                        _list.Items.Add(new ListViewItem([o.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), o.Action, "", o.Detail, o.Operator]) { Tag = o });
                    break;
            }
            _detail.Text = $"{_list.Items.Count} 件";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _detail.Text = $"{StoreNames.Name(Kind)} を読めませんでした: {ex.Message}";
        }
        finally
        {
            _list.EndUpdate();
            Cursor = Cursors.Default;
        }
    }

    private object? Selected => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag : null;

    private async Task ShowDetailAsync()
    {
        var sb = new StringBuilder();
        switch (Selected)
        {
            case DownloadRecord r:
                sb.AppendLine($"【{r.SourceName}】 {r.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} ・ {r.Change} ・ 保存先 {StoreNames.Name(r.Store)} (鍵 {r.Key})");
                sb.AppendLine($"URL: {r.Url}");
                sb.AppendLine($"HTTP {r.HttpStatus} ・ {r.ContentType} ・ {r.Bytes:#,0} バイト ・ 定義 v{r.DefinitionVersion} ・ {r.Operator}@{r.Machine}");
                sb.AppendLine($"SHA-256: {r.Sha256}");
                sb.AppendLine($"前回:    {r.PrevSha256 ?? "(なし)"}");
                if (r.ContentPath is not null) sb.AppendLine($"本文: {Path.Combine(_state.DataRoot, r.ContentPath)}");
                sb.AppendLine().AppendLine(r.Error ?? r.Summary);
                if (r.FactTotal > 0)
                {
                    sb.AppendLine().AppendLine($"一節の確認: {r.FactTotal - r.FactMissing}/{r.FactTotal} 一致");
                    try
                    {
                        foreach (var c in (await _state.Store(r.Store).LoadFactChecksAsync(r)).Where(c => !c.Found))
                        {
                            var f = _state.Definition.Fact(c.FactId);
                            sb.AppendLine($"× [{c.FactId}] {f?.Ja}").AppendLine($"   一節: \"{f?.Anchor}\"");
                            foreach (var n in c.Nearest) sb.AppendLine("   近い行: " + n);
                        }
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        sb.AppendLine("確認結果を読めませんでした: " + ex.Message);
                    }
                }
                break;
            case DefinitionVersionRecord v:
                sb.AppendLine($"v{v.Version} ・ {v.Action} ・ {v.AppliedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} ・ {v.Operator}");
                sb.AppendLine("理由: " + v.Reason);
                sb.AppendLine("SHA-256: " + v.Sha256);
                sb.AppendLine().AppendLine(v.Summary);
                break;
            case AssessmentRecord a:
                sb.AppendLine($"{a.PatternName} ・ {a.Score}/{a.MaxScore} 点 ・ 必須の未実施 {a.MissingRequired} 件 ・ {a.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm} {a.Operator}");
                sb.AppendLine("メモ: " + a.Note);
                sb.AppendLine("実施済み: " + string.Join(", ", a.Checked));
                break;
            case OperationRecord o:
                sb.AppendLine($"{o.At.ToLocalTime():yyyy-MM-dd HH:mm:ss} {o.Action} ・ {o.Operator}@{o.Machine}");
                sb.AppendLine(o.Detail);
                break;
        }
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private async Task CompareAsync()
    {
        if (Selected is not DownloadRecord r || !r.Succeeded) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.Store(r.Store);
            var older = _downloads.Where(d => d.SourceId == r.SourceId && d.Succeeded && d.FetchedAt < r.FetchedAt).OrderByDescending(d => d.FetchedAt).FirstOrDefault()
                        ?? (await store.ListDownloadsAsync(r.SourceId, 2000)).Where(d => d.Succeeded && d.FetchedAt < r.FetchedAt).OrderByDescending(d => d.FetchedAt).FirstOrDefault();
            if (older is null)
            {
                Ui.Info(this, "前回と比べる", "この保存先には、これより前の取得がありません。");
                return;
            }
            var a = await store.LoadContentAsync(older);
            var b = await store.LoadContentAsync(r);
            if (a is null || b is null)
            {
                Ui.Info(this, "前回と比べる", "本文が残っていません。");
                return;
            }
            var oldText = DownloadService.ComparableText(r.SourceKind, a);
            var newText = DownloadService.ComparableText(r.SourceKind, b);
            DiffDialog.Show(this, $"{r.SourceName}: {older.FetchedAt.ToLocalTime():MM/dd HH:mm} → {r.FetchedAt.ToLocalTime():MM/dd HH:mm}", oldText, newText);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "比べられませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task OpenContentAsync()
    {
        if (Selected is not DownloadRecord r) return;
        if (r.Store == StoreKind.File && r.ContentPath is not null)
        {
            var p = Path.Combine(_state.DataRoot, r.ContentPath);
            if (File.Exists(p)) Ui.Open(Path.GetDirectoryName(p)!);
            return;
        }
        try
        {
            var b = await _state.Store(r.Store).LoadContentAsync(r);
            if (b is null) return;
            TextDialog.Show(this, $"{r.SourceName} (SQL Server 鍵 {r.Key})", DownloadService.ComparableText(r.SourceKind, b), mono: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "本文を読めませんでした", ex);
        }
    }

    private async Task ShowItemsAsync()
    {
        if (Selected is not DownloadRecord r) return;
        try
        {
            var store = _state.Store(r.Store);
            var sb = new StringBuilder();
            var items = await store.LoadItemsAsync(r);
            sb.AppendLine($"保存した項目 {items.Count} 件 (新着か、方式・検索語に関係するもの)");
            foreach (var i in items)
                sb.AppendLine($"{(i.IsNew ? "[新] " : "")}{i.Published?.ToLocalTime():yyyy-MM-dd} {i.Title} {i.Severity} → {string.Join(",", i.MatchedPatterns)} ({string.Join(",", i.MatchedKeywords)})\n    {i.Link}");
            var checks = await store.LoadFactChecksAsync(r);
            if (checks.Count > 0)
            {
                sb.AppendLine().AppendLine($"一節の確認 {checks.Count} 件");
                foreach (var c in checks) sb.AppendLine($"{(c.Found ? "○" : "×")} {c.FactId} ({c.PatternId})");
            }
            TextDialog.Show(this, $"{r.SourceName} {r.FetchedAt.ToLocalTime():yyyy-MM-dd HH:mm}", sb.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "読めませんでした", ex);
        }
    }

    private async Task ExportDefinitionAsync()
    {
        if (Selected is not DefinitionVersionRecord v) return;
        try
        {
            var json = await _state.Store(Kind).LoadDefinitionJsonAsync(v);
            if (json is null) return;
            using var dlg = new SaveFileDialog { Filter = "定義 (JSON)|*.json", FileName = $"definitions_v{v.Version}.json" };
            if (dlg.ShowDialog(this) == DialogResult.OK) await File.WriteAllTextAsync(dlg.FileName, json, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "書き出せませんでした", ex);
        }
    }
}
