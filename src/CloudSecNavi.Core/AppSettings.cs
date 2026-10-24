using System.Text.Json;

namespace CloudSecNavi.Core;

/// <summary>
/// 利用者ごとの設定 (%APPDATA%\CloudSecNavi\settings.json)。
/// 起動時に SQL Server やネットワークへは一切つながない。つなぐのは利用者がボタンを押したときだけ。
/// </summary>
public sealed class AppSettings
{
    /// <summary>SQL Server の接続文字列 (空なら SQL Server 保存は使わない)。</summary>
    public string ConnectionString { get; set; } =
        @"Server=.\SQLEXPRESS;Database=CloudSecNaviDb;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=5;";

    /// <summary>ダウンロードしたファイル・履歴・定義の置き場所 (空なら 既定 = ドキュメント\CloudSecNavi)。</summary>
    public string DataRoot { get; set; } = "";

    /// <summary>履歴・新着の表示元 (File | Sql)。</summary>
    public string HistoryView { get; set; } = "File";

    /// <summary>NVD の検索で見る期間 (日、最大 120)。</summary>
    public int NvdDays { get; set; } = 30;

    /// <summary>1 ファイルの取得上限 (MB)。</summary>
    public int MaxDownloadMb { get; set; } = 64;

    /// <summary>操作者の名前 (履歴に残す。空なら Windows のユーザー名)。</summary>
    public string Operator { get; set; } = "";

    /// <summary>セキュリティ評価で付けたチェック (方式 id → 対策 id)。</summary>
    public Dictionary<string, List<string>> Checked { get; set; } = [];

    public string EffectiveDataRoot =>
        string.IsNullOrWhiteSpace(DataRoot)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CloudSecNavi")
            : Environment.ExpandEnvironmentVariables(DataRoot);

    public string EffectiveOperator => string.IsNullOrWhiteSpace(Operator) ? Environment.UserName : Operator;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CloudSecNavi", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Model.Definition.Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // 壊れた設定は既定で起動する (元のファイルは .bak に残す)
            File.Copy(path, path + ".bak", overwrite: true);
        }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Model.Definition.Json));
        File.Move(tmp, path, overwrite: true);
    }
}
