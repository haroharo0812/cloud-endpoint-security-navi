using System.Text;
using System.Text.Json;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.Core.Store;

/// <summary>
/// ファイルへの保存。データフォルダの下に、取得した本文をそのままのファイルで残し、
/// 履歴は 1 行 1 件の JSON (JSON Lines) に追記する。メモ帳や Excel でも中身を確かめられる。
/// <code>
/// downloads\&lt;情報源&gt;\yyyyMMdd-HHmmss-fff.json|xml|html|md   取得した本文
/// history\downloads.jsonl     ダウンロードの履歴
/// history\checks\&lt;鍵&gt;.json    一節の確認結果
/// history\items\&lt;鍵&gt;.json     新着・関連の項目
/// history\definitions.jsonl   定義の版の履歴 (本体は definitions\history\)
/// history\assessments.jsonl   セキュリティ評価の履歴
/// history\operations.jsonl    操作の履歴
/// </code>
/// </summary>
public sealed class FileHistoryStore(string root) : IHistoryStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public StoreKind Kind => StoreKind.File;

    public string Root { get; } = root;

    public string Location => Root;

    private string HistoryDir => Path.Combine(Root, "history");

    private string DownloadsLog => Path.Combine(HistoryDir, "downloads.jsonl");

    private string DefinitionsLog => Path.Combine(HistoryDir, "definitions.jsonl");

    private string AssessmentsLog => Path.Combine(HistoryDir, "assessments.jsonl");

    private string OperationsLog => Path.Combine(HistoryDir, "operations.jsonl");

    public Task EnsureReadyAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.Combine(Root, "downloads"));
        Directory.CreateDirectory(Path.Combine(HistoryDir, "checks"));
        Directory.CreateDirectory(Path.Combine(HistoryDir, "items"));
        Directory.CreateDirectory(Path.Combine(Root, "definitions", "history"));
        return Task.CompletedTask;
    }

    public static string SafeName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(bad.Contains(ch) || ch == ' ' ? '_' : ch);
        return sb.ToString();
    }

    public static string ExtensionOf(string contentType, string url)
    {
        var ct = contentType.ToLowerInvariant();
        if (ct.Contains("json")) return ".json";
        if (ct.Contains("xml") || ct.Contains("rss") || ct.Contains("rdf")) return ".xml";
        if (ct.Contains("markdown") || url.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return ".md";
        if (ct.Contains("html")) return ".html";
        return ".txt";
    }

    public async Task SaveDownloadAsync(DownloadRecord record, byte[]? content, IReadOnlyList<FactCheckRecord> checks, IReadOnlyList<FeedItem> items, CancellationToken ct = default)
    {
        await EnsureReadyAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            record.Store = StoreKind.File;
            var stamp = record.FetchedAt.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff");
            var src = SafeName(record.SourceId);
            record.Key = $"{stamp}_{src}";
            if (content is not null)
            {
                var dir = Path.Combine(Root, "downloads", src);
                Directory.CreateDirectory(dir);
                var rel = Path.Combine("downloads", src, stamp + ExtensionOf(record.ContentType, record.Url));
                await File.WriteAllBytesAsync(Path.Combine(Root, rel), content, ct).ConfigureAwait(false);
                record.ContentPath = rel;
            }
            if (checks.Count > 0)
                await File.WriteAllTextAsync(Path.Combine(HistoryDir, "checks", record.Key + ".json"), JsonSerializer.Serialize(checks, Definition.Json), ct).ConfigureAwait(false);
            if (items.Count > 0)
                await File.WriteAllTextAsync(Path.Combine(HistoryDir, "items", record.Key + ".json"), JsonSerializer.Serialize(items, Definition.Json), ct).ConfigureAwait(false);
            await AppendAsync(DownloadsLog, record, ct).ConfigureAwait(false);
            _downloads?.Add(record);
            _downloadsLength = File.Exists(DownloadsLog) ? new FileInfo(DownloadsLog).Length : 0;
        }
        finally
        {
            _gate.Release();
        }
    }

    // ダウンロード履歴は何度も読む (情報源ごとに前回分を探す) ので、ファイルの長さが変わらない間は読み直さない
    private List<DownloadRecord>? _downloads;
    private long _downloadsLength = -1;

    private async Task<List<DownloadRecord>> DownloadsAsync(CancellationToken ct)
    {
        var len = File.Exists(DownloadsLog) ? new FileInfo(DownloadsLog).Length : 0;
        if (_downloads is null || len != _downloadsLength)
        {
            _downloads = await ReadLinesAsync<DownloadRecord>(DownloadsLog, ct).ConfigureAwait(false);
            _downloadsLength = len;
        }
        return _downloads;
    }

    private static async Task AppendAsync<T>(string path, T value, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var line = JsonSerializer.Serialize(value, Line) + "\n";
        await File.AppendAllTextAsync(path, line, new UTF8Encoding(false), ct).ConfigureAwait(false);
    }

    private static readonly JsonSerializerOptions Line = new(Definition.Json) { WriteIndented = false };

    private static async Task<List<T>> ReadLinesAsync<T>(string path, CancellationToken ct)
    {
        var list = new List<T>();
        if (!File.Exists(path)) return list;
        foreach (var line in await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var v = JsonSerializer.Deserialize<T>(line, Definition.Json);
                if (v is not null) list.Add(v);
            }
            catch (JsonException)
            {
                // 途中で書きかけになった行は飛ばす (残りの履歴は読める)
            }
        }
        return list;
    }

    public async Task<DownloadRecord?> LatestAsync(string sourceId, CancellationToken ct = default) =>
        (await DownloadsAsync(ct).ConfigureAwait(false))
        .Where(r => r.SourceId == sourceId && r.Succeeded)
        .OrderBy(r => r.FetchedAt)
        .LastOrDefault();

    public async Task<List<DownloadRecord>> ListDownloadsAsync(string? sourceId = null, int max = 500, CancellationToken ct = default) =>
        (await DownloadsAsync(ct).ConfigureAwait(false))
        .Where(r => sourceId is null || r.SourceId == sourceId)
        .OrderByDescending(r => r.FetchedAt)
        .Take(max)
        .Select(r =>
        {
            r.Store = StoreKind.File;
            return r;
        })
        .ToList();

    public async Task<byte[]?> LoadContentAsync(DownloadRecord record, CancellationToken ct = default)
    {
        if (record.ContentPath is null) return null;
        var path = Path.Combine(Root, record.ContentPath);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false) : null;
    }

    public async Task<List<FeedItem>> LoadItemsAsync(DownloadRecord record, CancellationToken ct = default) =>
        await ReadJsonAsync<List<FeedItem>>(Path.Combine(HistoryDir, "items", record.Key + ".json"), ct).ConfigureAwait(false) ?? [];

    public async Task<List<FactCheckRecord>> LoadFactChecksAsync(DownloadRecord record, CancellationToken ct = default) =>
        await ReadJsonAsync<List<FactCheckRecord>>(Path.Combine(HistoryDir, "checks", record.Key + ".json"), ct).ConfigureAwait(false) ?? [];

    private static async Task<T?> ReadJsonAsync<T>(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) return default;
        return JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), Definition.Json);
    }

    public async Task SaveDefinitionVersionAsync(DefinitionVersionRecord record, string json, CancellationToken ct = default)
    {
        await EnsureReadyAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stamp = record.AppliedAt.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff");
            record.Key = $"v{record.Version:0000}_{stamp}";
            var rel = Path.Combine("definitions", "history", record.Key + ".json");
            await File.WriteAllTextAsync(Path.Combine(Root, rel), json, new UTF8Encoding(false), ct).ConfigureAwait(false);
            record.FilePath = rel;
            await AppendAsync(DefinitionsLog, record, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<List<DefinitionVersionRecord>> ListDefinitionVersionsAsync(CancellationToken ct = default) =>
        (await ReadLinesAsync<DefinitionVersionRecord>(DefinitionsLog, ct).ConfigureAwait(false)).OrderByDescending(r => r.AppliedAt).ToList();

    public async Task<string?> LoadDefinitionJsonAsync(DefinitionVersionRecord record, CancellationToken ct = default)
    {
        if (record.FilePath is null) return null;
        var path = Path.Combine(Root, record.FilePath);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, ct).ConfigureAwait(false) : null;
    }

    public async Task SaveAssessmentAsync(AssessmentRecord record, CancellationToken ct = default)
    {
        record.Key = record.SavedAt.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff") + "_" + SafeName(record.PatternId);
        await AppendAsync(AssessmentsLog, record, ct).ConfigureAwait(false);
    }

    public async Task<List<AssessmentRecord>> ListAssessmentsAsync(string? patternId = null, CancellationToken ct = default) =>
        (await ReadLinesAsync<AssessmentRecord>(AssessmentsLog, ct).ConfigureAwait(false))
        .Where(a => patternId is null || a.PatternId == patternId)
        .OrderByDescending(a => a.SavedAt)
        .ToList();

    public Task LogAsync(OperationRecord record, CancellationToken ct = default) => AppendAsync(OperationsLog, record, ct);

    public async Task<List<OperationRecord>> ListOperationsAsync(int max = 500, CancellationToken ct = default) =>
        (await ReadLinesAsync<OperationRecord>(OperationsLog, ct).ConfigureAwait(false)).OrderByDescending(o => o.At).Take(max).ToList();
}
