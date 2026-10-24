using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CloudSecNavi.Core.Official;

/// <summary>取ってきた本文の整え方と、事実 (Anchor) の探し方。ネットワークとは切り離してテストできる。</summary>
public static partial class OfficialText
{
    /// <summary>docs.aws.amazon.com の .html は、公式が用意している同じ場所の .md (Markdown 版) を取る。</summary>
    public static string FetchUrlOf(string url) =>
        url.StartsWith("https://docs.aws.amazon.com/", StringComparison.Ordinal) && url.EndsWith(".html", StringComparison.Ordinal)
            ? url[..^5] + ".md"
            : url;

    /// <summary>
    /// 比べるための正規化。改行を LF にそろえ、行末の空白を落とし、空行の連続を 1 つにする。
    /// HTML (aws.amazon.com の料金ページなど) はタグを外して本文の文字だけにする。
    /// </summary>
    public static string Normalize(string raw, bool isHtml)
    {
        var text = isHtml ? HtmlToText(raw) : raw;
        var sb = new StringBuilder();
        var blank = 0;
        foreach (var line0 in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = line0.TrimEnd();
            if (line.Length == 0)
            {
                if (++blank > 1) continue;
            }
            else blank = 0;
            sb.Append(line).Append('\n');
        }
        return sb.ToString().Trim('\n') + "\n";
    }

    public static bool LooksLikeHtml(string raw)
    {
        var head = raw.Length > 400 ? raw[..400] : raw;
        return head.Contains("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) || head.Contains("<html", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>HTML を、ブロック要素ごとに改行した本文の文字列にする (script・style・head は捨てる)。</summary>
    public static string HtmlToText(string html)
    {
        var s = DropBlocks().Replace(html, " ");
        s = BlockTags().Replace(s, "\n");
        s = AnyTag().Replace(s, " ");
        s = WebUtility.HtmlDecode(s);
        var sb = new StringBuilder();
        foreach (var line in s.Split('\n'))
        {
            var t = Spaces().Replace(line, " ").Trim();
            if (t.Length > 0) sb.Append(t).Append('\n');
        }
        return sb.ToString();
    }

    public static string Sha256(string normalized) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();

    /// <summary>
    /// 一節が本文にあるか。Markdown の強調や空白の違いで誤判定しないよう、
    /// 両方とも「記号 * ` \ を外し、空白を 1 つにつめた形」で比べる。
    /// </summary>
    public static bool Contains(string normalized, string anchor) =>
        Squash(normalized).Contains(Squash(anchor), StringComparison.Ordinal);

    public static string Squash(string s)
    {
        var sb = new StringBuilder(s.Length);
        var space = false;
        foreach (var ch in s)
        {
            if (ch is '*' or '`' or '\\') continue;
            if (char.IsWhiteSpace(ch) || ch == ' ')
            {
                space = true;
                continue;
            }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>事実の値を本文から取り出す (Pattern のグループ 1)。取れなければ null。</summary>
    public static string? Extract(string normalized, string? pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return null;
        var m = Regex.Match(Squash(normalized), pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        return m.Success && m.Groups.Count > 1 ? m.Groups[1].Value.Trim() : null;
    }

    /// <summary>
    /// 一節が見つからないとき、どこが変わったのか人が確かめやすいように、
    /// 一節の単語を多く含む行を近い順に返す。
    /// </summary>
    public static List<string> Nearest(string normalized, string anchor, int max = 3)
    {
        var words = Words(anchor);
        if (words.Count == 0) return [];
        return normalized.Split('\n')
            .Select(l => (Line: l.Trim(), Score: Words(l).Count(words.Contains) / (double)words.Count))
            .Where(x => x.Score >= 0.5 && x.Line.Length > 0)
            .OrderByDescending(x => x.Score)
            .Take(max)
            .Select(x => x.Line.Length > 300 ? x.Line[..300] + "…" : x.Line)
            .ToList();
    }

    private static HashSet<string> Words(string s) =>
        WordRx().Matches(s).Select(m => m.Value.ToLowerInvariant()).Where(w => w.Length > 2).ToHashSet();

    /// <summary>ページの題名 (Markdown の最初の # 見出し、無ければ HTML の title)。</summary>
    public static string TitleOf(string normalized)
    {
        foreach (var line in normalized.Split('\n'))
            if (line.StartsWith("# ", StringComparison.Ordinal)) return line[2..].Trim();
        return "";
    }

    [GeneratedRegex(@"<(script|style|head|noscript|svg)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DropBlocks();

    [GeneratedRegex(@"<\s*/?\s*(p|div|br|li|tr|h[1-6]|section|article|table|ul|ol|dt|dd|td|th)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTags();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"[ \t ]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[A-Za-z0-9][A-Za-z0-9\-\.]*")]
    private static partial Regex WordRx();
}
