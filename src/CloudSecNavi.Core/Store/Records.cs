namespace CloudSecNavi.Core.Store;

/// <summary>保存先の種類。ファイルと SQL Server は別々に、利用者が選んだ方へだけ保存する。</summary>
public enum StoreKind
{
    File,
    Sql,
}

public static class StoreNames
{
    public static string Name(StoreKind k) => k == StoreKind.File ? "ファイル" : "SQL Server";
}

/// <summary>手動ダウンロード 1 回分の記録 (どの情報源を・いつ・誰が・何が変わったか)。</summary>
public sealed class DownloadRecord
{
    /// <summary>保存先の中で一意な鍵 (ファイル: 時刻_情報源、SQL Server: download_id)。</summary>
    public string Key { get; set; } = "";

    public StoreKind Store { get; set; }
    public string SourceId { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string SourceKind { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }
    public int HttpStatus { get; set; }
    public string ContentType { get; set; } = "";
    public long Bytes { get; set; }

    /// <summary>比較に使うハッシュ (公式ページは正規化した本文、それ以外は取得したバイト列)。</summary>
    public string Sha256 { get; set; } = "";

    public string? PrevSha256 { get; set; }

    /// <summary>初回 | 変化なし | 変化あり | 要確認 | 失敗</summary>
    public string Change { get; set; } = "";

    public string Summary { get; set; } = "";
    public string? Error { get; set; }
    public string Operator { get; set; } = "";
    public string Machine { get; set; } = "";
    public int DefinitionVersion { get; set; }

    public int ItemCount { get; set; }
    public int NewItemCount { get; set; }
    public int MatchedCount { get; set; }
    public int FactTotal { get; set; }
    public int FactMissing { get; set; }

    /// <summary>ファイル保存のときの本文ファイル (データフォルダからの相対パス)。</summary>
    public string? ContentPath { get; set; }

    public bool Succeeded => Error is null && HttpStatus is >= 200 and < 300;
}

/// <summary>公式ページの一節を探した結果 1 件。</summary>
public sealed class FactCheckRecord
{
    public string FactId { get; set; } = "";
    public string PatternId { get; set; } = "";
    public string Url { get; set; } = "";
    public bool Found { get; set; }

    /// <summary>見つからなかったとき、一節の単語を多く含む行 (人が確かめるための候補)。</summary>
    public List<string> Nearest { get; set; } = [];
}

/// <summary>更新情報・脆弱性情報の 1 件 (RSS の item、KEV の 1 件、NVD の CVE など)。</summary>
public sealed class FeedItem
{
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    public string Link { get; set; } = "";
    public DateTimeOffset? Published { get; set; }
    public string Summary { get; set; } = "";
    public string Category { get; set; } = "";

    /// <summary>深刻度の目安 (CVSS 基本値、KEV のランサムウェア利用など)。</summary>
    public string Severity { get; set; } = "";

    public List<string> MatchedPatterns { get; set; } = [];
    public List<string> MatchedKeywords { get; set; } = [];

    /// <summary>前回のダウンロードには無かった。</summary>
    public bool IsNew { get; set; }
}

/// <summary>定義の版の記録。</summary>
public sealed class DefinitionVersionRecord
{
    public string Key { get; set; } = "";
    public int Version { get; set; }
    public DateTimeOffset AppliedAt { get; set; }
    public string Operator { get; set; } = "";

    /// <summary>取り込み | 一節の更新 | 情報源の編集 | 元に戻す | 初期</summary>
    public string Action { get; set; } = "";

    public string Reason { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string? FilePath { get; set; }
}

/// <summary>セキュリティ評価 (対策のチェック結果) の記録。</summary>
public sealed class AssessmentRecord
{
    public string Key { get; set; } = "";
    public string PatternId { get; set; } = "";
    public string PatternName { get; set; } = "";
    public DateTimeOffset SavedAt { get; set; }
    public string Operator { get; set; } = "";
    public int Score { get; set; }
    public int MaxScore { get; set; }
    public int MissingRequired { get; set; }
    public List<string> Checked { get; set; } = [];
    public string Note { get; set; } = "";
}

/// <summary>操作の記録 (いつ・誰が・何をしたか)。</summary>
public sealed class OperationRecord
{
    public DateTimeOffset At { get; set; }
    public string Operator { get; set; } = "";
    public string Machine { get; set; } = "";
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>履歴の保存先。ファイル版と SQL Server 版が同じ形で読み書きできる。</summary>
public interface IHistoryStore
{
    StoreKind Kind { get; }

    /// <summary>保存先の場所 (フォルダ、またはサーバー/データベース名)。</summary>
    string Location { get; }

    /// <summary>フォルダ・データベース・表が無ければ作る。</summary>
    Task EnsureReadyAsync(CancellationToken ct = default);

    Task SaveDownloadAsync(DownloadRecord record, byte[]? content, IReadOnlyList<FactCheckRecord> checks, IReadOnlyList<FeedItem> items, CancellationToken ct = default);

    /// <summary>その情報源の、成功した最新のダウンロード。</summary>
    Task<DownloadRecord?> LatestAsync(string sourceId, CancellationToken ct = default);

    Task<List<DownloadRecord>> ListDownloadsAsync(string? sourceId = null, int max = 500, CancellationToken ct = default);

    Task<byte[]?> LoadContentAsync(DownloadRecord record, CancellationToken ct = default);

    Task<List<FeedItem>> LoadItemsAsync(DownloadRecord record, CancellationToken ct = default);

    Task<List<FactCheckRecord>> LoadFactChecksAsync(DownloadRecord record, CancellationToken ct = default);

    Task SaveDefinitionVersionAsync(DefinitionVersionRecord record, string json, CancellationToken ct = default);

    Task<List<DefinitionVersionRecord>> ListDefinitionVersionsAsync(CancellationToken ct = default);

    Task<string?> LoadDefinitionJsonAsync(DefinitionVersionRecord record, CancellationToken ct = default);

    Task SaveAssessmentAsync(AssessmentRecord record, CancellationToken ct = default);

    Task<List<AssessmentRecord>> ListAssessmentsAsync(string? patternId = null, CancellationToken ct = default);

    Task LogAsync(OperationRecord record, CancellationToken ct = default);

    Task<List<OperationRecord>> ListOperationsAsync(int max = 500, CancellationToken ct = default);
}
