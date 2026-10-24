r"""公式ページに英文の一節 (anchor) がそのまま載っているかを確かめる。

アプリ (C#) の OfficialText と同じ正規化で比べる:
  - docs.aws.amazon.com の .html は同じ場所の .md (公式 Markdown 版) を取る
  - HTML は script/style/head/noscript/svg を捨て、ブロック要素で改行、タグを外して実体参照を戻す
  - 比較は * ` \ を外し、空白を 1 つにつめた形どうしで部分一致 (大文字小文字は区別する)

使い方:
  python -I verify_anchor.py URL "anchor 1" "anchor 2" ...
  python -I verify_anchor.py --json facts.json      (JSON 内の url+anchor を持つ全オブジェクトを検査)
  python -I verify_anchor.py --dump URL             (正規化後の本文を表示。anchor 探しに使う)
"""
import html
import json
import re
import sys
import urllib.request

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) CloudEndpointSecurityNavi/1.0"
_cache = {}


def fetch_url_of(url: str) -> str:
    if url.startswith("https://docs.aws.amazon.com/") and url.endswith(".html"):
        return url[:-5] + ".md"
    return url


def fetch(url: str) -> str:
    u = fetch_url_of(url)
    if u in _cache:
        return _cache[u]
    req = urllib.request.Request(u, headers={"User-Agent": UA, "Accept-Language": "en-US"})
    with urllib.request.urlopen(req, timeout=60) as r:
        raw = r.read().decode("utf-8", errors="replace")
    _cache[u] = raw
    return raw


DROP = re.compile(r"<(script|style|head|noscript|svg)\b.*?</\1\s*>", re.I | re.S)
BLOCK = re.compile(r"<\s*/?\s*(p|div|br|li|tr|h[1-6]|section|article|table|ul|ol|dt|dd|td|th)\b[^>]*>", re.I)
TAG = re.compile(r"<[^>]+>")
SP = re.compile(r"[ \t ]+")


def looks_like_html(raw: str) -> bool:
    head = raw[:400].lower()
    return "<!doctype html" in head or "<html" in head


def html_to_text(s: str) -> str:
    s = DROP.sub(" ", s)
    s = BLOCK.sub("\n", s)
    s = TAG.sub(" ", s)
    s = html.unescape(s)
    out = []
    for line in s.split("\n"):
        t = SP.sub(" ", line).strip()
        if t:
            out.append(t)
    return "\n".join(out) + "\n"


def normalize(raw: str) -> str:
    return html_to_text(raw) if looks_like_html(raw) else raw


def squash(s: str) -> str:
    out = []
    space = False
    for ch in s:
        if ch in "*`\\":
            continue
        if ch.isspace() or ch == " ":
            space = True
            continue
        if space and out:
            out.append(" ")
        space = False
        out.append(ch)
    return "".join(out)


def check(url: str, anchor: str) -> bool:
    try:
        text = normalize(fetch(url))
    except Exception as e:  # noqa: BLE001
        print(f"FETCH-ERROR {url}: {e}")
        return False
    return squash(anchor) in squash(text)


def main(argv):
    if len(argv) >= 2 and argv[0] == "--dump":
        sys.stdout.reconfigure(encoding="utf-8")
        print(normalize(fetch(argv[1])))
        return 0
    if len(argv) >= 2 and argv[0] == "--json":
        data = json.load(open(argv[1], encoding="utf-8"))
        bad = 0
        total = 0

        def walk(o):
            nonlocal bad, total
            if isinstance(o, dict):
                if o.get("url") and o.get("anchor"):
                    total += 1
                    if not check(o["url"], o["anchor"]):
                        bad += 1
                        print(f"NG  {o['url']}\n    {o['anchor']}")
                for v in o.values():
                    walk(v)
            elif isinstance(o, list):
                for v in o:
                    walk(v)

        walk(data)
        print(f"checked={total} ng={bad}")
        return 1 if bad else 0
    url, anchors = argv[0], argv[1:]
    rc = 0
    for a in anchors:
        ok = check(url, a)
        print(("OK  " if ok else "NG  ") + a)
        rc |= 0 if ok else 1
    return rc


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
