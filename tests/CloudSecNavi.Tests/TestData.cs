using CloudSecNavi.Core.Fetch;
using CloudSecNavi.Core.Model;

namespace CloudSecNavi.Tests;

/// <summary>テスト用の小さな定義と、ネットワークを使わない取得の代役。</summary>
public static class TestData
{
    public const string PageUrl = "https://docs.aws.amazon.com/vpn/latest/clientvpn-admin/what-is.html";
    public const string Anchor1 = "AWS Client VPN is a managed client-based VPN service";
    public const string Anchor2 = "You can access your resources from any location using an OpenVPN-based VPN client";

    public static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    public static byte[] FixtureBytes(string name) => File.ReadAllBytes(Fixture(name));

    public static Definition Small()
    {
        var p = new Pattern
        {
            Id = "aws-client-vpn",
            Cloud = "AWS",
            Name = "AWS Client VPN",
            Category = "リモートアクセス VPN",
            Summary = "社外端末から VPC へ",
            Devices = DefinitionValidator.DeviceIds.Select(d => new DeviceSupport { Device = d, Support = d == "ios" ? "条件付き" : d is "onprem" or "iot" ? "対象外" : "可", Note = "n" }).ToList(),
            Hops =
            [
                new Hop { Id = "h1", Kind = "device", Name = "利用者端末", Zone = "社外", Security = ["端末証明書"], Logs = [] },
                new Hop { Id = "h2", Kind = "internet", Name = "インターネット", Zone = "インターネット", Protocol = "OpenVPN UDP 443" },
                new Hop { Id = "h3", Kind = "gateway", Name = "Client VPN エンドポイント", Zone = "AWS", Security = ["相互証明書認証", "認可ルール"], Logs = ["接続ログ"] },
                new Hop { Id = "h4", Kind = "workload", Name = "業務システム", Zone = "AWS", Logs = ["CloudTrail"] },
                new Hop { Id = "h5", Kind = "identity", Name = "IdP", Zone = "社外" },
            ],
            Controls =
            [
                new ControlDef { Id = "c1", Layer = "ID・認証", Title = "相互証明書認証", Level = "必須", FactRef = "f1" },
                new ControlDef { Id = "c2", Layer = "アクセス制御", Title = "認可ルール", Level = "推奨" },
                new ControlDef { Id = "c3", Layer = "監視・ログ", Title = "接続ログ", Level = "任意" },
            ],
            Logs = [new LogDef { Id = "l1", Name = "接続ログ", Service = "CloudWatch Logs", Hop = "h3", DefaultOn = false, Answers = ["誰が接続したか"] }],
            Threats =
            [
                new Threat { Name = "なりすまし", Mitigations = ["c1"] },
                new Threat { Name = "横移動", Mitigations = ["c2", "c3"] },
            ],
            Facts =
            [
                new FactDef { Id = "f1", Url = PageUrl, Anchor = Anchor1, Ja = "マネージド VPN" },
                new FactDef { Id = "f2", Url = PageUrl, Anchor = Anchor2, Ja = "OpenVPN クライアント" },
            ],
            WatchKeywords = ["Client VPN", "OpenVPN", "VPN"],
        };
        var d = new Definition
        {
            Version = 1,
            CapturedAt = "2026-10-24",
            Devices = DefinitionValidator.DeviceIds.Select(id => new DeviceDef { Id = id, Name = id }).ToList(),
            Patterns = [p],
            PlatformLogs = [new LogDef { Id = "aws-trail", Cloud = "AWS", Name = "CloudTrail", Service = "S3", DefaultOn = true, FactRef = "pf1" }],
            PlatformControls = [new ControlDef { Id = "aws-root-mfa", Cloud = "AWS", Layer = "ID・認証", Title = "ルートの MFA", Level = "必須", FactRef = "pf1" }],
            Facts = [new FactDef { Id = "pf1", Url = "https://docs.aws.amazon.com/awscloudtrail/latest/userguide/cloudtrail-user-guide.html", Anchor = "CloudTrail", Ja = "x" }],
            Sources =
            [
                new SourceDef { Id = "kev", Name = "KEV", Kind = "kev", Url = "https://example.com/kev.json", Keywords = ["Fortinet", "VPN"] },
                new SourceDef { Id = "msrc", Name = "MSRC", Kind = "rss", Url = "https://example.com/rss", Cloud = "Azure", Keywords = ["Remote Desktop"] },
                new SourceDef { Id = "ip", Name = "AWS IP", Kind = "aws-ip-ranges", Url = "https://example.com/ip.json", Cloud = "AWS" },
                new SourceDef { Id = "tags", Name = "Tags", Kind = "azure-service-tags", Url = "https://example.com/details", Cloud = "Azure" },
                new SourceDef { Id = "nvd", Name = "NVD", Kind = "nvd", Url = "https://example.com/nvd" },
            ],
            NvdKeywords = ["OpenVPN", "FortiOS"],
        };
        return d;
    }

    public static string PageMarkdown(bool withAnchor2 = true) =>
        "# What is AWS Client VPN?\n\n" + Anchor1 + " that enables you to securely access your AWS resources.\n\n"
        + (withAnchor2 ? Anchor2 + ".\n" : "You can access your resources from any location using a VPN client.\n");
}

/// <summary>URL ごとに決めた応答を返す取得の代役。呼ばれた URL を記録する。</summary>
public sealed class FakeFetcher : IFetcher
{
    public Dictionary<string, Func<FetchResult>> Map { get; } = new(StringComparer.Ordinal);
    public List<string> Calls { get; } = [];

    public Task<FetchResult> GetAsync(string url, CancellationToken ct = default)
    {
        Calls.Add(url);
        foreach (var (k, f) in Map)
            if (url.StartsWith(k, StringComparison.Ordinal)) return Task.FromResult(f() with { Url = url });
        return Task.FromResult(new FetchResult(url, 404, "text/plain", [], "HTTP 404 Not Found"));
    }

    public void Set(string prefix, byte[] body, string type = "application/json") =>
        Map[prefix] = () => new FetchResult(prefix, 200, type, body, null);

    public void Set(string prefix, string body, string type = "text/markdown") => Set(prefix, System.Text.Encoding.UTF8.GetBytes(body), type);
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csn-test-" + Guid.NewGuid().ToString("N")[..10]);

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (IOException)
        {
        }
    }
}
