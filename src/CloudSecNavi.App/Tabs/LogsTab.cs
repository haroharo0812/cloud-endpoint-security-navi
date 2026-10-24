using System.Text;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.App.Tabs;

/// <summary>
/// ③ログ: 方式ごとに取れるログ (経路上の各箇所 + クラウド共通) を一覧にする。
/// 「調べたいこと」を選ぶと、全方式からそれに答えられるログを探す (インシデント調査の入口)。
/// </summary>
public sealed class LogsTab : UserControl
{
    private readonly AppState _state;
    private readonly ListView _list = Ui.List(("方式", 170), ("ログ", 200), ("出力先", 140), ("既定", 48), ("保持", 160), ("経路上の箇所", 130), ("記録されること", 420));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly ComboBox _question = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, Margin = new Padding(3, 5, 3, 3) };
    private readonly CheckBox _all = new() { Text = "全方式から探す", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };
    private readonly CheckBox _offOnly = new() { Text = "既定で無効のものだけ (要有効化)", AutoSize = true, Margin = new Padding(8, 8, 3, 3) };

    public LogsTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _question.SelectedIndexChanged += (_, _) => Fill();
        _all.CheckedChanged += (_, _) => Fill();
        _offOnly.CheckedChanged += (_, _) => Fill();
        _list.SelectedIndexChanged += (_, _) => ShowDetail();

        var split = Ui.Split(Orientation.Horizontal, 0.62f);
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_detail);
        Controls.Add(split);
        Controls.Add(Ui.Bar(Ui.Label("方式"), Ui.PatternCombo(state), Ui.Label("調べたいこと"), _question, _all, _offOnly));

        _state.SelectionChanged += Fill;
        _state.DefinitionChanged += () =>
        {
            FillQuestions();
            Fill();
        };
        FillQuestions();
        Fill();
    }

    private IEnumerable<(Pattern? Pattern, LogDef Log)> AllLogs() =>
        _state.Definition.Patterns.SelectMany(p => p.Logs.Select(l => ((Pattern?)p, l)))
            .Concat(_state.Definition.PlatformLogs.Select(l => ((Pattern?)null, l)));

    private void FillQuestions()
    {
        var keep = _question.SelectedItem as string;
        _question.Items.Clear();
        _question.Items.Add("(すべて)");
        foreach (var q in AllLogs().SelectMany(x => x.Log.Answers).Distinct().OrderBy(q => q, StringComparer.CurrentCulture)) _question.Items.Add(q);
        _question.SelectedItem = keep is not null && _question.Items.Contains(keep) ? keep : "(すべて)";
    }

    private void Fill()
    {
        var p = _state.Pattern;
        var q = _question.SelectedIndex <= 0 ? null : (string)_question.SelectedItem!;
        IEnumerable<(Pattern? Pattern, LogDef Log)> rows = _all.Checked || p is null
            ? AllLogs()
            : p.Logs.Select(l => ((Pattern?)p, l)).Concat(_state.Definition.PlatformLogs.Where(l => l.Cloud == p.Cloud).Select(l => ((Pattern?)null, l)));
        if (q is not null) rows = rows.Where(r => r.Log.Answers.Contains(q));
        if (_offOnly.Checked) rows = rows.Where(r => r.Log.DefaultOn == false);

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var (pat, l) in rows)
        {
            var hop = pat?.Hop(l.Hop)?.Name ?? "";
            var on = l.DefaultOn switch { true => "有効", false => "無効", _ => "不明" };
            var item = new ListViewItem([pat?.Name ?? $"{l.Cloud} 共通", l.Name, l.Service, on, l.Retention, hop, l.Records])
            {
                Tag = (pat, l),
                ToolTipText = string.Join(" / ", l.Answers),
                UseItemStyleForSubItems = false,
            };
            item.SubItems[3].ForeColor = l.DefaultOn == false ? Ui.Ng : l.DefaultOn == true ? Ui.Ok : Ui.Muted;
            if (_state.Facts.NeedsReview(l.FactRef)) item.SubItems[1].BackColor = Ui.NgBack;
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        ShowDetail();
    }

    private void ShowDetail()
    {
        if (_list.SelectedItems.Count != 1)
        {
            var p = _state.Pattern;
            var sb = new StringBuilder();
            sb.AppendLine("ログを選ぶと、記録される項目・有効化の方法・保持期間・答えられる問いを表示します。");
            sb.AppendLine("「調べたいこと」を選ぶと、それに答えられるログだけに絞ります (全方式から探す場合はチェック)。");
            if (p is not null)
            {
                var off = p.Logs.Count(l => l.DefaultOn == false);
                sb.AppendLine().AppendLine($"{p.Name}: ログ {p.Logs.Count} 件 (既定で無効 {off} 件 = 構築時に有効化が要る)");
            }
            _detail.Text = sb.ToString().Replace("\n", "\r\n");
            return;
        }
        var (pat, l) = ((Pattern?, LogDef))_list.SelectedItems[0].Tag!;
        var t = new StringBuilder();
        t.AppendLine($"【{l.Name}】 {(pat?.Name ?? l.Cloud + " 共通")} ・ 出力先: {l.Service}");
        t.AppendLine("記録されること: " + l.Records);
        t.AppendLine("有効化: " + l.Enable);
        t.AppendLine($"既定: {(l.DefaultOn switch { true => "有効", false => "無効 (有効化が必要)", _ => "不明" })} ・ 保持: {l.Retention}");
        if (l.Answers.Count > 0)
        {
            t.AppendLine().AppendLine("■ このログで答えられる問い");
            foreach (var a in l.Answers) t.AppendLine("・" + a);
        }
        var f = _state.Definition.Fact(l.FactRef);
        if (f is not null) t.AppendLine().AppendLine($"出典 [{f.Id}] {_state.Facts.StatusText(f.Id)}").AppendLine(f.Ja).AppendLine(f.Url);
        _detail.Text = t.ToString().Replace("\n", "\r\n");
    }
}
