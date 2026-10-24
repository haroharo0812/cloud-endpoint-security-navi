using System.Text.Json;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Core.Fetch;

/// <summary>
/// IP 範囲の一覧 (AWS ip-ranges.json と Azure サービス タグ)。
/// 通信制御 (SG・NSG・FW・プロキシの許可リスト) の根拠になるので、前回からの増減を項目にする。
/// </summary>
public static class Datasets
{
    public static ReadOnlyMemory<byte> NoBom(byte[] body) =>
        body.Length >= 3 && body[0] == 0xEF && body[1] == 0xBB && body[2] == 0xBF ? body.AsMemory(3) : body;

    /// <summary>AWS で見ておく地域 (東京・大阪・グローバル)。</summary>
    public static readonly string[] AwsRegions = ["ap-northeast-1", "ap-northeast-3", "GLOBAL"];

    public sealed record AwsIpRanges(string SyncToken, string CreateDate, int Total, HashSet<string> Watched);

    public static AwsIpRanges ParseAwsIpRanges(byte[] body)
    {
        using var doc = JsonDocument.Parse(NoBom(body));
        var r = doc.RootElement;
        var set = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        foreach (var (arr, key) in new[] { ("prefixes", "ip_prefix"), ("ipv6_prefixes", "ipv6_prefix") })
        {
            if (!r.TryGetProperty(arr, out var a)) continue;
            foreach (var p in a.EnumerateArray())
            {
                total++;
                var region = p.GetProperty("region").GetString() ?? "";
                if (!AwsRegions.Contains(region)) continue;
                set.Add($"{p.GetProperty("service").GetString()}|{region}|{p.GetProperty(key).GetString()}");
            }
        }
        return new AwsIpRanges(r.GetProperty("syncToken").GetString() ?? "", r.GetProperty("createDate").GetString() ?? "", total, set);
    }

    /// <summary>前回からの増減を、サービス × 地域ごとに 1 項目にまとめる。</summary>
    public static List<FeedItem> DiffAwsIpRanges(AwsIpRanges now, AwsIpRanges? before)
    {
        var items = new List<FeedItem>();
        var groups = now.Watched.Select(s => s.Split('|')).GroupBy(p => (Service: p[0], Region: p[1]));
        var beforeSet = before?.Watched ?? [];
        var all = now.Watched.Concat(beforeSet).Select(s => s.Split('|')).Select(p => (Service: p[0], Region: p[1])).Distinct()
            .OrderBy(k => k.Service, StringComparer.Ordinal).ThenBy(k => k.Region, StringComparer.Ordinal);
        foreach (var (service, region) in all)
        {
            var prefix = $"{service}|{region}|";
            var cur = now.Watched.Where(s => s.StartsWith(prefix, StringComparison.Ordinal)).Select(s => s[prefix.Length..]).ToHashSet();
            var old = beforeSet.Where(s => s.StartsWith(prefix, StringComparison.Ordinal)).Select(s => s[prefix.Length..]).ToHashSet();
            var added = cur.Except(old).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var removed = old.Except(cur).OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (before is not null && added.Count == 0 && removed.Count == 0) continue;
            items.Add(new FeedItem
            {
                Key = $"{service}|{region}|{now.SyncToken}",
                Title = before is null ? $"{service} ({region}) {cur.Count} 件" : $"{service} ({region}) +{added.Count} / -{removed.Count} (計 {cur.Count} 件)",
                Link = "https://ip-ranges.amazonaws.com/ip-ranges.json",
                Summary = before is null
                    ? string.Join(" ", cur.OrderBy(x => x, StringComparer.Ordinal).Take(30)) + (cur.Count > 30 ? " …" : "")
                    : "追加: " + (added.Count == 0 ? "なし" : string.Join(" ", added.Take(40)) + (added.Count > 40 ? " …" : ""))
                      + " / 削除: " + (removed.Count == 0 ? "なし" : string.Join(" ", removed.Take(40)) + (removed.Count > 40 ? " …" : "")),
                Category = service,
                IsNew = before is not null,
            });
        }
        return items;
    }

    /// <summary>Azure で見ておくサービス タグ (東日本・西日本の地域タグと、接続方式に関係するタグ)。</summary>
    public static bool IsWatchedTag(string name) =>
        name.EndsWith(".JapanEast", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".JapanWest", StringComparison.OrdinalIgnoreCase)
        || WatchedTags.Contains(name, StringComparer.OrdinalIgnoreCase);

    public static readonly string[] WatchedTags =
    [
        "AzureFrontDoor.Backend", "AzureFrontDoor.Frontend", "AzureFrontDoor.FirstParty", "GatewayManager", "AzureActiveDirectory",
        "WindowsVirtualDesktop", "AzureMonitor", "AzureIoTHub", "AzureLoadBalancer", "AzureCloud", "Storage", "AzureKeyVault",
        "AzureSentinel", "AzureSecurityCenter", "AzureResourceManager", "AzurePortal", "ApiManagement",
    ];

    public sealed record ServiceTags(int ChangeNumber, string Cloud, int TagCount, Dictionary<string, (int Change, HashSet<string> Prefixes)> Watched);

    public static ServiceTags ParseServiceTags(byte[] body)
    {
        using var doc = JsonDocument.Parse(NoBom(body));
        var r = doc.RootElement;
        var map = new Dictionary<string, (int, HashSet<string>)>(StringComparer.OrdinalIgnoreCase);
        var count = 0;
        foreach (var v in r.GetProperty("values").EnumerateArray())
        {
            count++;
            var name = v.GetProperty("name").GetString() ?? "";
            if (!IsWatchedTag(name)) continue;
            var props = v.GetProperty("properties");
            var set = props.GetProperty("addressPrefixes").EnumerateArray().Select(p => p.GetString() ?? "").ToHashSet(StringComparer.Ordinal);
            map[name] = (props.TryGetProperty("changeNumber", out var c) ? c.GetInt32() : 0, set);
        }
        return new ServiceTags(r.GetProperty("changeNumber").GetInt32(), r.TryGetProperty("cloud", out var cl) ? cl.GetString() ?? "" : "", count, map);
    }

    public static List<FeedItem> DiffServiceTags(ServiceTags now, ServiceTags? before)
    {
        var items = new List<FeedItem>();
        foreach (var name in now.Watched.Keys.Concat(before?.Watched.Keys ?? Enumerable.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var has = now.Watched.TryGetValue(name, out var cur);
            var had = before is not null && before.Watched.TryGetValue(name, out _);
            var old = had ? before!.Watched[name] : (0, new HashSet<string>());
            var curSet = has ? cur.Prefixes : [];
            var added = curSet.Except(old.Item2).ToList();
            var removed = old.Item2.Except(curSet).ToList();
            if (before is not null && added.Count == 0 && removed.Count == 0) continue;
            items.Add(new FeedItem
            {
                Key = $"{name}|{(has ? cur.Change : 0)}",
                Title = before is null
                    ? $"{name} 変更番号 {cur.Change} ({curSet.Count} 件)"
                    : $"{name} 変更番号 {old.Item1}→{(has ? cur.Change : 0)} +{added.Count} / -{removed.Count} (計 {curSet.Count} 件)",
                Link = "https://www.microsoft.com/en-us/download/details.aspx?id=56519",
                Summary = before is null
                    ? string.Join(" ", curSet.OrderBy(x => x, StringComparer.Ordinal).Take(20)) + (curSet.Count > 20 ? " …" : "")
                    : "追加: " + (added.Count == 0 ? "なし" : string.Join(" ", added.Take(40)) + (added.Count > 40 ? " …" : ""))
                      + " / 削除: " + (removed.Count == 0 ? "なし" : string.Join(" ", removed.Take(40)) + (removed.Count > 40 ? " …" : "")),
                Category = name,
                IsNew = before is not null,
            });
        }
        return items;
    }
}
