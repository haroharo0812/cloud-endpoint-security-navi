using CloudSecNavi.Core.Model;

namespace CloudSecNavi.Core.Diagram;

/// <summary>図を構成する部品 (画面描画と SVG 出力で共通)。座標は論理ピクセル。</summary>
public abstract record Shape;

public sealed record BoxShape(float X, float Y, float W, float H, string Fill, string Stroke, float StrokeWidth, float Radius, bool Dashed = false, string? HopId = null) : Shape;

public sealed record TextShape(float X, float Y, string Text, float Size, string Color, bool Bold = false, string Align = "left", float MaxWidth = 0) : Shape;

public sealed record LineShape(float X1, float Y1, float X2, float Y2, string Color, float Width, bool Dashed = false, bool Arrow = false) : Shape;

/// <summary>小さな札 (セキュリティ = 緑、ログ = 橙、注意 = 赤)。</summary>
public sealed record ChipShape(float X, float Y, float W, float H, string Text, string Fill, string Color) : Shape;

public sealed class DiagramScene
{
    public float Width { get; set; }
    public float Height { get; set; }
    public List<Shape> Shapes { get; } = [];
    public string Title { get; set; } = "";

    /// <summary>クリックで hop を選ぶための当たり判定。</summary>
    public string? HitTest(float x, float y) =>
        Shapes.OfType<BoxShape>().LastOrDefault(b => b.HopId is not null && x >= b.X && x <= b.X + b.W && y >= b.Y && y <= b.Y + b.H)?.HopId;
}

/// <summary>色 (ダーク・ライトに関わらず図は白地で描く。印刷・貼り付け用)。</summary>
public static class Palette
{
    public const string Ink = "#1f2933";
    public const string Muted = "#52606d";
    public const string Line = "#7b8794";
    public const string Accent = "#1e5aa8";
    public const string SecFill = "#e3f4e8";
    public const string SecInk = "#1d6b36";
    public const string LogFill = "#fff1dc";
    public const string LogInk = "#8a4b00";
    public const string WarnFill = "#fde2e1";
    public const string WarnInk = "#a61b1b";
    public const string Selected = "#d97706";

    public static string ZoneFill(string zone) => zone switch
    {
        "社外" => "#f4f6f8",
        "社内拠点" => "#eef2fb",
        "インターネット" => "#fdf6e9",
        "通信事業者網" => "#f3eefb",
        "AWS" or "AWS 網" => "#fff4e5",
        "Azure" => "#e8f3fc",
        "Microsoft 網" => "#e9f6f6",
        _ => "#f5f5f5",
    };

    public static string ZoneInk(string zone) => zone switch
    {
        "AWS" or "AWS 網" => "#9a5b00",
        "Azure" => "#0f5a9c",
        "Microsoft 網" => "#0d6b6b",
        "インターネット" => "#8a5a00",
        "通信事業者網" => "#5b3fa0",
        "社内拠点" => "#2f4f9a",
        _ => "#52606d",
    };

    public static string KindIcon(string kind) => kind switch
    {
        "device" => "端末",
        "access" => "回線",
        "internet" => "インターネット",
        "edge" => "公開入口",
        "gateway" => "接続終端",
        "hub" => "ハブ",
        "firewall" => "検査",
        "workload" => "業務システム",
        "identity" => "認証",
        "management" => "制御面",
        _ => kind,
    };
}

/// <summary>
/// 方式の NW 経路を左から右へ並べる。上段に認証・制御面 (経路の外)、中段に主経路、
/// 箱の下にセキュリティの札 (緑) とログの札 (橙)。背景は区域 (社外・インターネット・クラウド) ごとの帯。
/// </summary>
public static class DiagramLayout
{
    public const float BoxW = 172;
    public const float BoxH = 92;
    public const float Gap = 104;
    public const float Margin = 24;
    public const float ChipH = 20;

    /// <summary>全角 1.0・半角 0.55 で幅を見積もる (SVG に自動折り返しが無いため自前で折る)。</summary>
    public static float TextWidth(string s, float size)
    {
        float w = 0;
        foreach (var ch in s) w += (ch < 0x2E80 ? 0.55f : 1.0f) * size;
        return w;
    }

    public static List<string> Wrap(string s, float size, float max, int maxLines = 3)
    {
        var lines = new List<string>();
        var cur = "";
        var cut = false;
        foreach (var ch in s)
        {
            if (TextWidth(cur + ch, size) > max && cur.Length > 0)
            {
                // 英単語の途中で切らないよう、行の後半に空白があればそこで折る
                var sp = cur.LastIndexOf(' ');
                if (sp > cur.Length / 2 && ch != ' ')
                {
                    lines.Add(cur[..sp]);
                    cur = cur[(sp + 1)..];
                }
                else
                {
                    lines.Add(cur);
                    cur = "";
                }
                if (lines.Count == maxLines)
                {
                    cut = true;
                    break;
                }
            }
            if (cur.Length > 0 || ch != ' ') cur += ch;
        }
        if (!cut && cur.Length > 0) lines.Add(cur);
        if (cut) lines[^1] = lines[^1].Length > 1 ? lines[^1][..^1] + "…" : lines[^1];
        return lines;
    }

    public static DiagramScene Build(Pattern p, string? deviceId = null, DeviceDef? device = null, string? selectedHop = null,
        Func<string?, bool>? needsReview = null)
    {
        var scene = new DiagramScene { Title = p.Name };
        var main = p.Hops.Where(h => !h.IsSide).ToList();
        var side = p.Hops.Where(h => h.IsSide).ToList();
        var support = deviceId is null ? null : p.Support(deviceId);

        var titleH = 56f;
        var sideTop = Margin + titleH;
        var sideH = side.Count > 0 ? BoxH * 0.8f + 46 : 0;
        var mainTop = sideTop + sideH + 34;

        // 主経路の札の段数 (最も多い箱に合わせる)
        int ChipRows(Hop h) => Math.Min(h.Security.Count, 6) + Math.Min(h.Logs.Count, 4);
        var chipRows = main.Count == 0 ? 0 : main.Max(ChipRows);
        var chipsH = chipRows * (ChipH + 4) + 8;
        var width = Margin * 2 + main.Count * BoxW + Math.Max(0, main.Count - 1) * Gap;
        var height = mainTop + BoxH + 30 + chipsH + 70;
        scene.Width = Math.Max(width, 760);
        scene.Height = height;

        scene.Shapes.Add(new BoxShape(0, 0, scene.Width, scene.Height, "#ffffff", "#ffffff", 0, 0));
        scene.Shapes.Add(new TextShape(Margin, Margin + 4, $"[{p.Cloud}] {p.Name}", 18, Palette.Ink, Bold: true));
        var sub = p.Category + (device is null ? "" : $" ・ 端末: {device.Name}") + (support is null ? "" : $" ・ {support.Support}" + (support.Client.Length > 0 ? $" ({support.Client})" : ""));
        scene.Shapes.Add(new TextShape(Margin, Margin + 30, sub, 12, Palette.Muted));

        // 区域の帯 (連続する同じ zone をまとめる)
        var bandTop = mainTop - 26;
        var bandH = BoxH + 30 + chipsH + 20;
        var i0 = 0;
        while (i0 < main.Count)
        {
            var zone = main[i0].Zone;
            var i1 = i0;
            while (i1 + 1 < main.Count && main[i1 + 1].Zone == zone) i1++;
            var x0 = Margin + i0 * (BoxW + Gap) - Gap / 2 + 4;
            var x1 = Margin + i1 * (BoxW + Gap) + BoxW + Gap / 2 - 4;
            x0 = Math.Max(x0, 6);
            x1 = Math.Min(x1, scene.Width - 6);
            scene.Shapes.Add(new BoxShape(x0, bandTop, x1 - x0, bandH, Palette.ZoneFill(zone), Palette.ZoneFill(zone), 0, 10));
            // 区域名は帯の下端に置く (上側は矢印の通信説明が来るため)
            scene.Shapes.Add(new TextShape(x0 + 10, bandTop + bandH - 22, zone, 12, Palette.ZoneInk(zone), Bold: true));
            i0 = i1 + 1;
        }

        // 主経路
        var centers = new Dictionary<string, (float X, float Y)>();
        for (var i = 0; i < main.Count; i++)
        {
            var h = main[i];
            var x = Margin + i * (BoxW + Gap);
            var y = mainTop;
            var sel = h.Id == selectedHop;
            var stroke = sel ? Palette.Selected : h.Kind is "firewall" or "edge" ? Palette.SecInk : Palette.Accent;
            scene.Shapes.Add(new BoxShape(x, y, BoxW, BoxH, "#ffffff", stroke, sel ? 3.5f : 1.6f, 8, HopId: h.Id));
            scene.Shapes.Add(new ChipShape(x + 8, y + 7, TextWidth(Palette.KindIcon(h.Kind), 10) + 12, 17, Palette.KindIcon(h.Kind), "#e6edf7", Palette.Accent));
            var name = h.Kind == "device" && support is not null && support.Client.Length > 0 ? $"{h.Name} ({support.Client})" : h.Name;
            var nameLines = Wrap(name, 13, BoxW - 16, 3);
            for (var k = 0; k < nameLines.Count; k++)
                scene.Shapes.Add(new TextShape(x + 8, y + 30 + k * 17, nameLines[k], 13, Palette.Ink, Bold: true));
            centers[h.Id] = (x + BoxW / 2, y);

            // 札
            var cy = y + BoxH + 8;
            foreach (var s in h.Security.Take(6))
            {
                var t = Wrap(s, 10.5f, BoxW - 12, 1)[0];
                var warn = needsReview is not null && p.Controls.Any(c => c.Title == s && needsReview(c.FactRef));
                scene.Shapes.Add(new ChipShape(x, cy, BoxW, ChipH, warn ? "※" + Wrap(s, 10.5f, BoxW - 24, 1)[0] : t, Palette.SecFill, Palette.SecInk));
                cy += ChipH + 4;
            }
            if (h.Security.Count > 6)
            {
                scene.Shapes.Add(new TextShape(x + BoxW - 4, cy - 2, $"ほか {h.Security.Count - 6} 件", 9.5f, Palette.SecInk, Align: "right"));
                cy += 12;
            }
            foreach (var l in h.Logs.Take(4))
            {
                var t = Wrap(l, 10.5f, BoxW - 12, 1)[0];
                scene.Shapes.Add(new ChipShape(x, cy, BoxW, ChipH, t, Palette.LogFill, Palette.LogInk));
                cy += ChipH + 4;
            }

            // 矢印とプロトコル
            if (i + 1 < main.Count)
            {
                var ax1 = x + BoxW + 2;
                var ax2 = x + BoxW + Gap - 4;
                var ay = y + BoxH / 2;
                scene.Shapes.Add(new LineShape(ax1, ay, ax2, ay, Palette.Line, 2, Arrow: true));
                var proto = main[i + 1].Protocol;
                if (proto.Length > 0)
                {
                    // 通信は矢印の上 (箱の間) に折り返して書く。入りきらない分は「…」(全文は詳細欄と手順書に出る)
                    var lines = Wrap(proto, 9.5f, Gap - 10, 5);
                    for (var k = 0; k < lines.Count; k++)
                        scene.Shapes.Add(new TextShape((ax1 + ax2) / 2, ay - 6 - (lines.Count - k) * 12, lines[k], 9.5f, Palette.Muted, Align: "center"));
                }
            }
        }

        // 経路の外の hop (認証・制御面)。最も近い主経路の箱へ破線を引く
        if (side.Count > 0)
        {
            var sw = BoxW;
            var total = side.Count * sw + (side.Count - 1) * 24;
            var sx = Math.Max(Margin, (scene.Width - total) / 2);
            for (var i = 0; i < side.Count; i++)
            {
                var h = side[i];
                var x = sx + i * (sw + 24);
                var sh = BoxH * 0.8f;
                var sel = h.Id == selectedHop;
                scene.Shapes.Add(new BoxShape(x, sideTop, sw, sh, "#fbfbfe", sel ? Palette.Selected : "#8e7cc3", sel ? 3.5f : 1.4f, 8, Dashed: true, HopId: h.Id));
                scene.Shapes.Add(new ChipShape(x + 8, sideTop + 6, TextWidth(Palette.KindIcon(h.Kind), 10) + 12, 17, Palette.KindIcon(h.Kind), "#efeafb", "#5b3fa0"));
                var lines = Wrap(h.Name, 12, sw - 16, 2);
                for (var k = 0; k < lines.Count; k++)
                    scene.Shapes.Add(new TextShape(x + 8, sideTop + 28 + k * 16, lines[k], 12, Palette.Ink, Bold: true));
                var target = TargetOf(h, main);
                if (target is not null && centers.TryGetValue(target.Id, out var c))
                    scene.Shapes.Add(new LineShape(x + sw / 2, sideTop + sh, c.X, c.Y - 2, "#8e7cc3", 1.4f, Dashed: true, Arrow: true));
            }
        }

        // 端末が使えない・条件付きのときは帯で知らせる
        if (support is { Support: "不可" or "条件付き" or "対象外" })
        {
            var color = support.Support == "条件付き" ? "#fff4d6" : Palette.WarnFill;
            var ink = support.Support == "条件付き" ? "#7a5200" : Palette.WarnInk;
            var text = $"{device?.Name ?? support.Device}: {support.Support} — {support.Note}";
            var lines = Wrap(text, 12, scene.Width - Margin * 2 - 20, 2);
            var by = scene.Height - 22 - lines.Count * 16;
            scene.Shapes.Add(new BoxShape(Margin, by - 8, scene.Width - Margin * 2, lines.Count * 16 + 14, color, ink, 1, 6));
            for (var k = 0; k < lines.Count; k++) scene.Shapes.Add(new TextShape(Margin + 10, by - 2 + k * 16, lines[k], 12, ink, Bold: k == 0));
        }
        else
        {
            scene.Shapes.Add(new TextShape(Margin, scene.Height - 26, "緑の札 = セキュリティ対策　橙の札 = 取れるログ　破線 = 経路の外 (認証・制御面)　※ = 公式の記述が変わった可能性 (要確認)", 10.5f, Palette.Muted));
        }
        return scene;
    }

    /// <summary>認証・制御面の hop をどの箱に結ぶか (接続終端 → 公開入口 → 業務システムの順に探す)。</summary>
    private static Hop? TargetOf(Hop side, List<Hop> main)
    {
        string[] order = side.Kind == "identity" ? ["gateway", "edge", "workload"] : ["workload", "gateway", "hub"];
        foreach (var k in order)
        {
            var h = main.FirstOrDefault(m => m.Kind == k);
            if (h is not null) return h;
        }
        return main.LastOrDefault();
    }
}
