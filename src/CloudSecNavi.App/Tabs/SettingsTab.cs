using CloudSecNavi.Core.Store;
using Microsoft.Data.SqlClient;

namespace CloudSecNavi.App.Tabs;

/// <summary>⑨設定: データフォルダ・SQL Server の接続先・操作者名など。SQL Server にはここのボタンを押したときだけつなぐ。</summary>
public sealed class SettingsTab : UserControl
{
    private readonly AppState _state;
    private readonly TextBox _root = new() { Width = 520 };
    private readonly TextBox _conn = new() { Width = 720 };
    private readonly TextBox _operator = new() { Width = 200 };
    private readonly NumericUpDown _nvdDays = new() { Minimum = 1, Maximum = 120, Width = 70 };
    private readonly NumericUpDown _maxMb = new() { Minimum = 4, Maximum = 512, Width = 70 };
    private readonly ComboBox _view = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly TextBox _status = Ui.ReadOnlyText();

    public SettingsTab(AppState state)
    {
        _state = state;
        Dock = DockStyle.Fill;
        _view.Items.AddRange(["ファイル", "SQL Server"]);

        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Padding = new Padding(8) };
        void Row(string label, Control c, Control? extra = null)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 8, 3) });
            table.Controls.Add(c);
            if (extra is not null) table.Controls.Add(extra);
            else table.Controls.Add(new Label { AutoSize = true });
        }
        Row("データフォルダ", _root, Ui.Button("選ぶ…", (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { SelectedPath = _state.DataRoot };
            if (dlg.ShowDialog(this) == DialogResult.OK) _root.Text = dlg.SelectedPath;
        }));
        Row("SQL Server 接続文字列", _conn);
        Row("操作者名 (履歴に残す)", _operator);
        Row("NVD を見る期間 (日)", _nvdDays);
        Row("1 ファイルの取得上限 (MB)", _maxMb);
        Row("履歴タブの既定の表示元", _view);

        var bar = Ui.Bar(
            Ui.Button("保存", (_, _) => Save()),
            Ui.Button("SQL Server 接続テスト", async (_, _) => await TestAsync()),
            Ui.Button("SQL Server を準備 (DB と表を作る)", async (_, _) => await PrepareAsync()),
            Ui.Button("データフォルダを開く", (_, _) =>
            {
                Directory.CreateDirectory(_state.DataRoot);
                Ui.Open(_state.DataRoot);
            }));

        Controls.Add(_status);
        Controls.Add(bar);
        Controls.Add(table);
        LoadValues();
    }

    private void LoadValues()
    {
        var s = _state.Settings;
        _root.Text = s.DataRoot;
        _root.PlaceholderText = s.EffectiveDataRoot + " (空欄 = 既定)";
        _conn.Text = s.ConnectionString;
        _operator.Text = s.Operator;
        _operator.PlaceholderText = Environment.UserName;
        _nvdDays.Value = Math.Clamp(s.NvdDays, 1, 120);
        _maxMb.Value = Math.Clamp(s.MaxDownloadMb, 4, 512);
        _view.SelectedIndex = s.HistoryView == "Sql" ? 1 : 0;
        _status.Text = string.Join("\r\n",
            "設定ファイル: " + _state.SettingsPath,
            "データフォルダ: " + _state.DataRoot,
            "  downloads\\        ダウンロードした本文 (情報源ごと・取得日時のファイル名)",
            "  history\\          履歴 (downloads.jsonl・definitions.jsonl・assessments.jsonl・operations.jsonl・checks\\・items\\)",
            "  definitions\\      現在の定義 current.json と版の履歴 history\\",
            "  state\\            公式ページの一節の最新の確認結果 (要確認の札)",
            "",
            "SQL Server: アプリの起動時にはつながない。「SQL Server へダウンロード」「評価を SQL Server へ保存」など、使う操作のときだけ接続する。",
            "  表: t_download (本文は GZip 圧縮)・t_fact_check・t_feed_item・t_definition_version・t_assessment・t_operation_log",
            "  作成スクリプト: db\\01_create_schema.sql (このボタンで流すのと同じ内容)");
    }

    private void Save()
    {
        try
        {
            _ = new SqlConnectionStringBuilder(_conn.Text);
        }
        catch (ArgumentException ex)
        {
            Ui.Error(this, "接続文字列が正しくありません", ex);
            return;
        }
        var s = _state.Settings;
        var rootChanged = s.DataRoot != _root.Text.Trim();
        s.DataRoot = _root.Text.Trim();
        s.ConnectionString = _conn.Text.Trim();
        s.Operator = _operator.Text.Trim();
        s.NvdDays = (int)_nvdDays.Value;
        s.MaxDownloadMb = (int)_maxMb.Value;
        s.HistoryView = _view.SelectedIndex == 1 ? "Sql" : "File";
        _state.SaveSettings();
        if (rootChanged) _state.ReloadAfterSettings();
        LoadValues();
        Ui.Info(this, "設定", "保存しました。");
    }

    private async Task TestAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var v = await new SqlHistoryStore(_conn.Text).TestAsync();
            _status.Text = $"接続できました: {v}\r\n\r\n" + _status.Text;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = $"接続できませんでした: {ex.Message}\r\n\r\n" + _status.Text;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private async Task PrepareAsync()
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var store = new SqlHistoryStore(_conn.Text);
            await store.EnsureReadyAsync();
            _status.Text = $"準備できました ({store.Location})。表が無ければ作成しました。\r\n\r\n" + _status.Text;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Ui.Error(this, "SQL Server を準備できませんでした", ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }
}
