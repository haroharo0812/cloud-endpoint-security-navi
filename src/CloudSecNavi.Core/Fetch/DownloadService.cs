using System.Globalization;
using System.Text;
using System.Text.Json;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Core.Fetch;

/// <summary>1 つの情報源を 1 つの保存先へダウンロードした結果。</summary>
public sealed record DownloadOutcome(SourceDef Source, StoreKind Store, DownloadRecord? Record, string? StoreError)
{
    public IReadOnlyList<FactCheckRecord> Checks { get; init; } = [];
    public IReadOnlyList<FeedItem> Items { get; init; } = [];

    public bool Ok => StoreError is null && Record is { Succeeded: true };
}

/// <summary>
/// 手動ダウンロード。利用者が選んだ情報源を取得し、利用者が選んだ保存先 (ファイル / SQL Server / 両方) へ、
/// それぞれの保存先にある前回分と比べた結果とともに記録する。自動では動かない。
/// </summary>
public sealed class DownloadService(IFetcher fetcher, Definition definition, string operatorName)
{
    /// <summary>NVD は API キーなしだと 30 秒に 5 回まで。間を空けて順に問い合わせる。</summary>
    public TimeSpan NvdInterval { get; init; } = TimeSpan.FromSeconds(6.5);

    public int NvdDays { get; init; } = 30;

    public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.Now;

    public async Task<List<DownloadOutcome>> RunAsync(IReadOnlyList<SourceDef> sources, IReadOnlyList<IHistoryStore> stores,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var outcomes = new List<DownloadOutcome>();
        var ready = new List<IHistoryStore>();
        foreach (var s in stores)
        {
            try
            {
                await s.EnsureReadyAsync(ct).ConfigureAwait(false);
                ready.Add(s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                progress?.Report($"{StoreNames.Name(s.Kind)} を使えない: {ex.Message}");
                foreach (var src in sources) outcomes.Add(new DownloadOutcome(src, s.Kind, null, ex.Message));
            }
        }
        if (ready.Count == 0) return outcomes;

        for (var i = 0; i < sources.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var src = sources[i];
            progress?.Report($"[{i + 1}/{sources.Count}] {src.Name} を取得中…");
            var (fetched, body) = await FetchAsync(src, progress, ct).ConfigureAwait(false);
            foreach (var store in ready)
            {
                try
                {
                    var (rec, analysis) = await RecordAsync(src, fetched, body, store, ct).ConfigureAwait(false);
                    outcomes.Add(new DownloadOutcome(src, store.Kind, rec, null) { Checks = analysis?.Checks ?? [], Items = analysis?.Items ?? [] });
                    progress?.Report($"  → {StoreNames.Name(store.Kind)}: {rec.Change} ・ {rec.Summary}{(rec.Error is null ? "" : " ・ " + rec.Error)}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    outcomes.Add(new DownloadOutcome(src, store.Kind, null, ex.Message));
                    progress?.Report($"  → {StoreNames.Name(store.Kind)}: 保存できなかった ({ex.Message})");
                }
            }
        }

        foreach (var store in ready)
        {
            var mine = outcomes.Where(o => o.Store == store.Kind).ToList();
            try
            {
                await store.LogAsync(new OperationRecord
                {
                    At = Clock(),
                    Operator = operatorName,
                    Machine = Environment.MachineName,
                    Action = "手動ダウンロード",
                    Detail = $"{mine.Count} 件 (成功 {mine.Count(o => o.Ok)}・失敗 {mine.Count(o => !o.Ok)}・変化あり {mine.Count(o => o.Record?.Change is "変化あり" or "要確認")}) 定義 v{definition.Version}",
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                progress?.Report($"{StoreNames.Name(store.Kind)} に操作履歴を書けなかった: {ex.Message}");
            }
        }
        return outcomes;
    }

    private async Task<(FetchResult Result, byte[] Body)> FetchAsync(SourceDef src, IProgress<string>? progress, CancellationToken ct)
    {
        switch (src.Kind)
        {
            case "nvd":
                return await FetchNvdAsync(src, progress, ct).ConfigureAwait(false);
            case "azure-service-tags":
            {
                // 案内ページから、その週の JSON の URL を拾ってから取りに行く
                var page = await fetcher.GetAsync(src.Url, ct).ConfigureAwait(false);
                if (!page.Ok) return (page, page.Body);
                var jsonUrl = FeedParsers.FindServiceTagsJsonUrl(FeedParsers.Utf8(page.Body));
                if (jsonUrl is null) return (page with { Error = "案内ページにサービス タグ JSON の URL が見つからない" }, []);
                progress?.Report($"  サービス タグ JSON: {jsonUrl}");
                var json = await fetcher.GetAsync(jsonUrl, ct).ConfigureAwait(false);
                return (json, json.Body);
            }
            default:
            {
                var url = src.Kind == "page" ? Official.OfficialText.FetchUrlOf(src.Url) : src.Url;
                var r = await fetcher.GetAsync(url, ct).ConfigureAwait(false);
                return (r, r.Body);
            }
        }
    }

    /// <summary>NVD を検索語ごとに問い合わせ、要る部分だけを 1 つの JSON にまとめる。</summary>
    private async Task<(FetchResult, byte[])> FetchNvdAsync(SourceDef src, IProgress<string>? progress, CancellationToken ct)
    {
        var keywords = definition.NvdKeywords.Count > 0 ? definition.NvdKeywords : src.Keywords;
        var end = Clock().ToUniversalTime();
        var start = end.AddDays(-Math.Clamp(NvdDays, 1, 120));
        string Iso(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        using var ms = new MemoryStream();
        var status = 200;
        var errors = new List<string>();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("generatedAt", Clock().ToString("o", CultureInfo.InvariantCulture));
            w.WriteString("pubStartDate", Iso(start));
            w.WriteString("pubEndDate", Iso(end));
            w.WriteStartArray("results");
            for (var i = 0; i < keywords.Count; i++)
            {
                if (i > 0) await Task.Delay(NvdInterval, ct).ConfigureAwait(false);
                var kw = keywords[i];
                progress?.Report($"  NVD 検索 [{i + 1}/{keywords.Count}] {kw}");
                var url = $"{src.Url.TrimEnd('?')}?keywordSearch={Uri.EscapeDataString(kw)}&pubStartDate={Iso(start)}&pubEndDate={Iso(end)}&resultsPerPage=200";
                var r = await fetcher.GetAsync(url, ct).ConfigureAwait(false);
                w.WriteStartObject();
                w.WriteString("keyword", kw);
                w.WriteNumber("status", r.Status);
                if (r.Ok)
                {
                    using var doc = JsonDocument.Parse(Datasets.NoBom(r.Body));
                    FeedParsers.WriteNvdCompact(w, doc.RootElement);
                }
                else
                {
                    errors.Add($"{kw}: {r.Error}");
                    status = r.Status == 0 ? 0 : r.Status;
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        var body = ms.ToArray();
        // 一部の検索語だけ失敗したときは、取れた分を保存して失敗した語を記録に残す
        var allFailed = errors.Count == keywords.Count && keywords.Count > 0;
        var result = new FetchResult(src.Url, allFailed ? status : 200, "application/json", body,
            errors.Count == 0 ? null : allFailed ? string.Join(" / ", errors) : null);
        return (result with { ContentType = errors.Count == 0 || allFailed ? "application/json" : "application/json; partial" }, body);
    }

    private async Task<(DownloadRecord, Analysis?)> RecordAsync(SourceDef src, FetchResult fetched, byte[] body, IHistoryStore store, CancellationToken ct)
    {
        var rec = new DownloadRecord
        {
            SourceId = src.Id,
            SourceName = src.Name,
            SourceKind = src.Kind,
            Url = fetched.Url,
            FetchedAt = Clock(),
            HttpStatus = fetched.Status,
            ContentType = fetched.ContentType,
            Bytes = body.LongLength,
            Operator = operatorName,
            Machine = Environment.MachineName,
            DefinitionVersion = definition.Version,
        };
        if (!fetched.Ok)
        {
            rec.Change = "失敗";
            rec.Error = fetched.Error ?? $"HTTP {fetched.Status}";
            rec.Summary = "取得できなかった";
            rec.Sha256 = Analyzer.Sha256([]);
            await store.SaveDownloadAsync(rec, null, [], [], ct).ConfigureAwait(false);
            return (rec, null);
        }

        var prev = await store.LatestAsync(src.Id, ct).ConfigureAwait(false);
        var prevBody = prev is null ? null : await store.LoadContentAsync(prev, ct).ConfigureAwait(false);
        Analysis a;
        try
        {
            a = Analyzer.Analyze(src, body, prevBody, definition);
        }
        catch (Exception ex) when (ex is JsonException or System.Xml.XmlException or InvalidDataException or KeyNotFoundException or InvalidOperationException)
        {
            // 形式が変わって読めないときも本文は残す (後で人が確かめられるように)
            rec.Change = "要確認";
            rec.Sha256 = Analyzer.Sha256(body);
            rec.PrevSha256 = prev?.Sha256;
            rec.Summary = $"本文を読み取れなかった ({ex.GetType().Name}: {ex.Message})";
            await store.SaveDownloadAsync(rec, body, [], [], ct).ConfigureAwait(false);
            return (rec, null);
        }

        rec.Sha256 = a.Sha256;
        rec.PrevSha256 = prev?.Sha256;
        rec.Summary = a.Summary;
        rec.ItemCount = a.ItemCount;
        rec.NewItemCount = a.NewCount;
        rec.MatchedCount = a.MatchedCount;
        rec.FactTotal = a.Checks.Count;
        rec.FactMissing = a.FactMissing;
        rec.Change = a.FactMissing > 0 ? "要確認"
            : prev is null ? "初回"
            : prev.Sha256 == a.Sha256 ? "変化なし"
            : "変化あり";
        if (fetched.ContentType.EndsWith("partial", StringComparison.Ordinal)) rec.Summary += " ・ 一部の検索語は失敗";
        await store.SaveDownloadAsync(rec, body, a.Checks, a.Items, ct).ConfigureAwait(false);
        return (rec, a);
    }

    /// <summary>保存済みの本文 2 つを、比べやすい文字列にする (公式ページは正規化した本文)。</summary>
    public static string ComparableText(string kind, byte[] body)
    {
        if (kind == "page") return Analyzer.NormalizedPage(body) ?? "";
        var text = Analyzer.TextOf(body);
        if (kind is "kev" or "nvd" or "aws-ip-ranges" or "azure-service-tags")
        {
            try
            {
                using var doc = JsonDocument.Parse(Datasets.NoBom(body));
                return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            catch (JsonException)
            {
                return text;
            }
        }
        return text.Replace("><", ">\n<", StringComparison.Ordinal);
    }

    public static string Utf8(byte[] b) => Encoding.UTF8.GetString(b);
}
