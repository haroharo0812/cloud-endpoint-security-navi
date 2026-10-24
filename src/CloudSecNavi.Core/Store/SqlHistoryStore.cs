using System.Data;
using System.IO.Compression;
using System.Text.Json;
using CloudSecNavi.Core.Model;
using Microsoft.Data.SqlClient;

namespace CloudSecNavi.Core.Store;

/// <summary>
/// SQL Server への保存。本文は GZip で圧縮して t_download.content_gzip に入れる。
/// 接続は呼ばれたときだけ開く (アプリの起動時には SQL Server に触らない)。
/// </summary>
public sealed class SqlHistoryStore(string connectionString) : IHistoryStore
{
    public StoreKind Kind => StoreKind.Sql;

    public string ConnectionString { get; } = connectionString;

    public string Location
    {
        get
        {
            try
            {
                var b = new SqlConnectionStringBuilder(ConnectionString);
                return $"{b.DataSource} / {b.InitialCatalog}";
            }
            catch (ArgumentException)
            {
                return "(接続文字列が不正)";
            }
        }
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return cn;
    }

    /// <summary>データベースが無ければ作り、表を作る (何度呼んでもよい)。</summary>
    public async Task EnsureReadyAsync(CancellationToken ct = default)
    {
        var b = new SqlConnectionStringBuilder(ConnectionString);
        var db = string.IsNullOrWhiteSpace(b.InitialCatalog) ? "CloudSecNaviDb" : b.InitialCatalog;
        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        await using (var cn = new SqlConnection(master.ConnectionString))
        {
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = cn.CreateCommand();
            cmd.CommandText = "IF DB_ID(@db) IS NULL EXEC (N'CREATE DATABASE ' + @q);";
            cmd.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = db;
            cmd.Parameters.Add("@q", SqlDbType.NVarChar, 300).Value = "[" + db.Replace("]", "]]") + "]";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        var script = Definition.ReadResource("schema.sql") ?? throw new InvalidDataException("schema.sql が埋め込まれていない。");
        await using (var cn = await OpenAsync(ct).ConfigureAwait(false))
        {
            await using var cmd = cn.CreateCommand();
            cmd.CommandText = script;
            cmd.CommandTimeout = 60;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>接続できるか (設定画面の「接続テスト」)。サーバーの版を返す。</summary>
    public async Task<string> TestAsync(CancellationToken ct = default)
    {
        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        await using var cn = new SqlConnection(master.ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) + N' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(100)) + N' / DB ' + CASE WHEN DB_ID(@db) IS NULL THEN N'未作成' ELSE N'あり' END";
        cmd.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;
        return (string)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public static byte[] Gzip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(data);
        return ms.ToArray();
    }

    public static byte[] Gunzip(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return ms.ToArray();
    }

    private static object Db(string? s) => s is null ? DBNull.Value : s;

    public async Task SaveDownloadAsync(DownloadRecord r, byte[]? content, IReadOnlyList<FactCheckRecord> checks, IReadOnlyList<FeedItem> items, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct).ConfigureAwait(false);
        long id;
        await using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT dbo.t_download (source_id, source_name, source_kind, url, fetched_at, http_status, content_type, byte_size, sha256, prev_sha256,
                    change_kind, summary, error_message, operator_name, machine_name, definition_version, item_count, new_item_count, matched_count,
                    fact_total, fact_missing, content_gzip)
                OUTPUT INSERTED.download_id
                VALUES (@source_id, @source_name, @source_kind, @url, @fetched_at, @http_status, @content_type, @byte_size, @sha256, @prev_sha256,
                    @change_kind, @summary, @error_message, @operator_name, @machine_name, @definition_version, @item_count, @new_item_count, @matched_count,
                    @fact_total, @fact_missing, @content_gzip);
                """;
            var p = cmd.Parameters;
            p.AddWithValue("@source_id", r.SourceId);
            p.AddWithValue("@source_name", r.SourceName);
            p.AddWithValue("@source_kind", r.SourceKind);
            p.AddWithValue("@url", r.Url);
            p.Add("@fetched_at", SqlDbType.DateTimeOffset).Value = r.FetchedAt;
            p.AddWithValue("@http_status", r.HttpStatus);
            p.AddWithValue("@content_type", r.ContentType);
            p.AddWithValue("@byte_size", r.Bytes);
            p.Add("@sha256", SqlDbType.Char, 64).Value = r.Sha256.Length == 64 ? r.Sha256 : r.Sha256.PadRight(64, '0');
            p.Add("@prev_sha256", SqlDbType.Char, 64).Value = Db(r.PrevSha256);
            p.AddWithValue("@change_kind", r.Change);
            p.AddWithValue("@summary", r.Summary);
            p.Add("@error_message", SqlDbType.NVarChar, 2000).Value = Db(r.Error is { Length: > 2000 } e ? e[..2000] : r.Error);
            p.AddWithValue("@operator_name", r.Operator);
            p.AddWithValue("@machine_name", r.Machine);
            p.AddWithValue("@definition_version", r.DefinitionVersion);
            p.AddWithValue("@item_count", r.ItemCount);
            p.AddWithValue("@new_item_count", r.NewItemCount);
            p.AddWithValue("@matched_count", r.MatchedCount);
            p.AddWithValue("@fact_total", r.FactTotal);
            p.AddWithValue("@fact_missing", r.FactMissing);
            p.Add("@content_gzip", SqlDbType.VarBinary, -1).Value = content is null ? DBNull.Value : Gzip(content);
            id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        if (checks.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("fact_id", typeof(string));
            t.Columns.Add("pattern_id", typeof(string));
            t.Columns.Add("url", typeof(string));
            t.Columns.Add("found", typeof(bool));
            t.Columns.Add("nearest", typeof(string));
            foreach (var c in checks)
                t.Rows.Add(id, c.FactId, c.PatternId, c.Url, c.Found, c.Nearest.Count == 0 ? DBNull.Value : string.Join("\n", c.Nearest));
            await BulkAsync(cn, tx, "dbo.t_fact_check", t, ct).ConfigureAwait(false);
        }

        if (items.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("item_key", typeof(string));
            t.Columns.Add("title", typeof(string));
            t.Columns.Add("link", typeof(string));
            t.Columns.Add("published_at", typeof(DateTimeOffset));
            t.Columns.Add("summary", typeof(string));
            t.Columns.Add("category", typeof(string));
            t.Columns.Add("severity", typeof(string));
            t.Columns.Add("matched_patterns", typeof(string));
            t.Columns.Add("matched_keywords", typeof(string));
            t.Columns.Add("is_new", typeof(bool));
            foreach (var i in items)
                t.Rows.Add(id, Cut(i.Key, 400), Cut(i.Title, 2000), Cut(i.Link, 2000), i.Published.HasValue ? i.Published.Value : DBNull.Value, i.Summary,
                    Cut(i.Category, 400), Cut(i.Severity, 200), Cut(string.Join(",", i.MatchedPatterns), 2000), Cut(string.Join(",", i.MatchedKeywords), 2000), i.IsNew);
            await BulkAsync(cn, tx, "dbo.t_feed_item", t, ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        r.Store = StoreKind.Sql;
        r.Key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    private static async Task BulkAsync(SqlConnection cn, SqlTransaction tx, string table, DataTable t, CancellationToken ct)
    {
        using var bulk = new SqlBulkCopy(cn, SqlBulkCopyOptions.Default, tx) { DestinationTableName = table, BatchSize = 2000 };
        foreach (DataColumn c in t.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        await bulk.WriteToServerAsync(t, ct).ConfigureAwait(false);
    }

    private const string DownloadColumns = """
        download_id, source_id, source_name, source_kind, url, fetched_at, http_status, content_type, byte_size, sha256, prev_sha256,
        change_kind, summary, error_message, operator_name, machine_name, definition_version, item_count, new_item_count, matched_count, fact_total, fact_missing
        """;

    private static DownloadRecord ReadDownload(SqlDataReader x) => new()
    {
        Store = StoreKind.Sql,
        Key = x.GetInt64(0).ToString(System.Globalization.CultureInfo.InvariantCulture),
        SourceId = x.GetString(1),
        SourceName = x.GetString(2),
        SourceKind = x.GetString(3),
        Url = x.GetString(4),
        FetchedAt = x.GetDateTimeOffset(5),
        HttpStatus = x.GetInt32(6),
        ContentType = x.GetString(7),
        Bytes = x.GetInt64(8),
        Sha256 = x.GetString(9),
        PrevSha256 = x.IsDBNull(10) ? null : x.GetString(10),
        Change = x.GetString(11),
        Summary = x.GetString(12),
        Error = x.IsDBNull(13) ? null : x.GetString(13),
        Operator = x.GetString(14),
        Machine = x.GetString(15),
        DefinitionVersion = x.GetInt32(16),
        ItemCount = x.GetInt32(17),
        NewItemCount = x.GetInt32(18),
        MatchedCount = x.GetInt32(19),
        FactTotal = x.GetInt32(20),
        FactMissing = x.GetInt32(21),
    };

    public async Task<DownloadRecord?> LatestAsync(string sourceId, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT TOP (1) {DownloadColumns} FROM dbo.t_download WHERE source_id = @s AND error_message IS NULL AND http_status BETWEEN 200 AND 299 ORDER BY fetched_at DESC, download_id DESC";
        cmd.Parameters.AddWithValue("@s", sourceId);
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await x.ReadAsync(ct).ConfigureAwait(false) ? ReadDownload(x) : null;
    }

    public async Task<List<DownloadRecord>> ListDownloadsAsync(string? sourceId = null, int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT TOP (@n) {DownloadColumns} FROM dbo.t_download WHERE (@s IS NULL OR source_id = @s) ORDER BY fetched_at DESC, download_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        cmd.Parameters.Add("@s", SqlDbType.NVarChar, 200).Value = Db(sourceId);
        var list = new List<DownloadRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadDownload(x));
        return list;
    }

    public async Task<byte[]?> LoadContentAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT content_gzip FROM dbo.t_download WHERE download_id = @id";
        cmd.Parameters.AddWithValue("@id", long.Parse(record.Key, System.Globalization.CultureInfo.InvariantCulture));
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is byte[] b ? Gunzip(b) : null;
    }

    public async Task<List<FeedItem>> LoadItemsAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            SELECT item_key, title, link, published_at, summary, category, severity, matched_patterns, matched_keywords, is_new
            FROM dbo.t_feed_item WHERE download_id = @id ORDER BY feed_item_id
            """;
        cmd.Parameters.AddWithValue("@id", long.Parse(record.Key, System.Globalization.CultureInfo.InvariantCulture));
        var list = new List<FeedItem>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FeedItem
            {
                Key = x.GetString(0),
                Title = x.GetString(1),
                Link = x.GetString(2),
                Published = x.IsDBNull(3) ? null : x.GetDateTimeOffset(3),
                Summary = x.GetString(4),
                Category = x.GetString(5),
                Severity = x.GetString(6),
                MatchedPatterns = Split(x.GetString(7)),
                MatchedKeywords = Split(x.GetString(8)),
                IsNew = x.GetBoolean(9),
            });
        }
        return list;
    }

    private static List<string> Split(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

    public async Task<List<FactCheckRecord>> LoadFactChecksAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT fact_id, pattern_id, url, found, nearest FROM dbo.t_fact_check WHERE download_id = @id ORDER BY fact_check_id";
        cmd.Parameters.AddWithValue("@id", long.Parse(record.Key, System.Globalization.CultureInfo.InvariantCulture));
        var list = new List<FactCheckRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FactCheckRecord
            {
                FactId = x.GetString(0),
                PatternId = x.GetString(1),
                Url = x.GetString(2),
                Found = x.GetBoolean(3),
                Nearest = x.IsDBNull(4) ? [] : x.GetString(4).Split('\n').ToList(),
            });
        }
        return list;
    }

    public async Task SaveDefinitionVersionAsync(DefinitionVersionRecord r, string json, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            INSERT dbo.t_definition_version (version_no, applied_at, operator_name, action_name, reason, summary, sha256, definition_json)
            OUTPUT INSERTED.definition_version_id
            VALUES (@v, @at, @op, @act, @reason, @summary, @sha, @json)
            """;
        cmd.Parameters.AddWithValue("@v", r.Version);
        cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.AppliedAt;
        cmd.Parameters.AddWithValue("@op", r.Operator);
        cmd.Parameters.AddWithValue("@act", r.Action);
        cmd.Parameters.AddWithValue("@reason", r.Reason);
        cmd.Parameters.AddWithValue("@summary", r.Summary);
        cmd.Parameters.Add("@sha", SqlDbType.Char, 64).Value = r.Sha256;
        cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = json;
        var id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        r.Key = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<List<DefinitionVersionRecord>> ListDefinitionVersionsAsync(CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT definition_version_id, version_no, applied_at, operator_name, action_name, reason, summary, sha256 FROM dbo.t_definition_version ORDER BY applied_at DESC, definition_version_id DESC";
        var list = new List<DefinitionVersionRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new DefinitionVersionRecord
            {
                Key = x.GetInt64(0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Version = x.GetInt32(1),
                AppliedAt = x.GetDateTimeOffset(2),
                Operator = x.GetString(3),
                Action = x.GetString(4),
                Reason = x.GetString(5),
                Summary = x.GetString(6),
                Sha256 = x.GetString(7),
            });
        }
        return list;
    }

    public async Task<string?> LoadDefinitionJsonAsync(DefinitionVersionRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT definition_json FROM dbo.t_definition_version WHERE definition_version_id = @id";
        cmd.Parameters.AddWithValue("@id", long.Parse(record.Key, System.Globalization.CultureInfo.InvariantCulture));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task SaveAssessmentAsync(AssessmentRecord r, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            INSERT dbo.t_assessment (pattern_id, pattern_name, saved_at, operator_name, score, max_score, missing_required, checked_controls, note)
            OUTPUT INSERTED.assessment_id
            VALUES (@p, @pn, @at, @op, @s, @m, @mr, @c, @n)
            """;
        cmd.Parameters.AddWithValue("@p", r.PatternId);
        cmd.Parameters.AddWithValue("@pn", r.PatternName);
        cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.SavedAt;
        cmd.Parameters.AddWithValue("@op", r.Operator);
        cmd.Parameters.AddWithValue("@s", r.Score);
        cmd.Parameters.AddWithValue("@m", r.MaxScore);
        cmd.Parameters.AddWithValue("@mr", r.MissingRequired);
        cmd.Parameters.AddWithValue("@c", string.Join(",", r.Checked));
        cmd.Parameters.AddWithValue("@n", r.Note);
        r.Key = ((long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<List<AssessmentRecord>> ListAssessmentsAsync(string? patternId = null, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            SELECT assessment_id, pattern_id, pattern_name, saved_at, operator_name, score, max_score, missing_required, checked_controls, note
            FROM dbo.t_assessment WHERE (@p IS NULL OR pattern_id = @p) ORDER BY saved_at DESC, assessment_id DESC
            """;
        cmd.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = Db(patternId);
        var list = new List<AssessmentRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new AssessmentRecord
            {
                Key = x.GetInt64(0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                PatternId = x.GetString(1),
                PatternName = x.GetString(2),
                SavedAt = x.GetDateTimeOffset(3),
                Operator = x.GetString(4),
                Score = x.GetInt32(5),
                MaxScore = x.GetInt32(6),
                MissingRequired = x.GetInt32(7),
                Checked = Split(x.GetString(8)),
                Note = x.GetString(9),
            });
        }
        return list;
    }

    public async Task LogAsync(OperationRecord r, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "INSERT dbo.t_operation_log (at_time, operator_name, machine_name, action_name, detail) VALUES (@at, @op, @m, @a, @d)";
        cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.At;
        cmd.Parameters.AddWithValue("@op", r.Operator);
        cmd.Parameters.AddWithValue("@m", r.Machine);
        cmd.Parameters.AddWithValue("@a", r.Action);
        cmd.Parameters.AddWithValue("@d", r.Detail);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<List<OperationRecord>> ListOperationsAsync(int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT TOP (@n) at_time, operator_name, machine_name, action_name, detail FROM dbo.t_operation_log ORDER BY at_time DESC, operation_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        var list = new List<OperationRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new OperationRecord { At = x.GetDateTimeOffset(0), Operator = x.GetString(1), Machine = x.GetString(2), Action = x.GetString(3), Detail = x.GetString(4) });
        return list;
    }

    internal static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Definition.Json);
}
