using System.Text;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.App.Tabs;

/// <summary>⑤端末別比較: 方式 × 端末の可否を一覧にし、AWS と Azure を並べて比べる。セルを選ぶと条件が出る。</summary>
public sealed class DeviceMatrixTab : UserControl
{
    private readonly AppState _state;
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        MultiSelect = false,
        BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.None,
        Font = Ui.Base,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
    };
    private readonly TextBox _detail = Ui.ReadOnlyText();

    public DeviceMatrixTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _grid.RowTemplate.Height = 24;
        _grid.CellEnter += (_, e) => ShowDetail(e.RowIndex, e.ColumnIndex);
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is Pattern p)
            {
                var dev = e.ColumnIndex >= 3 ? (string?)_grid.Columns[e.ColumnIndex].Tag : _state.DeviceId;
                _state.Select(p.Id, dev);
                OpenPatternTab?.Invoke();
            }
        };
        var split = Ui.Split(Orientation.Horizontal, 0.7f);
        split.Panel1.Controls.Add(_grid);
        split.Panel2.Controls.Add(_detail);
        Controls.Add(split);
        Controls.Add(Ui.Bar(Ui.Label("○ 可　△ 条件付き　× 不可　－ 対象外 (その方式の想定外)。セルを選ぶと条件、ダブルクリックでその端末の図解へ")));
        _state.DefinitionChanged += Fill;
        Fill();
    }

    /// <summary>ダブルクリックで「方式と図解」へ移るときに呼ぶ。</summary>
    public event Action? OpenPatternTab;

    private void Fill()
    {
        _grid.Columns.Clear();
        _grid.Rows.Clear();
        _grid.Columns.Add("cloud", "クラウド");
        _grid.Columns.Add("cat", "区分");
        _grid.Columns.Add("name", "方式");
        _grid.Columns[0].Width = 60;
        _grid.Columns[1].Width = 130;
        _grid.Columns[2].Width = 260;
        foreach (var d in _state.Definition.Devices)
        {
            var i = _grid.Columns.Add(d.Id, d.Name);
            _grid.Columns[i].Tag = d.Id;
            _grid.Columns[i].Width = 92;
            _grid.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.Columns[i].HeaderCell.Style.WrapMode = DataGridViewTriState.True;
        }
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        foreach (var p in _state.Definition.Patterns.OrderBy(p => Pattern.CategoryRank(p.Category)).ThenBy(p => p.Cloud))
        {
            var cells = new List<object> { p.Cloud, p.Category, p.Name };
            cells.AddRange(_state.Definition.Devices.Select(d => (object)Ui.SupportMark(p.Support(d.Id)?.Support)));
            var r = _grid.Rows.Add(cells.ToArray());
            _grid.Rows[r].Tag = p;
            for (var c = 0; c < _state.Definition.Devices.Count; c++)
            {
                var s = p.Support(_state.Definition.Devices[c].Id)?.Support;
                var cell = _grid.Rows[r].Cells[c + 3];
                cell.Style.BackColor = Ui.SupportBack(s);
                cell.Style.ForeColor = Ui.SupportFore(s);
                cell.ToolTipText = p.Support(_state.Definition.Devices[c].Id)?.Note ?? "";
            }
        }
    }

    private void ShowDetail(int row, int col)
    {
        if (row < 0 || _grid.Rows[row].Tag is not Pattern p) return;
        var sb = new StringBuilder();
        if (col >= 3 && _grid.Columns[col].Tag is string dev)
        {
            var d = _state.Definition.Device(dev);
            var s = p.Support(dev);
            sb.AppendLine($"【{p.Name}】 × 【{d?.Name}】 : {s?.Support ?? "記載なし"}");
            if (s is not null)
            {
                if (s.Client.Length > 0) sb.AppendLine("使うクライアント: " + s.Client);
                sb.AppendLine(s.Note);
                var f = _state.Definition.Fact(s.FactRef);
                if (f is not null) sb.AppendLine().AppendLine($"出典 [{f.Id}] {_state.Facts.StatusText(f.Id)}").AppendLine(f.Ja).AppendLine(f.Url);
            }
            // 同じ端末で使える、もう一方のクラウドの同じ区分の方式
            var other = _state.Definition.Patterns.Where(x => x.Cloud != p.Cloud && x.Category == p.Category).ToList();
            if (other.Count > 0)
            {
                sb.AppendLine().AppendLine($"■ {other[0].Cloud} の同じ区分 ({p.Category})");
                foreach (var o in other) sb.AppendLine($"・{o.Name}: {o.Support(dev)?.Support ?? "記載なし"} {o.Support(dev)?.Note}");
            }
        }
        else
        {
            sb.AppendLine($"【{p.Name}】 {p.Cloud} ・ {p.Category}");
            sb.AppendLine(p.Summary);
        }
        _detail.Text = sb.ToString().Replace("\n", "\r\n");
    }
}
