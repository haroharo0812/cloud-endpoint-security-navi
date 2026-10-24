using System.Text;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App.Tabs;

/// <summary>
/// ②セキュリティ: 方式の対策 (と、そのクラウド共通の対策) に実施済みの印を付けて評価する。
/// 評価はファイル / SQL Server のどちらかを選んで履歴に保存できる。
/// </summary>
public sealed class SecurityTab : UserControl
{
    private readonly AppState _state;
    private readonly ListView _controls = Ui.List(("水準", 50), ("層", 90), ("対策", 260), ("設定箇所", 220), ("防ぐ脅威", 200), ("公式確認", 120));
    private readonly ListView _threats = Ui.List(("状態", 72), ("脅威", 240), ("影響", 260), ("対策", 300));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly Label _grade = new() { AutoSize = true, Font = Ui.Title, Margin = new Padding(8, 6, 8, 4) };
    private bool _busy;

    public SecurityTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _controls.CheckBoxes = true;
        _controls.ItemChecked += (_, e) =>
        {
            // 1 件ずつ反映する (ハンドル作成時にも各項目について発生するため、一覧全体から作り直すと保存済みの印を消してしまう)
            if (_busy || _state.Pattern is null || e.Item.Tag is not string key) return;
            if (_state.CheckedOf(_state.Pattern.Id).Contains(key) == e.Item.Checked) return;
            _state.SetCheckedOne(_state.Pattern.Id, key, e.Item.Checked);
            Evaluate();
        };
        _controls.SelectedIndexChanged += (_, _) => ShowDetail();

        var bar = Ui.Bar(Ui.Label("方式"), Ui.PatternCombo(state),
            Ui.Button("すべて実施済み", (_, _) => CheckAll(true)),
            Ui.Button("すべて外す", (_, _) => CheckAll(false)),
            Ui.Button("評価をファイルへ保存", async (_, _) => await SaveAsync(StoreKind.File)),
            Ui.Button("評価を SQL Server へ保存", async (_, _) => await SaveAsync(StoreKind.Sql)),
            Ui.Button("評価の履歴", async (_, _) => await HistoryAsync()));

        var gradeBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        gradeBar.Controls.Add(_grade);

        var lower = Ui.Split(Orientation.Vertical, 0.55f);
        var threatPanel = new Panel { Dock = DockStyle.Fill };
        threatPanel.Controls.Add(_threats);
        threatPanel.Controls.Add(new Label { Text = "脅威と対策 (チェック済みの対策で守れているか)", Dock = DockStyle.Top, Height = 22, Font = Ui.Bold, Padding = new Padding(4, 4, 0, 0) });
        lower.Panel1.Controls.Add(threatPanel);
        lower.Panel2.Controls.Add(_detail);

        var split = Ui.Split(Orientation.Horizontal, 0.55f);
        split.Panel1.Controls.Add(_controls);
        split.Panel2.Controls.Add(lower);

        Controls.Add(split);
        Controls.Add(gradeBar);
        Controls.Add(bar);

        _state.SelectionChanged += Fill;
        _state.DefinitionChanged += Fill;
        _state.FactsChanged += Fill;
        Fill();
    }

    private void Fill()
    {
        var p = _state.Pattern;
        _busy = true;
        _controls.BeginUpdate();
        _controls.Items.Clear();
        _controls.Groups.Clear();
        if (p is not null)
        {
            var done = _state.CheckedOf(p.Id);
            foreach (var layer in Assessor.ControlsOf(p, _state.Definition).GroupBy(x => x.Control.Layer))
            {
                var g = new ListViewGroup(layer.Key, layer.Key);
                _controls.Groups.Add(g);
                foreach (var (key, c, platform) in layer.OrderBy(x => x.Control.Level switch { "必須" => 0, "推奨" => 1, _ => 2 }))
                {
                    var item = new ListViewItem([c.Level, c.Layer, c.Title + (platform ? " (共通)" : ""), c.Setting, c.Threat, _state.Facts.StatusText(c.FactRef)], g)
                    {
                        Tag = key,
                        Checked = done.Contains(key),
                        ToolTipText = c.Detail,
                        UseItemStyleForSubItems = false,
                    };
                    item.SubItems[0].ForeColor = c.Level == "必須" ? Ui.Ng : c.Level == "推奨" ? Ui.Cond : Ui.Muted;
                    if (_state.Facts.NeedsReview(c.FactRef)) item.SubItems[5].BackColor = Ui.NgBack;
                    _controls.Items.Add(item);
                }
            }
        }
        _controls.EndUpdate();
        _busy = false;
        Evaluate();
        ShowDetail();
    }

    private void CheckAll(bool on)
    {
        if (_state.Pattern is null) return;
        _busy = true;
        foreach (ListViewItem i in _controls.Items) i.Checked = on;
        _busy = false;
        _state.SetChecked(_state.Pattern.Id, on ? _controls.Items.Cast<ListViewItem>().Select(i => (string)i.Tag!) : []);
        Evaluate();
    }

    private void Evaluate()
    {
        var p = _state.Pattern;
        _threats.BeginUpdate();
        _threats.Items.Clear();
        if (p is null)
        {
            _grade.Text = "";
            _threats.EndUpdate();
            return;
        }
        var r = Assessor.Evaluate(p, _state.Definition, _state.CheckedOf(p.Id));
        _grade.Text = $"評価: {r.Grade}　{r.Score} / {r.MaxScore} 点 ({r.Percent}%)　必須の未実施 {r.MissingRequired} 件　無防備の脅威 {r.Uncovered.Count} 件";
        _grade.ForeColor = r.Grade.StartsWith("要対応", StringComparison.Ordinal) ? Ui.Ng : r.Grade == "良好" ? Ui.Ok : Ui.Cond;
        foreach (var t in p.Threats)
        {
            var state = r.Uncovered.Contains(t) ? "無防備" : r.Partial.Contains(t) ? "一部対策" : "対策済み";
            var item = new ListViewItem([state, t.Name, t.Impact, string.Join("、", t.Mitigations.Select(m => p.Control(m)?.Title ?? m))]) { UseItemStyleForSubItems = false };
            item.SubItems[0].BackColor = state == "無防備" ? Ui.NgBack : state == "一部対策" ? Ui.CondBack : Ui.OkBack;
            item.SubItems[0].ForeColor = state == "無防備" ? Ui.Ng : state == "一部対策" ? Ui.Cond : Ui.Ok;
            _threats.Items.Add(item);
        }
        _threats.EndUpdate();
    }

    private void ShowDetail()
    {
        var p = _state.Pattern;
        if (p is null || _controls.SelectedItems.Count != 1)
        {
            if (p is null) return;
            var r = Assessor.Evaluate(p, _state.Definition, _state.CheckedOf(p.Id));
            var sb = new StringBuilder();
            sb.AppendLine("■ 未実施の対策 (必須 → 推奨 → 任意)");
            foreach (var c in r.Missing) sb.AppendLine($"・[{c.Level}] {c.Title} — {c.Setting}");
            if (r.Missing.Count == 0) sb.AppendLine("なし");
            _detail.Text = sb.ToString().Replace("\n", "\r\n");
            return;
        }
        var key = (string)_controls.SelectedItems[0].Tag!;
        var ctl = Assessor.ControlsOf(p, _state.Definition).First(x => x.Key == key).Control;
        var fact = _state.Definition.Fact(ctl.FactRef);
        var text = new StringBuilder();
        text.AppendLine($"【{ctl.Title}】 {ctl.Level} ・ {ctl.Layer}");
        text.AppendLine(ctl.Detail);
        if (ctl.Setting.Length > 0) text.AppendLine().AppendLine("設定箇所: " + ctl.Setting);
        if (ctl.Threat.Length > 0) text.AppendLine("防ぐ脅威: " + ctl.Threat);
        if (fact is not null)
        {
            text.AppendLine().AppendLine($"出典 [{fact.Id}] {_state.Facts.StatusText(fact.Id)}");
            text.AppendLine(fact.Ja);
            text.AppendLine("\"" + fact.Anchor + "\"");
            text.AppendLine(fact.Url);
        }
        _detail.Text = text.ToString().Replace("\n", "\r\n");
    }

    private async Task SaveAsync(StoreKind kind)
    {
        var p = _state.Pattern;
        if (p is null) return;
        var r = Assessor.Evaluate(p, _state.Definition, _state.CheckedOf(p.Id));
        var note = Prompt.Show(this, "評価の保存", "メモ (任意。例: 本番環境 2026 年 10 月の点検)", "");
        if (note is null) return;
        var rec = new AssessmentRecord
        {
            PatternId = p.Id,
            PatternName = p.Name,
            SavedAt = DateTimeOffset.Now,
            Operator = _state.Settings.EffectiveOperator,
            Score = r.Score,
            MaxScore = r.MaxScore,
            MissingRequired = r.MissingRequired,
            Checked = _state.CheckedOf(p.Id).OrderBy(x => x, StringComparer.Ordinal).ToList(),
            Note = note,
        };
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = _state.Store(kind);
            await store.EnsureReadyAsync();
            await store.SaveAssessmentAsync(rec);
            await store.LogAsync(new OperationRecord { At = rec.SavedAt, Operator = rec.Operator, Machine = Environment.MachineName, Action = "評価の保存", Detail = $"{p.Name} {r.Score}/{r.MaxScore} {r.Grade}" });
            Ui.Info(this, "評価の保存", $"{StoreNames.Name(kind)} に保存しました ({store.Location})。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, $"{StoreNames.Name(kind)} に保存できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task HistoryAsync()
    {
        var p = _state.Pattern;
        if (p is null) return;
        var lines = new StringBuilder();
        foreach (var kind in new[] { StoreKind.File, StoreKind.Sql })
        {
            lines.AppendLine($"■ {StoreNames.Name(kind)}");
            try
            {
                var store = _state.Store(kind);
                if (kind == StoreKind.Sql) await store.EnsureReadyAsync();
                var list = await store.ListAssessmentsAsync(p.Id);
                if (list.Count == 0) lines.AppendLine("  (なし)");
                foreach (var a in list.Take(50))
                    lines.AppendLine($"  {a.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm} {a.Operator}  {a.Score}/{a.MaxScore} 点  必須の未実施 {a.MissingRequired}  {a.Note}");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                lines.AppendLine("  読めませんでした: " + ex.Message);
            }
        }
        TextDialog.Show(this, $"評価の履歴 — {p.Name}", lines.ToString());
    }
}
