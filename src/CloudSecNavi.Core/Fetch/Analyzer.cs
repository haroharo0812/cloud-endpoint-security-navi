using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Official;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Core.Fetch;

/// <summary>取得した本文を情報源の種類ごとに読み、前回と比べた結果。</summary>
public sealed class Analysis
{
    public string Sha256 { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<FactCheckRecord> Checks { get; } = [];

    /// <summary>保存する項目 (新着か、方式に関係するもの)。</summary>
    public List<FeedItem> Items { get; } = [];

    public int ItemCount { get; set; }
    public int NewCount { get; set; }
    public int MatchedCount { get; set; }
    public int FactMissing => Checks.Count(c => !c.Found);
}

/// <summary>項目を方式に結び付ける (方式の WatchKeywords と情報源の Keywords)。</summary>
public static class KeywordMatcher
{
    /// <summary>短い英字の語 (VPN・SSM など) は単語の区切りで照合し、誤一致を減らす。</summary>
    public static bool Hit(string text, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return false;
        if (keyword.Length <= 5 && keyword.All(c => c < 128))
            return Regex.IsMatch(text, $@"(?<![A-Za-z0-9]){Regex.Escape(keyword)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>方式への結び付けを item に書き込み、情報源として関係があるか (保存対象か) を返す。</summary>
    public static bool Apply(FeedItem item, Definition def, SourceDef source)
    {
        var text = $"{item.Title}\n{item.Category}\n{item.Summary}";
        item.MatchedPatterns.Clear();
        item.MatchedKeywords.Clear();
        foreach (var p in def.Patterns)
        {
            if (source.Cloud is "AWS" or "Azure" && p.Cloud != source.Cloud) continue;
            var hits = p.WatchKeywords.Where(k => Hit(text, k)).ToList();
            if (hits.Count == 0) continue;
            item.MatchedPatterns.Add(p.Id);
            foreach (var h in hits)
                if (!item.MatchedKeywords.Contains(h, StringComparer.OrdinalIgnoreCase)) item.MatchedKeywords.Add(h);
        }
        var sourceHit = source.Keywords.Where(k => Hit(text, k)).ToList();
        foreach (var h in sourceHit)
            if (!item.MatchedKeywords.Contains(h, StringComparer.OrdinalIgnoreCase)) item.MatchedKeywords.Add(h);
        return source.Keywords.Count == 0 || sourceHit.Count > 0 || item.MatchedPatterns.Count > 0;
    }
}

public static class Analyzer
{
    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>公式ページの情報源 id (URL から決まる)。</summary>
    public static string PageId(string url) => "doc-" + Sha256(Encoding.UTF8.GetBytes(url))[..12];

    /// <summary>facts の URL から、公式ページの情報源を作る。</summary>
    public static List<SourceDef> PageSources(Definition def) =>
        def.FactUrls.Select(u => new SourceDef
        {
            Id = PageId(u),
            Name = PageName(u),
            Kind = "page",
            Url = u,
            Publisher = u.Contains("amazon", StringComparison.Ordinal) ? "AWS" : "Microsoft",
            Trust = "クラウド事業者の公式ドキュメント",
            Cloud = u.Contains("amazon", StringComparison.Ordinal) ? "AWS" : "Azure",
            Description = "定義の裏付け (一節) が載っている公式ページ",
        }).ToList();

    public static string PageName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var segs = u.AbsolutePath.Trim('/').Split('/');
        var tail = string.Join("/", segs.Skip(Math.Max(0, segs.Length - 3)));
        return $"{u.Host.Replace("docs.aws.amazon.com", "AWS Docs").Replace("learn.microsoft.com", "MS Learn")} {tail}";
    }

    public static string TextOf(byte[] body) => Encoding.UTF8.GetString(body).TrimStart('﻿');

    /// <summary>比較に使う本文 (公式ページは正規化した文字列、それ以外は null = バイト列のまま)。</summary>
    public static string? NormalizedPage(byte[] body)
    {
        var raw = TextOf(body);
        return OfficialText.Normalize(raw, OfficialText.LooksLikeHtml(raw));
    }

    /// <summary>facts のうち、この URL を出典とするもの (方式 id 付き)。</summary>
    public static IEnumerable<(FactDef Fact, string PatternId)> FactsOf(Definition def, string url) =>
        def.Facts.Where(f => f.Url == url).Select(f => (f, "(共通)"))
            .Concat(def.Patterns.SelectMany(p => p.Facts.Where(f => f.Url == url).Select(f => (f, p.Id))));

    public static Analysis Analyze(SourceDef source, byte[] body, byte[]? previous, Definition def)
    {
        var a = new Analysis();
        switch (source.Kind)
        {
            case "page":
            {
                var text = NormalizedPage(body)!;
                a.Sha256 = Sha256(Encoding.UTF8.GetBytes(text));
                var squashed = OfficialText.Squash(text);
                foreach (var (fact, pid) in FactsOf(def, source.Url))
                {
                    var found = squashed.Contains(OfficialText.Squash(fact.Anchor), StringComparison.Ordinal);
                    a.Checks.Add(new FactCheckRecord
                    {
                        FactId = fact.Id,
                        PatternId = pid,
                        Url = source.Url,
                        Found = found,
                        Nearest = found ? [] : OfficialText.Nearest(text, fact.Anchor),
                    });
                }
                var title = OfficialText.TitleOf(text);
                if (title.Length == 0)
                {
                    // learn.microsoft.com などの HTML は <title> を使う (「 | Microsoft Learn」は落とす)
                    var m = System.Text.RegularExpressions.Regex.Match(TextOf(body), @"<title>([^<]{1,300})</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success) title = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Split(" | ")[0].Trim();
                }
                a.Summary = $"一節 {a.Checks.Count - a.FactMissing}/{a.Checks.Count} 一致" + (title.Length > 0 ? $" ・ {title}" : "");
                return a;
            }
            case "kev":
            {
                a.Sha256 = Sha256(body);
                var (ver, items) = FeedParsers.ParseKev(body);
                var prevKeys = previous is null ? null : FeedParsers.ParseKev(previous).Items.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
                Collect(a, items, prevKeys, def, source);
                a.Summary = $"カタログ版 {ver} ・ 全 {a.ItemCount} 件 ・ 新規 {a.NewCount} 件 ・ 方式に関係 {a.MatchedCount} 件";
                return a;
            }
            case "nvd":
            {
                a.Sha256 = Sha256(body);
                var items = FeedParsers.ParseNvdBundle(body);
                var prevKeys = previous is null ? null : FeedParsers.ParseNvdBundle(previous).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
                Collect(a, items, prevKeys, def, source, keepAll: true);
                a.Summary = $"CVE {a.ItemCount} 件 ・ 新規 {a.NewCount} 件 ・ 方式に関係 {a.MatchedCount} 件";
                return a;
            }
            case "aws-ip-ranges":
            {
                a.Sha256 = Sha256(body);
                var now = Datasets.ParseAwsIpRanges(body);
                var before = previous is null ? null : Datasets.ParseAwsIpRanges(previous);
                var items = Datasets.DiffAwsIpRanges(now, before);
                foreach (var i in items) KeywordMatcher.Apply(i, def, source);
                a.Items.AddRange(items);
                a.ItemCount = items.Count;
                a.NewCount = items.Count(i => i.IsNew);
                a.MatchedCount = items.Count(i => i.MatchedPatterns.Count > 0);
                a.Summary = $"syncToken {now.SyncToken} ({now.CreateDate}) ・ 全 {now.Total} 件 ・ 東京/大阪/GLOBAL {now.Watched.Count} 件"
                            + (before is null ? "" : $" ・ 前回から変化した組 {items.Count}");
                return a;
            }
            case "azure-service-tags":
            {
                a.Sha256 = Sha256(body);
                var now = Datasets.ParseServiceTags(body);
                var before = previous is null ? null : Datasets.ParseServiceTags(previous);
                var items = Datasets.DiffServiceTags(now, before);
                foreach (var i in items) KeywordMatcher.Apply(i, def, source);
                a.Items.AddRange(items);
                a.ItemCount = items.Count;
                a.NewCount = items.Count(i => i.IsNew);
                a.MatchedCount = items.Count(i => i.MatchedPatterns.Count > 0);
                a.Summary = $"変更番号 {now.ChangeNumber} ・ 全 {now.TagCount} タグ ・ 監視 {now.Watched.Count} タグ"
                            + (before is null ? "" : $" ・ 前回から変化 {items.Count} タグ");
                return a;
            }
            default:
            {
                a.Sha256 = Sha256(body);
                var items = FeedParsers.ParseFeed(body);
                var prevKeys = previous is null ? null : SafeKeys(previous);
                Collect(a, items, prevKeys, def, source);
                a.Summary = $"項目 {a.ItemCount} 件 ・ 新着 {a.NewCount} 件 ・ 関係あり {a.Items.Count} 件 ・ 方式に関係 {a.MatchedCount} 件";
                return a;
            }
        }
    }

    private static HashSet<string>? SafeKeys(byte[] previous)
    {
        try
        {
            return FeedParsers.ParseFeed(previous).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>新着・結び付けを判定し、保存する項目 (新着か、関係あり) を残す。新着は関係が無くても残す (見落とさないため)。</summary>
    private static void Collect(Analysis a, List<FeedItem> items, HashSet<string>? prevKeys, Definition def, SourceDef source, bool keepAll = false)
    {
        a.ItemCount = items.Count;
        foreach (var i in items)
        {
            i.IsNew = prevKeys is not null && !prevKeys.Contains(i.Key);
            var relevant = KeywordMatcher.Apply(i, def, source);
            if (i.IsNew) a.NewCount++;
            if (i.MatchedPatterns.Count > 0) a.MatchedCount++;
            if (keepAll || relevant || i.IsNew) a.Items.Add(i);
        }
    }
}
