using System.Diagnostics;
using CloudSecNavi.App.Tabs;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.App;

/// <summary>
/// メイン画面。タブの中身は初めて開いたときに作る (起動を軽くするため)。
/// 上の「端末」は全タブ共通 (方式の可否と図の端末欄が変わる)。
/// </summary>
public sealed class MainForm : Form
{
    private readonly AppState _state;
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.Base, Padding = new Point(12, 4) };
    private readonly ComboBox _device = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Margin = new Padding(3, 6, 3, 3) };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _startup = new();
    private readonly Dictionary<TabPage, Func<Control>> _factories = [];
    private readonly Stopwatch _since;

    public MainForm(AppState state, Stopwatch since)
    {
        _state = state;
        _since = since;
        Text = "クラウド接続セキュリティナビ (AWS / Azure) — 端末ごとの接続経路・セキュリティ・ログ";
        Font = Ui.Base;
        Width = 1400;
        Height = 900;
        MinimumSize = new Size(1000, 640);
        StartPosition = FormStartPosition.CenterScreen;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch (ArgumentException)
        {
        }

        Add("① 方式と図解", () =>
        {
            var t = new PatternTab(_state);
            return t;
        });
        Add("② セキュリティ評価", () => new SecurityTab(_state));
        Add("③ ログ", () => new LogsTab(_state));
        Add("④ 構築手順", () => new BuildTab(_state));
        Add("⑤ 端末別比較", () =>
        {
            var t = new DeviceMatrixTab(_state);
            t.OpenPatternTab += () => _tabs.SelectedIndex = 0;
            return t;
        });
        Add("⑥ 情報の手動更新", () => new UpdateTab(_state));
        Add("⑦ 履歴", () =>
        {
            var t = new HistoryTab(_state);
            _ = t.LoadFileHistoryOnceAsync();
            return t;
        });
        Add("⑧ 定義", () => new DefinitionTab(_state));
        Add("⑨ 設定", () => new SettingsTab(_state));
        _tabs.SelectedIndexChanged += (_, _) => Ensure(_tabs.SelectedTab);

        _device.SelectedIndexChanged += (_, _) =>
        {
            var id = _device.SelectedItem is DeviceItem d ? d.Id : null;
            _state.SelectDevice(id);
        };
        FillDevices();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 4, 6, 2), BackColor = Color.FromArgb(240, 244, 248) };
        top.Controls.Add(new Label { Text = "クラウド接続セキュリティナビ", Font = Ui.Title, AutoSize = true, Margin = new Padding(3, 6, 18, 3), ForeColor = Color.FromArgb(30, 90, 168) });
        top.Controls.Add(Ui.Label("端末"));
        top.Controls.Add(_device);
        top.Controls.Add(Ui.Label("※ 情報の取得・定義の更新はすべて手動 (自動では動かない)。SQL Server は使う操作のときだけ接続する。"));

        var strip = new StatusStrip();
        strip.Items.AddRange([_status, _startup]);
        Controls.Add(_tabs);
        Controls.Add(top);
        Controls.Add(strip);

        _state.DefinitionChanged += () =>
        {
            FillDevices();
            UpdateStatus();
        };
        _state.FactsChanged += UpdateStatus;
        _state.SelectionChanged += () =>
        {
            if ((_device.SelectedItem as DeviceItem)?.Id != _state.DeviceId) SelectDeviceInCombo();
        };
        UpdateStatus();
        Ensure(_tabs.TabPages[0]);
        Shown += (_, _) =>
        {
            _startup.Text = $"起動 {_since.Elapsed.TotalSeconds:0.00} 秒";
            if (_state.Definitions.LoadWarning is { } w) Ui.Info(this, "定義", w);
        };
    }

    private sealed record DeviceItem(string? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private void FillDevices()
    {
        _device.Items.Clear();
        _device.Items.Add(new DeviceItem(null, "指定なし (方式の標準の経路)"));
        foreach (var d in _state.Definition.Devices) _device.Items.Add(new DeviceItem(d.Id, d.Name));
        SelectDeviceInCombo();
    }

    private void SelectDeviceInCombo()
    {
        foreach (DeviceItem d in _device.Items)
            if (d.Id == _state.DeviceId)
            {
                _device.SelectedItem = d;
                return;
            }
        _device.SelectedIndex = 0;
    }

    private void Add(string title, Func<Control> factory)
    {
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        _tabs.TabPages.Add(page);
        _factories[page] = factory;
    }

    /// <summary>そのタブを初めて開いたときだけ中身を作る。</summary>
    public void Ensure(TabPage? page)
    {
        if (page is null || !_factories.Remove(page, out var f)) return;
        Cursor = Cursors.WaitCursor;
        page.SuspendLayout();
        page.Controls.Add(f());
        page.ResumeLayout();
        Cursor = Cursors.Default;
    }

    public TabControl Tabs => _tabs;

    private void UpdateStatus()
    {
        var d = _state.Definition;
        var review = d.AllFacts.Count(f => _state.Facts.NeedsReview(f.Id));
        _status.Text = $"定義 v{d.Version} (公式確認 {d.CapturedAt}) ・ 方式 {d.Patterns.Count} (AWS {d.Patterns.Count(p => p.Cloud == "AWS")} / Azure {d.Patterns.Count(p => p.Cloud == "Azure")}) ・ "
                       + $"裏付け {d.AllFacts.Count()} 件{(review > 0 ? $" (要確認 {review})" : "")} ・ データ: {_state.DataRoot} ・ SQL Server: 使うときだけ接続";
    }
}
