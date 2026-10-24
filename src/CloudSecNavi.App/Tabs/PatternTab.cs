using System.Text;
using CloudSecNavi.App.Controls;
using CloudSecNavi.Core;
using CloudSecNavi.Core.Diagram;
using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Report;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.App.Tabs;

/// <summary>①方式と図解: 方式を選ぶと、端末からクラウドの業務システムまでの経路・対策・ログを図で見せる。</summary>
public sealed class PatternTab : UserControl
{
    private readonly AppState _state;
    private readonly ComboBox _cloud = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly ListView _list = Ui.List(("クラウド", 58), ("方式", 230), ("区分", 120), ("端末", 50));
    private readonly DiagramCanvas _canvas = new();
    private readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White };
    private readonly TextBox _detail = Ui.ReadOnlyText();
    private readonly ListView _devices = Ui.List(("端末", 150), ("可否", 64), ("クライアント", 170), ("条件・制約", 400));
    private readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private string? _hop;

    public PatternTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _cloud.Items.AddRange(["すべて", "AWS", "Azure"]);
        _cloud.SelectedIndex = 0;
        _cloud.SelectedIndexChanged += (_, _) => FillList();
        _zoom.Items.AddRange(["60%", "80%", "100%", "125%", "150%"]);
        _zoom.SelectedIndex = 2;
        _zoom.SelectedIndexChanged += (_, _) => _canvas.Zoom = int.Parse(((string)_zoom.SelectedItem!).TrimEnd('%')) / 100f;

        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_list);
        left.Controls.Add(Ui.Bar(Ui.Label("クラウド"), _cloud, Ui.Label("○可 △条件付き ×不可 －対象外")));
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is Pattern p) _state.SelectPattern(p.Id);
        };

        _scroll.Controls.Add(_canvas);
        _canvas.Location = new Point(0, 0);
        _canvas.HopClicked += id =>
        {
            _hop = id;
            Redraw();
        };
        var top = new Panel { Dock = DockStyle.Fill };
        top.Controls.Add(_scroll);
        top.Controls.Add(Ui.Bar(
            Ui.Label("図の箱をクリックすると、その箇所のセキュリティとログを下に出す"),
            Ui.Label("表示"), _zoom,
            Ui.Button("PNG で保存", (_, _) => SaveImage("png")),
            Ui.Button("SVG で保存", (_, _) => SaveImage("svg")),
            Ui.Button("図をコピー", (_, _) => CopyImage()),
            Ui.Button("手順書 (HTML) を出力", async (_, _) => await ExportReportAsync())));

        var bottom = Ui.Split(Orientation.Vertical, 0.5f);
        bottom.Panel1.Controls.Add(_detail);
        bottom.Panel2.Controls.Add(_devices);
        _devices.SelectedIndexChanged += (_, _) =>
        {
            if (_devices.SelectedItems.Count == 1 && _devices.SelectedItems[0].Tag is DeviceDef d) _state.SelectDevice(d.Id);
        };

        var right = Ui.Split(Orientation.Horizontal, 0.62f);
        right.Panel1.Controls.Add(top);
        right.Panel2.Controls.Add(bottom);

        var split = Ui.Split(Orientation.Vertical, 0.27f);
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(right);
        Controls.Add(split);

        _state.DefinitionChanged += FillList;
        _state.SelectionChanged += () =>
        {
            _hop = null;
            SyncList();
            Redraw();
        };
        _state.FactsChanged += Redraw;
        FillList();
        Redraw();
    }

    private void FillList()
    {
        var cloud = _cloud.SelectedIndex <= 0 ? null : (string)_cloud.SelectedItem!;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Groups.Clear();
        foreach (var g in _state.Definition.Patterns.Where(p => cloud is null || p.Cloud == cloud).OrderBy(p => Pattern.CategoryRank(p.Category)).ThenBy(p => p.Cloud).GroupBy(p => p.Category))
        {
            var group = new ListViewGroup(g.Key, g.Key);
            _list.Groups.Add(group);
            foreach (var p in g)
            {
                var s = _state.DeviceId is null ? null : p.Support(_state.DeviceId);
                var item = new ListViewItem([p.Cloud, p.Name, p.Category, s is null ? "" : Ui.SupportMark(s.Support)], group) { Tag = p, ToolTipText = p.Summary };
                if (s is not null) item.ForeColor = s.Support is "不可" or "対象外" ? Ui.Muted : SystemColors.WindowText;
                _list.Items.Add(item);
            }
        }
        _list.EndUpdate();
        SyncList();
    }

    private void SyncList()
    {
        foreach (ListViewItem i in _list.Items)
        {
            var sel = i.Tag is Pattern p && p.Id == _state.PatternId;
            if (i.Selected != sel) i.Selected = sel;
            if (sel) i.EnsureVisible();
            if (i.Tag is Pattern q && _state.DeviceId is not null) i.SubItems[3].Text = Ui.SupportMark(q.Support(_state.DeviceId)?.Support);
            else if (_state.DeviceId is null) i.SubItems[3].Text = "";
        }
    }

    private DiagramScene? Scene()
    {
        var p = _state.Pattern;
        if (p is null) return null;
        var dev = _state.DeviceId is null ? null : _state.Definition.Device(_state.DeviceId);
        return DiagramLayout.Build(p, _state.DeviceId, dev, _hop, _state.Facts.NeedsReview);
    }

    private void Redraw()
    {
        _canvas.Scene = Scene();
        FillDevices();
        _detail.Text = DetailText();
    }

    private void FillDevices()
    {
        var p = _state.Pattern;
        _devices.BeginUpdate();
        _devices.Items.Clear();
        if (p is not null)
        {
            foreach (var d in _state.Definition.Devices)
            {
                var s = p.Support(d.Id);
                var item = new ListViewItem([d.Name, s?.Support ?? "-", s?.Client ?? "", s?.Note ?? ""]) { Tag = d, UseItemStyleForSubItems = false, ToolTipText = s?.Note };
                item.SubItems[1].BackColor = Ui.SupportBack(s?.Support);
                item.SubItems[1].ForeColor = Ui.SupportFore(s?.Support);
                if (d.Id == _state.DeviceId) item.Font = Ui.Bold;
                _devices.Items.Add(item);
            }
        }
        _devices.EndUpdate();
    }

    private string DetailText()
    {
        var p = _state.Pattern;
        if (p is null) return "方式がありません。";
        var sb = new StringBuilder();
        var hop = p.Hop(_hop);
        if (hop is null)
        {
            sb.AppendLine($"【{p.Name}】 {p.Cloud} ・ {p.Category}");
            sb.AppendLine(p.Summary);
            if (p.UseCases.Count > 0)
            {
                sb.AppendLine().AppendLine("■ 使いどころ");
                foreach (var u in p.UseCases) sb.AppendLine("・" + u);
            }
            sb.AppendLine().AppendLine($"■ 経路 ({p.Hops.Count(h => !h.IsSide)} 箇所)");
            sb.AppendLine(string.Join(" → ", p.Hops.Where(h => !h.IsSide).Select(h => h.Name)));
            if (p.Hops.Any(h => h.IsSide)) sb.AppendLine("経路の外: " + string.Join("、", p.Hops.Where(h => h.IsSide).Select(h => h.Name)));
            var eval = Assessor.Evaluate(p, _state.Definition, _state.CheckedOf(p.Id));
            sb.AppendLine().AppendLine($"■ セキュリティ評価: {eval.Grade} ({eval.Score}/{eval.MaxScore} 点・必須の未実施 {eval.MissingRequired} 件) ※「セキュリティ」タブでチェック");
            if (p.Limits.Count > 0)
            {
                sb.AppendLine().AppendLine("■ 制約・提供終了");
                foreach (var l in p.Limits) sb.AppendLine("・" + l.Text + Review(l.FactRef));
            }
            return sb.ToString().Replace("\n", "\r\n");
        }

        sb.AppendLine($"【{hop.Name}】 {Palette.KindIcon(hop.Kind)} ・ 区域: {hop.Zone}");
        if (hop.Protocol.Length > 0) sb.AppendLine("入ってくる通信: " + hop.Protocol);
        sb.AppendLine(hop.Detail);
        sb.AppendLine().AppendLine($"■ セキュリティ ({hop.Security.Count})");
        foreach (var s in hop.Security)
        {
            var c = p.Controls.FirstOrDefault(x => x.Title == s);
            sb.AppendLine("・" + s + (c is null ? "" : $" [{c.Level}・{c.Layer}]{Review(c.FactRef)}"));
            if (c is not null)
            {
                sb.AppendLine("    " + c.Detail);
                if (c.Setting.Length > 0) sb.AppendLine("    設定箇所: " + c.Setting);
                if (c.Threat.Length > 0) sb.AppendLine("    防ぐ脅威: " + c.Threat);
            }
        }
        var logs = p.Logs.Concat(_state.Definition.PlatformLogs).ToList();
        sb.AppendLine().AppendLine($"■ ログ ({hop.Logs.Count})");
        foreach (var name in hop.Logs)
        {
            var l = logs.FirstOrDefault(x => x.Name == name);
            sb.AppendLine("・" + name + (l is null ? "" : $" → {l.Service} (既定 {(l.DefaultOn switch { true => "有効", false => "無効", _ => "不明" })})"));
            if (l is not null)
            {
                sb.AppendLine("    記録: " + l.Records);
                if (l.Enable.Length > 0) sb.AppendLine("    有効化: " + l.Enable);
                if (l.Retention.Length > 0) sb.AppendLine("    保持: " + l.Retention);
            }
        }
        return sb.ToString().Replace("\n", "\r\n");
    }

    private string Review(string? factRef) => _state.Facts.NeedsReview(factRef) ? " ※要確認 (公式の記述が変わった可能性)" : "";

    private string BaseName()
    {
        var p = _state.Pattern!;
        return FileHistoryStore.SafeName(p.Id + (_state.DeviceId is null ? "" : "_" + _state.DeviceId));
    }

    private void SaveImage(string ext)
    {
        var scene = Scene();
        if (scene is null) return;
        using var dlg = new SaveFileDialog { Filter = ext == "png" ? "PNG 画像|*.png" : "SVG 画像|*.svg", FileName = BaseName() + "." + ext };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (ext == "png")
        {
            using var bmp = GdiRenderer.ToBitmap(scene);
            bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
        }
        else File.WriteAllText(dlg.FileName, SvgWriter.Write(scene), new UTF8Encoding(false));
    }

    private void CopyImage()
    {
        var scene = Scene();
        if (scene is null) return;
        using var bmp = GdiRenderer.ToBitmap(scene);
        Clipboard.SetImage(bmp);
    }

    private async Task ExportReportAsync()
    {
        var p = _state.Pattern;
        if (p is null) return;
        using var dlg = new SaveFileDialog { Filter = "HTML|*.html", FileName = BaseName() + "_構築・セキュリティ手順書.html" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var items = await RelatedItemsAsync(_state, p.Id);
        var html = HtmlReport.Write(p, _state.Definition, new HtmlReport.Options(
            _state.DeviceId, _state.CheckedOf(p.Id), _state.Facts, items, DateTimeOffset.Now, _state.Settings.EffectiveOperator));
        await File.WriteAllTextAsync(dlg.FileName, html, new UTF8Encoding(false));
        Ui.Open(dlg.FileName);
    }

    /// <summary>ファイルの履歴にある最新のダウンロードから、この方式に関係する項目を集める。</summary>
    public static async Task<List<FeedItem>> RelatedItemsAsync(AppState state, string patternId)
    {
        var list = new List<FeedItem>();
        try
        {
            var store = state.FileStore;
            foreach (var src in state.Definition.Sources)
            {
                var latest = await store.LatestAsync(src.Id);
                if (latest is null) continue;
                list.AddRange((await store.LoadItemsAsync(latest)).Where(i => i.MatchedPatterns.Contains(patternId)));
            }
        }
        catch (IOException)
        {
        }
        return list.OrderByDescending(i => i.Published).ToList();
    }
}
