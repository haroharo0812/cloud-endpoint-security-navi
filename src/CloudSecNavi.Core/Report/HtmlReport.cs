using System.Net;
using System.Text;
using CloudSecNavi.Core.Diagram;
using CloudSecNavi.Core.Model;
using CloudSecNavi.Core.Store;

namespace CloudSecNavi.Core.Report;

/// <summary>
/// 方式 1 つ分の「構築・セキュリティ手順書」(HTML 1 ファイル)。図 (SVG を埋め込み)、端末ごとの可否、
/// 経路、セキュリティ対策と評価、脅威、ログ、構築手順、制約、関連する脆弱性・お知らせ、出典を載せる。
/// 外部リンクはすべて新しいタブで開く。
/// </summary>
public static class HtmlReport
{
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Link(string url, string? text = null) =>
        $"<a href=\"{E(url)}\" target=\"_blank\" rel=\"noopener\">{E(text ?? url)}</a>";

    public sealed record Options(
        string? DeviceId,
        IReadOnlySet<string> Checked,
        FactStatusBook Facts,
        IReadOnlyList<FeedItem> RelatedItems,
        DateTimeOffset GeneratedAt,
        string Operator);

    public static string Write(Pattern p, Definition def, Options o)
    {
        var device = o.DeviceId is null ? null : def.Device(o.DeviceId);
        var scene = DiagramLayout.Build(p, o.DeviceId, device, null, o.Facts.NeedsReview);
        var svg = SvgWriter.Write(scene);
        var eval = Assessor.Evaluate(p, def, o.Checked);
        var facts = p.Facts.Concat(def.Facts).ToDictionary(f => f.Id, f => f, StringComparer.Ordinal);
        string Ref(string? id)
        {
            if (id is null || !facts.TryGetValue(id, out var f)) return "";
            var warn = o.Facts.NeedsReview(id) ? " <span class=\"warn\">要確認</span>" : "";
            return $" <a class=\"ref\" href=\"#{E(id)}\">[{E(id)}]</a>{warn}";
        }

        var sb = new StringBuilder();
        sb.Append("<!doctype html>\n<html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.Append($"<title>{E(p.Name)} 構築・セキュリティ手順書</title><style>{Css}</style></head><body>\n");
        sb.Append($"<header><h1>{E(p.Name)}</h1><p class=\"meta\">{E(p.Cloud)} ・ {E(p.Category)}"
                  + (device is null ? "" : $" ・ 端末: {E(device.Name)}")
                  + $" ・ 定義 v{def.Version} (公式確認 {E(def.CapturedAt)}) ・ 作成 {o.GeneratedAt.ToLocalTime():yyyy-MM-dd HH:mm} {E(o.Operator)}</p></header>\n");

        sb.Append("<nav><b>目次</b> <a href=\"#s1\">概要</a> <a href=\"#s2\">図解</a> <a href=\"#s3\">端末ごとの可否</a> <a href=\"#s4\">NW 経路</a> <a href=\"#s5\">セキュリティ対策と評価</a> <a href=\"#s6\">脅威と対策</a> <a href=\"#s7\">ログ</a> <a href=\"#s8\">構築手順</a> <a href=\"#s9\">制約・提供終了</a> <a href=\"#s10\">関連する脆弱性・お知らせ</a> <a href=\"#s11\">出典</a></nav>\n");

        sb.Append($"<section id=\"s1\"><h2>1. 概要</h2><p>{E(p.Summary)}</p>");
        if (p.UseCases.Count > 0) sb.Append("<ul>" + string.Concat(p.UseCases.Select(u => $"<li>{E(u)}</li>")) + "</ul>");
        sb.Append("</section>\n");

        sb.Append($"<section id=\"s2\"><h2>2. 図解</h2><div class=\"svg\">{svg}</div></section>\n");

        sb.Append("<section id=\"s3\"><h2>3. 端末ごとの可否</h2><table><tr><th>端末</th><th>可否</th><th>使うクライアント</th><th>条件・制約</th></tr>");
        foreach (var d in def.Devices)
        {
            var s = p.Support(d.Id);
            var cls = s?.Support switch { "可" => "ok", "条件付き" => "cond", "不可" => "ng", _ => "na" };
            sb.Append($"<tr{(d.Id == o.DeviceId ? " class=\"sel\"" : "")}><td>{E(d.Name)}</td><td class=\"{cls}\">{E(s?.Support ?? "-")}</td><td>{E(s?.Client)}</td><td>{E(s?.Note)}{Ref(s?.FactRef)}</td></tr>");
        }
        sb.Append("</table></section>\n");

        sb.Append("<section id=\"s4\"><h2>4. NW 経路 (端末 → 業務システム)</h2><table><tr><th>#</th><th>区域</th><th>箇所</th><th>入ってくる通信</th><th>ここで起きること</th><th>セキュリティ</th><th>ログ</th></tr>");
        var n = 0;
        foreach (var h in p.Hops)
        {
            n++;
            sb.Append($"<tr><td>{(h.IsSide ? "外" : n.ToString())}</td><td>{E(h.Zone)}</td><td><b>{E(h.Name)}</b><br><small>{E(Palette.KindIcon(h.Kind))}</small></td><td>{E(h.Protocol)}</td><td>{E(h.Detail)}</td>"
                      + $"<td>{string.Join("<br>", h.Security.Select(E))}</td><td>{string.Join("<br>", h.Logs.Select(E))}</td></tr>");
        }
        sb.Append("</table></section>\n");

        sb.Append($"<section id=\"s5\"><h2>5. セキュリティ対策と評価</h2><p class=\"grade\">評価: <b>{E(eval.Grade)}</b> ・ {eval.Score}/{eval.MaxScore} 点 ({eval.Percent}%) ・ 必須の未実施 {eval.MissingRequired} 件</p>");
        foreach (var layer in Assessor.ControlsOf(p, def).GroupBy(x => x.Control.Layer))
        {
            sb.Append($"<h3>{E(layer.Key)}</h3><table><tr><th>実施</th><th>水準</th><th>対策</th><th>設定箇所</th><th>防ぐ脅威</th></tr>");
            foreach (var (key, c, platform) in layer)
            {
                var done = o.Checked.Contains(key);
                sb.Append($"<tr><td class=\"{(done ? "ok" : "ng")}\">{(done ? "済" : "未")}</td><td>{E(c.Level)}</td><td><b>{E(c.Title)}</b>{(platform ? " <small>(共通)</small>" : "")}<br>{E(c.Detail)}{Ref(c.FactRef)}</td><td>{E(c.Setting)}</td><td>{E(c.Threat)}</td></tr>");
            }
            sb.Append("</table>");
        }
        sb.Append("</section>\n");

        sb.Append("<section id=\"s6\"><h2>6. 脅威と対策</h2><table><tr><th>脅威</th><th>影響</th><th>対策</th><th>状態</th></tr>");
        foreach (var t in p.Threats)
        {
            var state = eval.Uncovered.Contains(t) ? "<span class=\"ng\">無防備</span>" : eval.Partial.Contains(t) ? "<span class=\"cond\">一部対策</span>" : "<span class=\"ok\">対策済み</span>";
            var mits = string.Join("<br>", t.Mitigations.Select(m => p.Control(m)?.Title ?? m).Select(E));
            sb.Append($"<tr><td><b>{E(t.Name)}</b></td><td>{E(t.Impact)}</td><td>{mits}</td><td>{state}</td></tr>");
        }
        sb.Append("</table></section>\n");

        sb.Append("<section id=\"s7\"><h2>7. ログ</h2><table><tr><th>ログ</th><th>出力先</th><th>記録されること</th><th>答えられる問い</th><th>有効化</th><th>既定</th><th>保持</th></tr>");
        foreach (var l in p.Logs.Concat(def.PlatformLogs.Where(x => x.Cloud == p.Cloud)))
        {
            var on = l.DefaultOn switch { true => "有効", false => "無効", _ => "不明" };
            sb.Append($"<tr><td><b>{E(l.Name)}</b>{(l.Cloud is null ? "" : " <small>(共通)</small>")}</td><td>{E(l.Service)}</td><td>{E(l.Records)}{Ref(l.FactRef)}</td><td>{string.Join("<br>", l.Answers.Select(E))}</td><td>{E(l.Enable)}</td><td>{on}</td><td>{E(l.Retention)}</td></tr>");
        }
        sb.Append("</table></section>\n");

        sb.Append("<section id=\"s8\"><h2>8. 構築手順</h2>");
        foreach (var b in p.BuildSteps.OrderBy(b => b.No))
        {
            sb.Append($"<div class=\"step\"><h3>手順 {b.No}. {E(b.Title)}</h3><p>{E(b.Detail)}{Ref(b.FactRef)}</p>");
            if (b.Console.Length > 0) sb.Append($"<p><b>コンソール:</b> {E(b.Console)}</p>");
            if (b.Cli.Length > 0) sb.Append($"<pre>{E(b.Cli)}</pre>");
            if (b.Security.Length > 0) sb.Append($"<p class=\"sec\"><b>セキュリティ:</b> {E(b.Security)}</p>");
            sb.Append("</div>");
        }
        sb.Append("</section>\n");

        sb.Append("<section id=\"s9\"><h2>9. 制約・提供終了</h2><ul>" + string.Concat(p.Limits.Select(l => $"<li>{E(l.Text)}{Ref(l.FactRef)}</li>")) + "</ul></section>\n");

        sb.Append("<section id=\"s10\"><h2>10. 関連する脆弱性・お知らせ (手動ダウンロード分)</h2>");
        if (o.RelatedItems.Count == 0) sb.Append("<p>該当なし (情報源を手動でダウンロードすると、この方式に関係する項目がここに載る)。</p>");
        else
        {
            sb.Append("<table><tr><th>公開日</th><th>項目</th><th>深刻度</th><th>一致した語</th></tr>");
            foreach (var i in o.RelatedItems.Take(100))
                sb.Append($"<tr><td>{i.Published?.ToLocalTime():yyyy-MM-dd}</td><td>{(i.Link.Length > 0 ? Link(i.Link, i.Title) : E(i.Title))}{(i.IsNew ? " <span class=\"warn\">新着</span>" : "")}<br><small>{E(i.Summary)}</small></td><td>{E(i.Severity)}</td><td>{E(string.Join(", ", i.MatchedKeywords))}</td></tr>");
            sb.Append("</table>");
        }
        sb.Append("</section>\n");

        sb.Append("<section id=\"s11\"><h2>11. 出典 (公式ページの一節)</h2><table><tr><th>id</th><th>内容</th><th>公式の一節</th><th>確認</th></tr>");
        foreach (var f in p.Facts.Concat(def.Facts.Where(f => Referenced(def, p, f.Id))))
            sb.Append($"<tr id=\"{E(f.Id)}\"><td>{E(f.Id)}</td><td>{E(f.Ja)}<br>{Link(f.Url)}</td><td><q>{E(f.Anchor)}</q></td><td>{E(o.Facts.StatusText(f.Id))}</td></tr>");
        sb.Append("</table></section>\n");
        sb.Append("<footer>クラウド接続セキュリティナビで作成。内容は定義の版の時点の公式情報に基づく。最新の状態は公式ページで確かめる。</footer></body></html>\n");
        return sb.ToString();
    }

    private static bool Referenced(Definition def, Pattern p, string factId) =>
        def.PlatformControls.Any(c => c.Cloud == p.Cloud && c.FactRef == factId) || def.PlatformLogs.Any(l => l.Cloud == p.Cloud && l.FactRef == factId);

    private const string Css = """
        :root{--ink:#1f2933;--muted:#52606d;--line:#d9e2ec;--bg:#ffffff;--head:#f0f4f8;--ok:#1d6b36;--ng:#a61b1b;--cond:#8a5a00}
        @media (prefers-color-scheme: dark){:root{--ink:#e4e7eb;--muted:#9aa5b1;--line:#3e4c59;--bg:#14191f;--head:#1f2933}}
        body{font-family:'Yu Gothic UI','Meiryo',sans-serif;color:var(--ink);background:var(--bg);margin:0 auto;max-width:1200px;padding:16px;line-height:1.6}
        h1{font-size:1.6em;margin:.2em 0}h2{border-bottom:2px solid #1e5aa8;padding-bottom:.2em;margin-top:2em}h3{margin-bottom:.3em}
        .meta{color:var(--muted)}nav{background:var(--head);padding:8px 12px;border-radius:6px}nav a{margin-right:.8em}
        table{border-collapse:collapse;width:100%;margin:.5em 0;font-size:.92em}th,td{border:1px solid var(--line);padding:4px 6px;vertical-align:top;text-align:left}th{background:var(--head)}
        .ok{color:var(--ok);font-weight:bold}.ng{color:var(--ng);font-weight:bold}.cond{color:var(--cond);font-weight:bold}.na{color:var(--muted)}
        tr.sel td{background:rgba(30,90,168,.08)}.warn{background:#fde2e1;color:#a61b1b;border-radius:3px;padding:0 4px;font-size:.85em}
        .svg{overflow-x:auto;background:#fff;border:1px solid var(--line);border-radius:6px}.svg svg{max-width:none}
        pre{background:#0f172a;color:#e2e8f0;padding:8px;border-radius:6px;overflow-x:auto;white-space:pre-wrap}
        .step{border-left:4px solid #1e5aa8;padding-left:10px;margin:1em 0}.sec{background:rgba(29,107,54,.08);padding:4px 8px;border-radius:4px}
        .grade{font-size:1.1em}.ref{font-size:.8em;color:var(--muted)}q{font-family:Consolas,monospace;font-size:.9em}footer{color:var(--muted);margin-top:3em;font-size:.85em}
        @media print{nav{display:none}h2{break-after:avoid}.step{break-inside:avoid}}
        """;
}
