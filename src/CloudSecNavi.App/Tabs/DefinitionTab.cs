using System.Text;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App.Tabs;

/// <summary>
/// ⑧定義: 定義の更新はここで手動で行う。
/// ・定義ファイル (JSON) の取り込み (検査 → 違いの確認 → 適用)
/// ・公式ページで一節が見つからなかった裏付けの確認 (確認済みにする / 一節を直す)
/// ・情報源 (取りに行く先) の編集
/// ・前の版に戻す / 埋め込みの版に戻す / 書き出す
/// 版を変えるたびに、ファイルの履歴へ必ず、SQL Server へは「SQL Server にも記録」がオンのとき記録する。
/// </summary>
public sealed class DefinitionTab : UserControl
{
    private readonly AppState _state;
    private readonly Label _info = new() { AutoSize = true, Font = Ui.Bold, Margin = new Padding(8, 8, 8, 4) };
    private readonly ListView _facts = Ui.List(("状態", 150), ("id", 150), ("方式", 180), ("内容", 360), ("公式の一節", 420));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly CheckBox _alsoSql = new() { Text = "SQL Server にも記録", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };

    public DefinitionTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _filter.Items.AddRange(["要確認だけ", "不一致 (確認済み含む)", "すべての裏付け"]);
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => FillFacts();
        _facts.SelectedIndexChanged += (_, _) => ShowFact();

        var bar1 = Ui.Bar(
            Ui.Button("定義ファイルを取り込む…", async (_, _) => await ImportAsync()),
            Ui.Button("現在の定義を書き出す…", (_, _) => Export()),
            Ui.Button("情報源を編集…", async (_, _) => await EditSourcesAsync()),
            Ui.Button("前の版に戻す…", async (_, _) => await RollbackAsync()),
            Ui.Button("埋め込みの版に戻す", async (_, _) => await ResetAsync()),
            Ui.Button("調査で確かめきれなかったこと", (_, _) => TextDialog.Show(this, $"事前調査のメモ ({_state.Definition.ResearchNotes.Count} 件)",
                _state.Definition.ResearchNotes.Count == 0 ? "なし" : string.Join("\n\n", _state.Definition.ResearchNotes.Select(n => "・" + n)))),
            _alsoSql);
        var bar2 = Ui.Bar(
            Ui.Label("公式ページの裏付け"), _filter,
            Ui.Button("確認済みにする (定義はこのまま)", (_, _) => Acknowledge()),
            Ui.Button("一節・内容を直す…", async (_, _) => await EditFactAsync()),
            Ui.Button("出典ページを開く", (_, _) =>
            {
                if (SelectedFact() is { } f) Ui.Open(f.Url);
            }));
        var head = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        head.Controls.Add(_info);

        var split = Ui.Split(Orientation.Horizontal, 0.6f);
        split.Panel1.Controls.Add(_facts);
        split.Panel2.Controls.Add(_detail);
        Controls.Add(split);
        Controls.Add(bar2);
        Controls.Add(head);
        Controls.Add(bar1);

        _state.DefinitionChanged += Refresh;
        _state.FactsChanged += Refresh;
        Refresh();
    }

    public override void Refresh()
    {
        base.Refresh();
        var d = _state.Definition;
        var check = DefinitionValidator.Validate(d);
        var review = d.AllFacts.Count(f => _state.Facts.NeedsReview(f.Id));
        _info.Text = $"定義 v{d.Version} ({(_state.Definitions.UsingBundled ? "埋め込みの版" : "取り込み済み: " + _state.Definitions.CurrentPath)}) ・ 公式確認 {d.CapturedAt} ・ "
                     + $"方式 {d.Patterns.Count} ・ 裏付け {d.AllFacts.Count()} ・ 公式ページ {d.FactUrls.Count()} ・ 情報源 {d.Sources.Count} ・ 要確認 {review} 件"
                     + (check.Warnings.Count > 0 ? $" ・ 警告 {check.Warnings.Count}" : "")
                     + (_state.Definitions.LoadWarning is { } w ? "\n" + w : "")
                     + (d.Note.Length > 0 ? "\nこの版: " + d.Note : "");
        _info.ForeColor = review > 0 || _state.Definitions.LoadWarning is not null ? Ui.Ng : SystemColors.ControlText;
        FillFacts();
    }

    private void FillFacts()
    {
        var d = _state.Definition;
        var rows = d.Patterns.SelectMany(p => p.Facts.Select(f => (Pattern: p.Name, Fact: f))).Concat(d.Facts.Select(f => (Pattern: "(共通)", Fact: f)));
        rows = _filter.SelectedIndex switch
        {
            0 => rows.Where(r => _state.Facts.NeedsReview(r.Fact.Id)),
            1 => rows.Where(r => _state.Facts.Facts.TryGetValue(r.Fact.Id, out var e) && !e.Found),
            _ => rows,
        };
        _facts.BeginUpdate();
        _facts.Items.Clear();
        foreach (var (pat, f) in rows)
        {
            var item = new ListViewItem([_state.Facts.StatusText(f.Id), f.Id, pat, f.Ja, f.Anchor]) { Tag = f, UseItemStyleForSubItems = false };
            if (_state.Facts.NeedsReview(f.Id)) item.SubItems[0].BackColor = Ui.NgBack;
            _facts.Items.Add(item);
        }
        _facts.EndUpdate();
        if (_facts.Items.Count == 0)
            _detail.Text = _filter.SelectedIndex == 0
                ? "要確認の裏付けはありません。\r\n「情報の手動更新」タブで「公式ページ (裏付け)」をダウンロードすると、定義の一節が公式ページにまだ載っているかを確かめます。"
                : "";
    }

    private FactDef? SelectedFact() => _facts.SelectedItems.Count == 1 ? _facts.SelectedItems[0].Tag as FactDef : null;

    private void ShowFact()
    {
        var f = SelectedFact();
        if (f is null) return;
        var sb = new StringBuilder();
        sb.AppendLine($"[{f.Id}] {_state.Facts.StatusText(f.Id)}");
        sb.AppendLine(f.Url);
        sb.AppendLine("内容: " + f.Ja);
        sb.AppendLine("一節: \"" + f.Anchor + "\"");
        if (_state.Facts.Facts.TryGetValue(f.Id, out var e) && !e.Found)
        {
            sb.AppendLine().AppendLine($"■ {e.CheckedAt.ToLocalTime():yyyy-MM-dd HH:mm} の取得 ({e.Store}) で一節が見つからなかった。近い行:");
            foreach (var n in e.Nearest) sb.AppendLine("・" + n);
            if (e.Nearest.Count == 0) sb.AppendLine("(近い行なし。ページが移動・削除された可能性)");
        }
        var users = Users(f.Id).ToList();
        if (users.Count > 0)
        {
            sb.AppendLine().AppendLine("■ この裏付けを使っている箇所");
            foreach (var u in users) sb.AppendLine("・" + u);
        }
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }

    private IEnumerable<string> Users(string factId)
    {
        var d = _state.Definition;
        foreach (var p in d.Patterns)
        {
            foreach (var s in p.Devices.Where(x => x.FactRef == factId)) yield return $"{p.Name} / 端末 {s.Device}: {s.Support} {s.Note}";
            foreach (var c in p.Controls.Where(x => x.FactRef == factId)) yield return $"{p.Name} / 対策: {c.Title}";
            foreach (var l in p.Logs.Where(x => x.FactRef == factId)) yield return $"{p.Name} / ログ: {l.Name}";
            foreach (var b in p.BuildSteps.Where(x => x.FactRef == factId)) yield return $"{p.Name} / 手順 {b.No}: {b.Title}";
            foreach (var l in p.Limits.Where(x => x.FactRef == factId)) yield return $"{p.Name} / 制約: {l.Text}";
        }
        foreach (var c in d.PlatformControls.Where(x => x.FactRef == factId)) yield return $"{c.Cloud} 共通の対策: {c.Title}";
        foreach (var l in d.PlatformLogs.Where(x => x.FactRef == factId)) yield return $"{l.Cloud} 共通のログ: {l.Name}";
    }

    private void Acknowledge()
    {
        var f = SelectedFact();
        if (f is null || !_state.Facts.Facts.TryGetValue(f.Id, out var e) || e.Found) return;
        e.AcknowledgedAt = DateTimeOffset.Now;
        _state.SaveFacts();
        _ = LogBothAsync("裏付けを確認済みにした", $"{f.Id} ({f.Url})");
    }

    private async Task LogBothAsync(string action, string detail)
    {
        var rec = new OperationRecord { At = DateTimeOffset.Now, Operator = _state.Settings.EffectiveOperator, Machine = Environment.MachineName, Action = action, Detail = detail };
        await _state.FileStore.LogAsync(rec);
        if (_alsoSql.Checked)
        {
            try
            {
                var sql = _state.SqlStore;
                await sql.EnsureReadyAsync();
                await sql.LogAsync(rec);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Ui.Error(this, "SQL Server に記録できませんでした", ex);
            }
        }
    }

    /// <summary>新しい定義を適用する (違いを見せて確認してから)。</summary>
    private async Task<bool> ApplyAsync(Definition next, string action, string reason, bool confirm = true)
    {
        var check = DefinitionValidator.Validate(next);
        if (!check.Ok)
        {
            TextDialog.Show(this, "定義に誤りがあるため取り込めません", string.Join("\n", check.Errors));
            return false;
        }
        var diff = DefinitionDiff.Compute(_state.Definition, next);
        if (confirm)
        {
            var text = new StringBuilder();
            text.AppendLine($"v{_state.Definition.Version} → v{_state.Definition.Version + 1} ({action})");
            text.AppendLine(diff.IsEmpty ? "内容の違いはありません。" : string.Join("\n", diff.Lines().Take(40)));
            if (check.Warnings.Count > 0) text.AppendLine().AppendLine($"警告 {check.Warnings.Count} 件 (取り込みは可能): " + string.Join(" / ", check.Warnings.Take(5)));
            text.AppendLine().AppendLine("記録先: ファイル" + (_alsoSql.Checked ? " と SQL Server" : ""));
            if (!Ui.Confirm(this, "定義の更新", text.ToString())) return false;
        }
        try
        {
            Cursor = Cursors.WaitCursor;
            var result = await _state.Definitions.ApplyAsync(_state.Definition, next, action, reason, _state.Settings.EffectiveOperator,
                _state.FileStore, _alsoSql.Checked ? _state.SqlStore : null);
            _state.ReplaceDefinition(result.Definition);
            if (result.StoreErrors.Count > 0)
                Ui.Info(this, "定義の更新", "定義は更新し、ファイルに記録しました。ただし次の記録に失敗しました:\n" + string.Join("\n", result.StoreErrors));
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "定義を更新できませんでした", ex);
            return false;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task ImportAsync()
    {
        using var dlg = new OpenFileDialog { Filter = "定義 (JSON)|*.json|すべて|*.*", Title = "取り込む定義ファイル" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        Definition next;
        try
        {
            next = Definition.Parse(await File.ReadAllTextAsync(dlg.FileName));
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or IOException)
        {
            Ui.Error(this, "定義ファイルを読めませんでした", ex);
            return;
        }
        var reason = Prompt.Show(this, "定義の取り込み", "取り込む理由 (履歴に残る)", Path.GetFileName(dlg.FileName));
        if (reason is null) return;
        await ApplyAsync(next, "取り込み", reason);
    }

    private void Export()
    {
        using var dlg = new SaveFileDialog { Filter = "定義 (JSON)|*.json", FileName = $"definitions_v{_state.Definition.Version}.json" };
        if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllText(dlg.FileName, _state.Definition.ToJson(), new UTF8Encoding(false));
    }

    private async Task EditFactAsync()
    {
        var f = SelectedFact();
        if (f is null) return;
        _state.Facts.Facts.TryGetValue(f.Id, out var e);
        var hint = e is { Found: false, Nearest.Count: > 0 } ? "\n候補 (近い行): " + e.Nearest[0] : "";
        var anchor = Prompt.Show(this, $"一節を直す [{f.Id}]", "公式ページ本文にそのまま載っている英文の一節 (8〜25 語)。" + hint, f.Anchor, multiline: true);
        if (anchor is null) return;
        var ja = Prompt.Show(this, $"内容を直す [{f.Id}]", "この一節が述べていること (日本語)", f.Ja, multiline: true);
        if (ja is null) return;
        var url = Prompt.Show(this, $"出典 URL [{f.Id}]", "出典ページの URL (https)", f.Url);
        if (url is null) return;
        var next = _state.Definition.Clone();
        var target = next.AllFacts.First(x => x.Id == f.Id);
        target.Anchor = anchor.Trim();
        target.Ja = ja.Trim();
        target.Url = url.Trim();
        if (await ApplyAsync(next, "一節の更新", $"{f.Id} を公式ページの現行の記述に合わせた"))
        {
            // 直した一節は次の手動ダウンロードで改めて確かめる
            _state.Facts.Facts.Remove(f.Id);
            _state.SaveFacts();
        }
    }

    private async Task EditSourcesAsync()
    {
        var next = _state.Definition.Clone();
        if (!SourceEditor.Edit(this, next)) return;
        var reason = Prompt.Show(this, "情報源の編集", "変更の理由 (履歴に残る)", "情報源の見直し");
        if (reason is null) return;
        await ApplyAsync(next, "情報源の編集", reason);
    }

    private async Task RollbackAsync()
    {
        var store = _alsoSql.Checked ? (IHistoryStore)_state.SqlStore : _state.FileStore;
        List<DefinitionVersionRecord> versions;
        try
        {
            if (store.Kind == StoreKind.Sql) await store.EnsureReadyAsync();
            versions = await store.ListDefinitionVersionsAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "履歴を読めませんでした", ex);
            return;
        }
        if (versions.Count == 0)
        {
            Ui.Info(this, "前の版に戻す", $"{StoreNames.Name(store.Kind)} に定義の版の履歴がありません。");
            return;
        }
        var pick = Picker.Pick(this, $"戻す版を選ぶ ({StoreNames.Name(store.Kind)} の履歴)",
            versions.Select(v => $"v{v.Version}  {v.AppliedAt.ToLocalTime():yyyy-MM-dd HH:mm}  {v.Action}  {v.Reason}").ToList());
        if (pick < 0) return;
        var json = await store.LoadDefinitionJsonAsync(versions[pick]);
        if (json is null) return;
        await ApplyAsync(Definition.Parse(json), "元に戻す", $"v{versions[pick].Version} ({versions[pick].AppliedAt.ToLocalTime():yyyy-MM-dd HH:mm}) の内容に戻した");
    }

    private async Task ResetAsync() =>
        await ApplyAsync(Definition.Bundled(), "元に戻す", "埋め込みの定義 (事前調査の版) に戻した");
}

/// <summary>一覧から 1 つ選ぶ小窓。キャンセルなら -1。</summary>
public static class Picker
{
    public static int Pick(IWin32Window owner, string title, IReadOnlyList<string> items)
    {
        using var f = new Form { Text = title, StartPosition = FormStartPosition.CenterParent, Width = 760, Height = 480, Font = Ui.Base };
        var lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        lb.Items.AddRange(items.Cast<object>().ToArray());
        if (lb.Items.Count > 0) lb.SelectedIndex = 0;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.Add(new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 90 });
        bar.Controls.Add(new Button { Text = "選ぶ", DialogResult = DialogResult.OK, Width = 90 });
        lb.DoubleClick += (_, _) => f.DialogResult = DialogResult.OK;
        f.Controls.Add(lb);
        f.Controls.Add(bar);
        return f.ShowDialog(owner) == DialogResult.OK ? lb.SelectedIndex : -1;
    }
}

/// <summary>情報源の一覧を表で編集する窓。</summary>
public static class SourceEditor
{
    public static bool Edit(IWin32Window owner, Definition def)
    {
        using var f = new Form { Text = "情報源の編集 (手動で取りに行く先)", StartPosition = FormStartPosition.CenterParent, Width = 1200, Height = 640, Font = Ui.Base };
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = true,
            AllowUserToDeleteRows = true,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
            Font = Ui.Base,
        };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "enabled", HeaderText = "使う", Width = 44 });
        grid.Columns.Add("id", "id");
        grid.Columns.Add("name", "名前");
        var kind = new DataGridViewComboBoxColumn { Name = "kind", HeaderText = "種類", Width = 130 };
        kind.Items.AddRange(DefinitionValidator.SourceKinds.Cast<object>().ToArray());
        grid.Columns.Add(kind);
        grid.Columns.Add("url", "URL");
        grid.Columns.Add("publisher", "発行元");
        grid.Columns.Add("trust", "信頼の根拠");
        var cloud = new DataGridViewComboBoxColumn { Name = "cloud", HeaderText = "クラウド", Width = 70 };
        cloud.Items.AddRange("共通", "AWS", "Azure");
        grid.Columns.Add(cloud);
        grid.Columns.Add("keywords", "絞り込む語 (カンマ区切り。空なら全件)");
        grid.Columns["id"]!.Width = 140;
        grid.Columns["name"]!.Width = 200;
        grid.Columns["url"]!.Width = 300;
        grid.Columns["keywords"]!.Width = 300;
        foreach (var s in def.Sources)
            grid.Rows.Add(s.Enabled, s.Id, s.Name, s.Kind, s.Url, s.Publisher, s.Trust, s.Cloud, string.Join(", ", s.Keywords));

        var nvd = new TextBox { Dock = DockStyle.Bottom, Text = string.Join(", ", def.NvdKeywords), Height = 26 };
        var nvdLabel = new Label { Dock = DockStyle.Bottom, Text = "NVD を検索する語 (カンマ区切り)", Height = 20, Padding = new Padding(4, 4, 0, 0) };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        bar.Controls.Add(new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Width = 90 });
        bar.Controls.Add(new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 });
        f.Controls.Add(grid);
        f.Controls.Add(nvdLabel);
        f.Controls.Add(nvd);
        f.Controls.Add(bar);
        if (f.ShowDialog(owner) != DialogResult.OK) return false;

        var old = def.Sources.ToDictionary(s => s.Id);
        var list = new List<SourceDef>();
        foreach (DataGridViewRow r in grid.Rows)
        {
            if (r.IsNewRow) continue;
            string V(string c) => Convert.ToString(r.Cells[c].Value)?.Trim() ?? "";
            var id = V("id");
            if (id.Length == 0) continue;
            var s = old.TryGetValue(id, out var o) ? o : new SourceDef { Id = id };
            s.Enabled = r.Cells["enabled"].Value is true;
            s.Name = V("name");
            s.Kind = V("kind").Length == 0 ? "rss" : V("kind");
            s.Url = V("url");
            s.Publisher = V("publisher");
            s.Trust = V("trust");
            s.Cloud = V("cloud").Length == 0 ? "共通" : V("cloud");
            s.Keywords = V("keywords").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            list.Add(s);
        }
        def.Sources = list;
        def.NvdKeywords = nvd.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        return true;
    }
}
