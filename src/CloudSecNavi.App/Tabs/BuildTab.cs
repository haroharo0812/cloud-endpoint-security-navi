using System.Text;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.App.Tabs;

/// <summary>④構築手順: 方式の構築手順 (コンソール操作・CLI・そのステップのセキュリティ上の注意) を順に見せる。</summary>
public sealed class BuildTab : UserControl
{
    private readonly AppState _state;
    private readonly ListView _steps = Ui.List(("No", 40), ("手順", 300), ("コンソール", 300), ("セキュリティ上の注意", 400));
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly TextBox _cli = Ui.ReadOnlyText(mono: true);

    public BuildTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _cli.WordWrap = true;
        _steps.SelectedIndexChanged += (_, _) => ShowDetail();

        var cliPanel = new Panel { Dock = DockStyle.Fill };
        cliPanel.Controls.Add(_cli);
        cliPanel.Controls.Add(Ui.Bar(Ui.Label("CLI", bold: true), Ui.Button("CLI をコピー", (_, _) =>
        {
            if (_cli.TextLength > 0) Clipboard.SetText(_cli.Text);
        }), Ui.Label("※ 角括弧やプレースホルダー (例: vpc-xxxx) は環境の値に置き換える")));

        var lower = Ui.Split(Orientation.Vertical, 0.55f);
        lower.Panel1.Controls.Add(_detail);
        lower.Panel2.Controls.Add(cliPanel);
        var split = Ui.Split(Orientation.Horizontal, 0.48f);
        split.Panel1.Controls.Add(_steps);
        split.Panel2.Controls.Add(lower);
        Controls.Add(split);
        Controls.Add(Ui.Bar(Ui.Label("方式"), Ui.PatternCombo(state), Ui.Label("全手順は「方式と図解」の「手順書 (HTML) を出力」で 1 ファイルにできる")));

        _state.SelectionChanged += Fill;
        _state.DefinitionChanged += Fill;
        Fill();
    }

    private void Fill()
    {
        var p = _state.Pattern;
        _steps.BeginUpdate();
        _steps.Items.Clear();
        if (p is not null)
            foreach (var b in p.BuildSteps.OrderBy(b => b.No))
                _steps.Items.Add(new ListViewItem([b.No.ToString(), b.Title, b.Console, b.Security]) { Tag = b, ToolTipText = b.Detail });
        _steps.EndUpdate();
        if (_steps.Items.Count > 0) _steps.Items[0].Selected = true;
        ShowDetail();
    }

    private void ShowDetail()
    {
        if (_steps.SelectedItems.Count != 1 || _steps.SelectedItems[0].Tag is not BuildStep b)
        {
            _detail.Text = _state.Pattern is null ? "" : $"{_state.Pattern.Name}: 手順 {_state.Pattern.BuildSteps.Count} ステップ";
            _cli.Text = "";
            return;
        }
        var sb = new StringBuilder();
        sb.AppendLine($"手順 {b.No}. {b.Title}");
        sb.AppendLine(b.Detail);
        if (b.Console.Length > 0) sb.AppendLine().AppendLine("コンソール: " + b.Console);
        if (b.Security.Length > 0) sb.AppendLine().AppendLine("■ セキュリティ上の注意").AppendLine(b.Security);
        var f = _state.Definition.Fact(b.FactRef);
        if (f is not null) sb.AppendLine().AppendLine($"出典 [{f.Id}] {_state.Facts.StatusText(f.Id)}").AppendLine(f.Ja).AppendLine(f.Url);
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
        _cli.Text = b.Cli.Replace("\r\n", "\n").Replace("\n", "\r\n");
    }
}
