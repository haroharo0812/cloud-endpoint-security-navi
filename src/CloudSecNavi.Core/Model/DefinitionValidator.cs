namespace CloudSecNavi.Core.Model;

/// <summary>取り込む定義の検査。誤りは取り込みを止め、警告は表示だけする。</summary>
public static class DefinitionValidator
{
    public static readonly string[] DeviceIds = ["windows", "mac", "linux", "ios", "android", "browser", "onprem", "iot"];
    public static readonly string[] SupportValues = ["可", "条件付き", "不可", "対象外"];
    public static readonly string[] Levels = ["必須", "推奨", "任意"];
    public static readonly string[] HopKinds = ["device", "access", "internet", "edge", "gateway", "hub", "firewall", "workload", "identity", "management"];
    public static readonly string[] SourceKinds = ["rss", "kev", "nvd", "aws-ip-ranges", "azure-service-tags", "page"];

    public sealed record Result(List<string> Errors, List<string> Warnings)
    {
        public bool Ok => Errors.Count == 0;
    }

    public static Result Validate(Definition d)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (d.Version < 1) errors.Add("version は 1 以上にする。");
        if (d.Patterns.Count == 0) errors.Add("patterns が 1 件もない。");

        Dup(d.Patterns.Select(p => p.Id), "方式 id", errors);
        Dup(d.AllFacts.Select(f => f.Id), "fact id", errors);
        Dup(d.Sources.Select(s => s.Id), "情報源 id", errors);

        var factIds = d.AllFacts.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        void Ref(string? id, string where)
        {
            if (!string.IsNullOrEmpty(id) && !factIds.Contains(id)) errors.Add($"{where}: factRef '{id}' に対応する fact がない。");
        }

        foreach (var f in d.AllFacts)
        {
            if (string.IsNullOrWhiteSpace(f.Url) || !Uri.TryCreate(f.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
                errors.Add($"fact {f.Id}: url は https の絶対 URL にする。");
            if (string.IsNullOrWhiteSpace(f.Anchor)) errors.Add($"fact {f.Id}: anchor が空。");
        }

        foreach (var p in d.Patterns)
        {
            var at = $"方式 {p.Id}";
            if (string.IsNullOrWhiteSpace(p.Id)) errors.Add("id が空の方式がある。");
            if (p.Cloud is not ("AWS" or "Azure")) errors.Add($"{at}: cloud は AWS か Azure。");
            if (string.IsNullOrWhiteSpace(p.Name)) errors.Add($"{at}: name が空。");

            foreach (var dev in DeviceIds)
                if (p.Support(dev) is null) warnings.Add($"{at}: 端末 {dev} の可否が無い。");
            foreach (var s in p.Devices)
            {
                if (!DeviceIds.Contains(s.Device)) errors.Add($"{at}: 未知の端末 '{s.Device}'。");
                if (!SupportValues.Contains(s.Support)) errors.Add($"{at}: 端末 {s.Device} の support '{s.Support}' は {string.Join("/", SupportValues)} のどれか。");
                Ref(s.FactRef, $"{at} 端末 {s.Device}");
            }

            if (p.Hops.Count(h => !h.IsSide) < 2) errors.Add($"{at}: 主経路の hop が 2 つ未満。");
            Dup(p.Hops.Select(h => h.Id), $"{at} の hop id", errors);
            var logNames = p.Logs.Select(l => l.Name).Concat(d.PlatformLogs.Select(l => l.Name)).ToHashSet(StringComparer.Ordinal);
            foreach (var h in p.Hops)
            {
                if (!HopKinds.Contains(h.Kind)) errors.Add($"{at} hop {h.Id}: kind '{h.Kind}' は未知。");
                foreach (var ln in h.Logs)
                    if (!logNames.Contains(ln)) warnings.Add($"{at} hop {h.Id}: ログ '{ln}' が logs に無い。");
            }

            Dup(p.Controls.Select(c => c.Id), $"{at} の対策 id", errors);
            foreach (var c in p.Controls)
            {
                if (!Levels.Contains(c.Level)) errors.Add($"{at} 対策 {c.Id}: level '{c.Level}' は 必須/推奨/任意 のどれか。");
                Ref(c.FactRef, $"{at} 対策 {c.Id}");
            }
            foreach (var l in p.Logs)
            {
                Ref(l.FactRef, $"{at} ログ {l.Id}");
                if (l.Hop is not null && p.Hop(l.Hop) is null) warnings.Add($"{at} ログ {l.Id}: hop '{l.Hop}' が無い。");
            }
            foreach (var b in p.BuildSteps) Ref(b.FactRef, $"{at} 手順 {b.No}");
            foreach (var lim in p.Limits) Ref(lim.FactRef, $"{at} 制約");
            var cids = p.Controls.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var t in p.Threats)
                foreach (var m in t.Mitigations)
                    if (!cids.Contains(m)) errors.Add($"{at} 脅威「{t.Name}」: 対策 '{m}' が controls に無い。");
        }

        foreach (var c in d.PlatformControls)
        {
            if (!Levels.Contains(c.Level)) errors.Add($"共通対策 {c.Id}: level '{c.Level}' は 必須/推奨/任意 のどれか。");
            Ref(c.FactRef, $"共通対策 {c.Id}");
        }
        foreach (var l in d.PlatformLogs) Ref(l.FactRef, $"共通ログ {l.Id}");

        foreach (var s in d.Sources)
        {
            if (!SourceKinds.Contains(s.Kind)) errors.Add($"情報源 {s.Id}: kind '{s.Kind}' は {string.Join("/", SourceKinds)} のどれか。");
            if (!Uri.TryCreate(s.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
                errors.Add($"情報源 {s.Id}: url は https の絶対 URL にする。");
        }

        return new Result(errors, warnings);
    }

    private static void Dup(IEnumerable<string> ids, string what, List<string> errors)
    {
        foreach (var g in ids.GroupBy(x => x, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"{what} '{g.Key}' が重複している。");
    }
}

/// <summary>2 つの定義の違い (取り込み前の確認に使う)。</summary>
public sealed class DefinitionDiff
{
    public List<string> AddedPatterns { get; } = [];
    public List<string> RemovedPatterns { get; } = [];
    public List<string> ChangedPatterns { get; } = [];
    public List<string> AddedFacts { get; } = [];
    public List<string> RemovedFacts { get; } = [];
    public List<string> ChangedFacts { get; } = [];
    public List<string> AddedSources { get; } = [];
    public List<string> RemovedSources { get; } = [];
    public List<string> ChangedSources { get; } = [];
    public bool OtherChanged { get; private set; }

    public bool IsEmpty =>
        AddedPatterns.Count + RemovedPatterns.Count + ChangedPatterns.Count + AddedFacts.Count + RemovedFacts.Count + ChangedFacts.Count
        + AddedSources.Count + RemovedSources.Count + ChangedSources.Count == 0 && !OtherChanged;

    public static DefinitionDiff Compute(Definition oldDef, Definition newDef)
    {
        var d = new DefinitionDiff();
        Compare(oldDef.Patterns, newDef.Patterns, p => p.Id, p => p.Name, Serialize, d.AddedPatterns, d.RemovedPatterns, d.ChangedPatterns);
        Compare(oldDef.AllFacts.ToList(), newDef.AllFacts.ToList(), f => f.Id, f => f.Id, f => f.Url + "\n" + f.Anchor + "\n" + f.Ja, d.AddedFacts, d.RemovedFacts, d.ChangedFacts);
        Compare(oldDef.Sources, newDef.Sources, s => s.Id, s => s.Name, Serialize, d.AddedSources, d.RemovedSources, d.ChangedSources);
        d.OtherChanged = Serialize(oldDef.PlatformLogs) != Serialize(newDef.PlatformLogs)
                         || Serialize(oldDef.PlatformControls) != Serialize(newDef.PlatformControls)
                         || Serialize(oldDef.Devices) != Serialize(newDef.Devices)
                         || Serialize(oldDef.NvdKeywords) != Serialize(newDef.NvdKeywords);
        return d;
    }

    private static string Serialize<T>(T o) => System.Text.Json.JsonSerializer.Serialize(o, Definition.Json);

    private static void Compare<T>(List<T> a, List<T> b, Func<T, string> key, Func<T, string> label, Func<T, string> body,
        List<string> added, List<string> removed, List<string> changed)
    {
        var oldMap = a.GroupBy(key).ToDictionary(g => g.Key, g => g.First());
        var newMap = b.GroupBy(key).ToDictionary(g => g.Key, g => g.First());
        foreach (var (k, v) in newMap)
        {
            if (!oldMap.TryGetValue(k, out var o)) added.Add($"{k} {label(v)}".Trim());
            else if (body(o) != body(v)) changed.Add($"{k} {label(v)}".Trim());
        }
        foreach (var (k, v) in oldMap)
            if (!newMap.ContainsKey(k)) removed.Add($"{k} {label(v)}".Trim());
    }

    public IEnumerable<string> Lines()
    {
        static IEnumerable<string> Block(string title, List<string> items) =>
            items.Count == 0 ? [] : new[] { $"{title} ({items.Count})" }.Concat(items.Select(i => "  " + i));
        return Block("追加される方式", AddedPatterns)
            .Concat(Block("削除される方式", RemovedPatterns))
            .Concat(Block("内容が変わる方式", ChangedPatterns))
            .Concat(Block("追加される裏付け (fact)", AddedFacts))
            .Concat(Block("削除される裏付け (fact)", RemovedFacts))
            .Concat(Block("一節・URL が変わる裏付け (fact)", ChangedFacts))
            .Concat(Block("追加される情報源", AddedSources))
            .Concat(Block("削除される情報源", RemovedSources))
            .Concat(Block("設定が変わる情報源", ChangedSources))
            .Concat(OtherChanged ? ["共通ログ・共通対策・端末・NVD 検索語のいずれかが変わる"] : []);
    }
}
