using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Core.Fetch;

/// <summary>
/// 取得した本文から項目を取り出す。RSS 2.0 / RSS 1.0 (RDF、JPCERT/CC・IPA) / Atom と、
/// CISA KEV (JSON)、NVD CVE API 2.0 (JSON)。
/// XML は DTD と外部実体を読まない設定で開く (XXE 対策)。
/// </summary>
public static partial class FeedParsers
{
    public static XDocument LoadXml(byte[] body)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
        };
        using var ms = new MemoryStream(body);
        using var reader = XmlReader.Create(ms, settings);
        return XDocument.Load(reader);
    }

    /// <summary>RSS 2.0・RSS 1.0 (RDF)・Atom のどれでも項目を取り出す。</summary>
    public static List<FeedItem> ParseFeed(byte[] body)
    {
        var doc = LoadXml(body);
        var root = doc.Root ?? throw new InvalidDataException("XML が空。");
        var list = new List<FeedItem>();
        IEnumerable<XElement> items = root.Name.LocalName switch
        {
            "feed" => root.Elements().Where(e => e.Name.LocalName == "entry"),
            "RDF" => root.Elements().Where(e => e.Name.LocalName == "item"),
            _ => root.Descendants().Where(e => e.Name.LocalName == "item"),
        };
        foreach (var e in items)
        {
            string? V(params string[] names) => e.Elements().FirstOrDefault(x => names.Contains(x.Name.LocalName))?.Value.Trim();
            var link = V("link");
            if (string.IsNullOrEmpty(link))
                link = e.Elements().FirstOrDefault(x => x.Name.LocalName == "link")?.Attribute("href")?.Value ?? "";
            if (string.IsNullOrEmpty(link)) link = e.Attribute(XName.Get("about", "http://www.w3.org/1999/02/22-rdf-syntax-ns#"))?.Value ?? "";
            var title = Clean(V("title") ?? "");
            var guid = V("guid", "id");
            var cats = e.Elements().Where(x => x.Name.LocalName is "category" or "subject")
                .Select(x => x.Attribute("term")?.Value ?? x.Value).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim());
            list.Add(new FeedItem
            {
                Key = !string.IsNullOrEmpty(guid) ? guid : !string.IsNullOrEmpty(link) ? link : title,
                Title = title,
                Link = link,
                Published = ParseDate(V("pubDate", "published", "updated", "date")),
                Summary = Shorten(Clean(V("description", "summary", "content", "encoded") ?? ""), 600),
                Category = string.Join(", ", cats.Distinct().Take(8)),
            });
        }
        return list;
    }

    /// <summary>HTML 断片をただの文字列にする。</summary>
    public static string Clean(string s)
    {
        if (s.Length == 0) return s;
        s = TagRx().Replace(s, " ");
        s = WebUtility.HtmlDecode(s);
        return SpaceRx().Replace(s, " ").Trim();
    }

    public static string Shorten(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public static DateTimeOffset? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) return d;
        // RFC 822 の "GMT"/"Z" 以外の略号 (PST・EDT など) は時差に置き換えてから読む
        var m = Rfc822Rx().Match(s);
        if (m.Success)
        {
            var zone = m.Groups[2].Value switch
            {
                "EST" => "-05:00", "EDT" => "-04:00", "CST" => "-06:00", "CDT" => "-05:00",
                "MST" => "-07:00", "MDT" => "-06:00", "PST" => "-08:00", "PDT" => "-07:00",
                "JST" => "+09:00", "UT" or "UTC" or "GMT" or "Z" => "+00:00", _ => null,
            };
            if (zone is not null && DateTimeOffset.TryParse(m.Groups[1].Value + " " + zone, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
        }
        return null;
    }

    /// <summary>CISA Known Exploited Vulnerabilities カタログ。</summary>
    public static (string CatalogVersion, List<FeedItem> Items) ParseKev(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var root = doc.RootElement;
        var version = root.TryGetProperty("catalogVersion", out var v) ? v.GetString() ?? "" : "";
        var list = new List<FeedItem>();
        if (root.TryGetProperty("vulnerabilities", out var arr))
        {
            foreach (var x in arr.EnumerateArray())
            {
                string S(string n) => x.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                var cve = S("cveID");
                var ransom = S("knownRansomwareCampaignUse");
                list.Add(new FeedItem
                {
                    Key = cve,
                    Title = $"{cve} {S("vulnerabilityName")}",
                    Link = $"https://nvd.nist.gov/vuln/detail/{cve}",
                    Published = ParseDate(S("dateAdded")),
                    Summary = $"{S("shortDescription")} 対応: {S("requiredAction")} (期限 {S("dueDate")})",
                    Category = $"{S("vendorProject")} / {S("product")}",
                    Severity = ransom.Equals("Known", StringComparison.OrdinalIgnoreCase) ? "悪用確認 (KEV)・ランサムウェアでの悪用あり" : "悪用確認 (KEV)",
                });
            }
        }
        return (version, list);
    }

    /// <summary>NVD の結果 (このアプリが複数の検索語の結果をまとめた JSON)。</summary>
    public static List<FeedItem> ParseNvdBundle(byte[] body)
    {
        using var doc = JsonDocument.Parse(Datasets.NoBom(body));
        var map = new Dictionary<string, FeedItem>(StringComparer.Ordinal);
        foreach (var r in doc.RootElement.GetProperty("results").EnumerateArray())
        {
            var kw = r.GetProperty("keyword").GetString() ?? "";
            if (!r.TryGetProperty("vulnerabilities", out var vulns)) continue;
            foreach (var x in vulns.EnumerateArray())
            {
                var item = ParseNvdCve(x.TryGetProperty("cve", out var c) ? c : x);
                if (item is null) continue;
                if (map.TryGetValue(item.Key, out var had))
                {
                    if (!had.Category.Contains(kw, StringComparison.Ordinal)) had.Category += ", " + kw;
                }
                else
                {
                    item.Category = "NVD 検索語: " + kw;
                    map[item.Key] = item;
                }
            }
        }
        return map.Values.OrderByDescending(i => i.Published).ToList();
    }

    public static FeedItem? ParseNvdCve(JsonElement cve)
    {
        if (!cve.TryGetProperty("id", out var idEl)) return null;
        var id = idEl.GetString() ?? "";
        var desc = "";
        if (cve.TryGetProperty("descriptions", out var ds))
            foreach (var d in ds.EnumerateArray())
                if (d.TryGetProperty("lang", out var l) && l.GetString() == "en") { desc = d.GetProperty("value").GetString() ?? ""; break; }
        var severity = "";
        if (cve.TryGetProperty("metrics", out var m))
        {
            foreach (var key in new[] { "cvssMetricV40", "cvssMetricV31", "cvssMetricV30" })
            {
                if (!m.TryGetProperty(key, out var arr) || arr.GetArrayLength() == 0) continue;
                var data = arr[0].GetProperty("cvssData");
                var score = data.TryGetProperty("baseScore", out var s) ? s.GetDouble().ToString("0.0", CultureInfo.InvariantCulture) : "?";
                var sev = data.TryGetProperty("baseSeverity", out var bs) ? bs.GetString() : arr[0].TryGetProperty("baseSeverity", out var bs2) ? bs2.GetString() : "";
                severity = $"CVSS {key[10..]} {score} {sev}".Trim();
                break;
            }
        }
        return new FeedItem
        {
            Key = id,
            Title = id + " " + Shorten(desc.Replace('\n', ' '), 120),
            Link = $"https://nvd.nist.gov/vuln/detail/{id}",
            Published = cve.TryGetProperty("published", out var p) ? ParseDate(p.GetString()) : null,
            Summary = Shorten(desc.Replace('\n', ' '), 800),
            Severity = severity,
        };
    }

    /// <summary>NVD の 1 回分の応答から、保存用に要る部分だけを残す (本文を軽くするため)。</summary>
    public static void WriteNvdCompact(Utf8JsonWriter w, JsonElement response)
    {
        w.WriteNumber("totalResults", response.TryGetProperty("totalResults", out var t) ? t.GetInt32() : 0);
        w.WriteStartArray("vulnerabilities");
        if (response.TryGetProperty("vulnerabilities", out var vulns))
        {
            foreach (var v in vulns.EnumerateArray())
            {
                if (!v.TryGetProperty("cve", out var c)) continue;
                w.WriteStartObject();
                w.WritePropertyName("cve");
                w.WriteStartObject();
                foreach (var name in new[] { "id", "published", "lastModified", "vulnStatus", "descriptions", "metrics" })
                    if (c.TryGetProperty(name, out var val))
                    {
                        w.WritePropertyName(name);
                        val.WriteTo(w);
                    }
                w.WriteEndObject();
                w.WriteEndObject();
            }
        }
        w.WriteEndArray();
    }

    /// <summary>Microsoft ダウンロード センターの案内ページから、サービス タグ JSON の URL を拾う。</summary>
    public static string? FindServiceTagsJsonUrl(string html)
    {
        var m = ServiceTagsRx().Match(html);
        return m.Success ? m.Value : null;
    }

    public static string Utf8(byte[] body) => Encoding.UTF8.GetString(body);

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex TagRx();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRx();

    [GeneratedRegex(@"^(.*\d{1,2}:\d{2}(?::\d{2})?)\s+([A-Z]{1,4})$")]
    private static partial Regex Rfc822Rx();

    [GeneratedRegex(@"https://download\.microsoft\.com/download/[^""'\s<>]+/ServiceTags_Public_\d{8}\.json", RegexOptions.IgnoreCase)]
    private static partial Regex ServiceTagsRx();
}
