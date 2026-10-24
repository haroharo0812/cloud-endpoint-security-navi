using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudSecNavi.Core.Model;

/// <summary>
/// 定義 (アプリが図解する内容のすべて)。接続方式ごとの NW 経路・セキュリティ対策・ログ・構築手順と、
/// それを裏付ける公式ページの一節 (facts)、手動で取りに行く情報源 (sources) をまとめたもの。
/// 定義は利用者が手動で取り込んだときだけ変わる (自動更新はしない)。
/// </summary>
public sealed class Definition
{
    /// <summary>定義の版。取り込み・編集のたびに 1 つ上げる。</summary>
    public int Version { get; set; } = 1;

    public string Title { get; set; } = "クラウド接続セキュリティナビ 定義";

    /// <summary>事前調査で公式ページを確かめた日 (yyyy-MM-dd)。</summary>
    public string CapturedAt { get; set; } = "";

    /// <summary>この版で何を変えたか。</summary>
    public string Note { get; set; } = "";

    public List<DeviceDef> Devices { get; set; } = [];

    public List<Pattern> Patterns { get; set; } = [];

    /// <summary>クラウド全体で取るべきログ (CloudTrail、アクティビティ ログなど)。</summary>
    public List<LogDef> PlatformLogs { get; set; } = [];

    /// <summary>どの方式でも前提になる対策 (ルートの MFA、条件付きアクセスなど)。</summary>
    public List<ControlDef> PlatformControls { get; set; } = [];

    /// <summary>PlatformLogs / PlatformControls の裏付け。</summary>
    public List<FactDef> Facts { get; set; } = [];

    /// <summary>手動で取りに行く情報源 (公式の更新情報・脆弱性情報・IP 範囲など)。</summary>
    public List<SourceDef> Sources { get; set; } = [];

    /// <summary>事前調査で確かめきれなかったこと・公式どうしの食い違い (推測で埋めずに残したもの)。</summary>
    public List<string> ResearchNotes { get; set; } = [];

    /// <summary>NVD を検索する語 (VPN 機器・リモート接続ソフトなど)。</summary>
    public List<string> NvdKeywords { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<FactDef> AllFacts => Facts.Concat(Patterns.SelectMany(p => p.Facts));

    public FactDef? Fact(string? id) => id is null ? null : AllFacts.FirstOrDefault(f => f.Id == id);

    public Pattern? Pattern(string id) => Patterns.FirstOrDefault(p => p.Id == id);

    public DeviceDef? Device(string id) => Devices.FirstOrDefault(d => d.Id == id);

    public SourceDef? Source(string id) => Sources.FirstOrDefault(s => s.Id == id);

    /// <summary>facts の URL を重複なく (公式ページの確認対象)。</summary>
    [JsonIgnore]
    public IEnumerable<string> FactUrls => AllFacts.Select(f => f.Url).Where(u => !string.IsNullOrEmpty(u)).Distinct(StringComparer.Ordinal);

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Definition Parse(string json) =>
        JsonSerializer.Deserialize<Definition>(json, Json) ?? throw new InvalidDataException("定義が空です。");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public Definition Clone() => Parse(ToJson());

    private static string? _bundledJson;

    /// <summary>実行ファイルに埋め込んだ定義 (2026-10-24 の事前調査)。</summary>
    public static Definition Bundled() => Parse(_bundledJson ??= ReadResource("definitions.json")
        ?? throw new InvalidDataException("埋め込みの定義が見つかりません。"));

    public static string? ReadResource(string name)
    {
        using var s = typeof(Definition).Assembly.GetManifestResourceStream(name);
        if (s is null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

public sealed class DeviceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>接続方式 1 つ (例: AWS Client VPN)。</summary>
public sealed class Pattern
{
    /// <summary>区分の並び (拠点 → 専用線 → リモート → ゼロトラスト → 仮想デスクトップ → 管理者 → 公開 → IoT)。</summary>
    public static readonly string[] CategoryOrder =
        ["拠点接続", "専用線接続", "リモートアクセス VPN", "ゼロトラスト(ZTNA)", "仮想デスクトップ", "管理者アクセス", "インターネット公開", "IoT"];

    public static int CategoryRank(string category)
    {
        var i = Array.IndexOf(CategoryOrder, category);
        return i < 0 ? CategoryOrder.Length : i;
    }

    public string Id { get; set; } = "";
    public string Cloud { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> UseCases { get; set; } = [];
    public List<DeviceSupport> Devices { get; set; } = [];
    public List<Hop> Hops { get; set; } = [];
    public List<ControlDef> Controls { get; set; } = [];
    public List<LogDef> Logs { get; set; } = [];
    public List<BuildStep> BuildSteps { get; set; } = [];
    public List<Threat> Threats { get; set; } = [];
    public List<LimitDef> Limits { get; set; } = [];
    public List<FactDef> Facts { get; set; } = [];

    /// <summary>脆弱性情報・お知らせをこの方式に結び付ける語 (製品名・プロトコル名)。</summary>
    public List<string> WatchKeywords { get; set; } = [];

    public DeviceSupport? Support(string device) => Devices.FirstOrDefault(d => d.Device == device);

    public Hop? Hop(string? id) => id is null ? null : Hops.FirstOrDefault(h => h.Id == id);

    public ControlDef? Control(string id) => Controls.FirstOrDefault(c => c.Id == id);

    public override string ToString() => $"[{Cloud}] {Name}";
}

public sealed class DeviceSupport
{
    public string Device { get; set; } = "";

    /// <summary>可 | 条件付き | 不可 | 対象外</summary>
    public string Support { get; set; } = "";

    public string Client { get; set; } = "";
    public string Note { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>NW 経路上の箱 1 つ。</summary>
public sealed class Hop
{
    public string Id { get; set; } = "";

    /// <summary>device | access | internet | edge | gateway | hub | firewall | workload | identity | management</summary>
    public string Kind { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>社外 | 社内拠点 | インターネット | 通信事業者網 | AWS | Azure | Microsoft 網 など。</summary>
    public string Zone { get; set; } = "";

    public string Protocol { get; set; } = "";
    public string Detail { get; set; } = "";
    public List<string> Security { get; set; } = [];
    public List<string> Logs { get; set; } = [];

    /// <summary>主経路の外 (上側) に描く hop か。</summary>
    [JsonIgnore]
    public bool IsSide => Kind is "identity" or "management";
}

public sealed class ControlDef
{
    public string Id { get; set; } = "";

    /// <summary>プラットフォーム共通の対策のときだけ (AWS | Azure)。</summary>
    public string? Cloud { get; set; }

    public string Layer { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";

    /// <summary>必須 | 推奨 | 任意</summary>
    public string Level { get; set; } = "";

    public string Setting { get; set; } = "";
    public string Threat { get; set; } = "";
    public string? FactRef { get; set; }

    /// <summary>評価の重み (必須 3・推奨 2・任意 1)。</summary>
    [JsonIgnore]
    public int Weight => Level switch { "必須" => 3, "推奨" => 2, _ => 1 };
}

public sealed class LogDef
{
    public string Id { get; set; } = "";
    public string? Cloud { get; set; }
    public string Name { get; set; } = "";
    public string Service { get; set; } = "";
    public string? Hop { get; set; }
    public string Records { get; set; } = "";
    public List<string> Answers { get; set; } = [];
    public string Enable { get; set; } = "";
    public bool? DefaultOn { get; set; }
    public string Retention { get; set; } = "";
    public string? FactRef { get; set; }
}

public sealed class BuildStep
{
    public int No { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Console { get; set; } = "";
    public string Cli { get; set; } = "";
    public string Security { get; set; } = "";
    public string? FactRef { get; set; }
}

public sealed class Threat
{
    [JsonPropertyName("threat")]
    public string Name { get; set; } = "";

    public string Impact { get; set; } = "";
    public List<string> Mitigations { get; set; } = [];
}

public sealed class LimitDef
{
    public string Text { get; set; } = "";
    public string? FactRef { get; set; }
}

/// <summary>公式ページの一節 (anchor) による裏付け 1 件。</summary>
public sealed class FactDef
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>ページ本文にそのまま載っている英文の一節。</summary>
    public string Anchor { get; set; } = "";

    /// <summary>この一節が述べていること (日本語)。</summary>
    public string Ja { get; set; } = "";
}

/// <summary>手動で取りに行く情報源 1 つ。</summary>
public sealed class SourceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>rss | kev | nvd | aws-ip-ranges | azure-service-tags | page</summary>
    public string Kind { get; set; } = "rss";

    public string Url { get; set; } = "";

    /// <summary>発行元 (例: CISA、Microsoft、AWS、JPCERT/CC)。</summary>
    public string Publisher { get; set; } = "";

    /// <summary>信頼の根拠 (公的機関 / クラウド事業者公式 など)。</summary>
    public string Trust { get; set; } = "";

    /// <summary>AWS | Azure | 共通</summary>
    public string Cloud { get; set; } = "共通";

    /// <summary>お知らせを絞り込む語 (空なら全件)。</summary>
    public List<string> Keywords { get; set; } = [];

    public string Description { get; set; } = "";

    public bool Enabled { get; set; } = true;
}
