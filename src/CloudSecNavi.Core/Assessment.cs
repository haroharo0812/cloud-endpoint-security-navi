using CloudSecNavi.Core.Model;

namespace CloudSecNavi.Core;

/// <summary>
/// セキュリティ評価。方式の対策と、そのクラウド共通の対策 (platformControls) に「実施済み」の印を付け、
/// 重み (必須 3・推奨 2・任意 1) で点数にする。必須の未実施が 1 つでもあれば「要対応」。
/// 脅威ごとに、対策が 1 つも実施されていないもの (無防備) と一部だけのもの (一部対策) を出す。
/// </summary>
public sealed record AssessmentResult(
    int Score,
    int MaxScore,
    int MissingRequired,
    List<ControlDef> Missing,
    List<Threat> Uncovered,
    List<Threat> Partial,
    string Grade)
{
    public int Percent => MaxScore == 0 ? 0 : (int)Math.Round(Score * 100.0 / MaxScore, MidpointRounding.AwayFromZero);
}

public static class Assessor
{
    public const string PlatformPrefix = "platform:";

    /// <summary>評価の対象になる対策 (方式の対策 + そのクラウドの共通対策)。共通対策の id には接頭辞を付ける。</summary>
    public static List<(string Key, ControlDef Control, bool Platform)> ControlsOf(Pattern p, Definition def) =>
        p.Controls.Select(c => (c.Id, c, false))
            .Concat(def.PlatformControls.Where(c => c.Cloud == p.Cloud).Select(c => (PlatformPrefix + c.Id, c, true)))
            .ToList();

    public static AssessmentResult Evaluate(Pattern p, Definition def, IReadOnlySet<string> checkedKeys)
    {
        var all = ControlsOf(p, def);
        var score = all.Where(x => checkedKeys.Contains(x.Key)).Sum(x => x.Control.Weight);
        var max = all.Sum(x => x.Control.Weight);
        var missing = all.Where(x => !checkedKeys.Contains(x.Key)).Select(x => x.Control)
            .OrderBy(c => c.Level switch { "必須" => 0, "推奨" => 1, _ => 2 }).ToList();
        var missingRequired = missing.Count(c => c.Level == "必須");
        var uncovered = new List<Threat>();
        var partial = new List<Threat>();
        foreach (var t in p.Threats)
        {
            var done = t.Mitigations.Count(checkedKeys.Contains);
            if (t.Mitigations.Count > 0 && done == 0) uncovered.Add(t);
            else if (done < t.Mitigations.Count) partial.Add(t);
        }
        var pct = max == 0 ? 0 : score * 100.0 / max;
        var grade = missingRequired > 0 ? "要対応 (必須の対策に未実施あり)"
            : uncovered.Count > 0 ? "要対応 (無防備の脅威あり)"
            : pct >= 80 ? "良好"
            : "改善の余地あり";
        return new AssessmentResult(score, max, missingRequired, missing, uncovered, partial, grade);
    }
}
