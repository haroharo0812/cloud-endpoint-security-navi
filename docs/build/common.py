"""仕様書・機能説明書の HTML を組み立てる共通部品 (A4 縦、図は A4 横のページ)。"""
import html
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[2]
DEF = json.loads((ROOT / "src" / "CloudSecNavi.Core" / "Data" / "definitions.json").read_text(encoding="utf-8"))
DOC_DATE = "2026-10-25"
APP_VERSION = "1.0.0"
CATS = ["拠点接続", "専用線接続", "リモートアクセス VPN", "ゼロトラスト(ZTNA)", "仮想デスクトップ", "管理者アクセス", "インターネット公開", "IoT"]
MARK = {"可": "○", "条件付き": "△", "不可": "×", "対象外": "－"}
KIND = {"device": "端末", "access": "回線", "internet": "インターネット", "edge": "公開入口", "gateway": "接続終端", "hub": "ハブ",
        "firewall": "検査", "workload": "業務システム", "identity": "認証", "management": "制御面"}


def e(s):
    return html.escape("" if s is None else str(s))


def link(url, text=None):
    return f'<a href="{e(url)}" target="_blank" rel="noopener">{e(text or url)}</a>'


def patterns():
    return sorted(DEF["patterns"], key=lambda p: (CATS.index(p["category"]) if p["category"] in CATS else 99, p["cloud"]))


def table(head, rows, cls="", widths=None):
    cols = ""
    if widths:
        cols = "<colgroup>" + "".join(f'<col style="width:{w}">' for w in widths) + "</colgroup>"
    h = "".join(f"<th>{c}</th>" for c in head)
    b = "".join("<tr>" + "".join(f"<td>{c}</td>" for c in r) + "</tr>" for r in rows)
    return f'<table class="{cls}">{cols}<thead><tr>{h}</tr></thead><tbody>{b}</tbody></table>'


class Doc:
    """章 (h1) と節 (h2) を数えながら本文を積む。目次と PDF のしおりは同じ見出しから作る。"""

    def __init__(self, title, subtitle):
        self.title = title
        self.subtitle = subtitle
        self.parts = []
        self.toc = []  # (level, number, title, anchor)
        self.ch = 0
        self.sec = 0

    def h1(self, title, wide=False):
        self.ch += 1
        self.sec = 0
        a = f"c{self.ch}"
        self.toc.append((1, f"{self.ch}", title, a))
        self.parts.append(f'<h1 id="{a}" class="chapter">第 {self.ch} 章　{e(title)}</h1>')

    def h2(self, title):
        self.sec += 1
        a = f"c{self.ch}-{self.sec}"
        self.toc.append((2, f"{self.ch}.{self.sec}", title, a))
        self.parts.append(f'<h2 id="{a}">{self.ch}.{self.sec}　{e(title)}</h2>')

    def h3(self, title):
        self.parts.append(f"<h3>{e(title)}</h3>")

    def p(self, text):
        self.parts.append(f"<p>{text}</p>")

    def raw(self, s):
        self.parts.append(s)

    def ul(self, items):
        self.parts.append("<ul>" + "".join(f"<li>{i}</li>" for i in items) + "</ul>")

    def note(self, text):
        self.parts.append(f'<div class="note">{text}</div>')

    def page_break(self):
        self.parts.append('<div class="pb"></div>')

    def render(self, cover_lines):
        toc = []
        for lv, num, t, a in self.toc:
            label = f"第 {num} 章　{e(t)}" if lv == 1 else f"{num}　{e(t)}"
            toc.append(f'<li class="l{lv}"><a href="#{a}">{label}</a></li>')
        cover = "".join(f"<p>{c}</p>" for c in cover_lines)
        return f"""<!doctype html>
<html lang="ja"><head><meta charset="utf-8"><title>{e(self.title)}</title><style>{CSS.replace("string(doctitle)", chr(34) + "クラウド接続セキュリティナビ " + self.title + chr(34))}</style></head><body>
<section class="cover">
  <div class="cover-band">クラウド接続セキュリティナビ (AWS / Azure)</div>
  <h1 class="cover-title">{e(self.title)}</h1>
  <p class="cover-sub">{e(self.subtitle)}</p>
  <div class="cover-meta">{cover}</div>
</section>
<section class="toc"><h1 class="toc-title">目次</h1><ol>{''.join(toc)}</ol></section>
{''.join(self.parts)}
</body></html>"""


CSS = """
@page { size: A4; margin: 15mm 14mm 16mm 14mm;
  @bottom-center { content: counter(page) " / " counter(pages); font: 8pt 'Yu Gothic UI', sans-serif; color: #52606d; }
  @top-right { content: string(doctitle); font: 7.5pt 'Yu Gothic UI', sans-serif; color: #7b8794; } }
@page :first { @bottom-center { content: none; } @top-right { content: none; } }
@page wide { size: A4 landscape; margin: 12mm 12mm 13mm 12mm; }
html { font-family: 'Yu Gothic UI', 'Yu Gothic', 'Meiryo', sans-serif; font-size: 9.2pt; color: #1f2933; line-height: 1.6; }
body { margin: 0; }
h1, h2, h3 { font-weight: 700; break-after: avoid; }
h1.chapter { break-before: page; font-size: 16pt; color: #1e5aa8; border-bottom: 2.5px solid #1e5aa8; padding-bottom: 3px; margin: 0 0 10px; }
h2 { font-size: 12pt; color: #12355b; border-left: 5px solid #1e5aa8; padding-left: 7px; margin: 16px 0 6px; }
h3 { font-size: 10.2pt; color: #12355b; margin: 12px 0 4px; }
p { margin: 4px 0 6px; }
ul, ol { margin: 4px 0 6px; padding-left: 1.4em; }
li { margin: 1px 0; }
table { border-collapse: collapse; width: 100%; margin: 5px 0 9px; font-size: 8.3pt; table-layout: fixed; }
th, td { border: 1px solid #c3ccd6; padding: 3px 5px; vertical-align: top; text-align: left; overflow-wrap: anywhere; word-break: normal; }
th { background: #e6edf7; color: #12355b; }
thead { display: table-header-group; }
tr { break-inside: avoid; }
td.c, th.c { text-align: center; }
code, .mono { font-family: Consolas, 'BIZ UDGothic', monospace; font-size: 8pt; }
pre { font-family: Consolas, 'BIZ UDGothic', monospace; font-size: 7.6pt; background: #f4f6f8; border: 1px solid #d9e2ec; padding: 5px 7px; white-space: pre-wrap; overflow-wrap: anywhere; margin: 3px 0 6px; break-inside: avoid; }
.note { background: #fff8e6; border-left: 4px solid #d99a00; padding: 5px 9px; margin: 6px 0 9px; break-inside: avoid; }
.ok { color: #1d6b36; font-weight: 700; } .ng { color: #a61b1b; font-weight: 700; } .cond { color: #8a5a00; font-weight: 700; } .na { color: #7b8794; }
.lv-必須 { color: #a61b1b; font-weight: 700; } .lv-推奨 { color: #8a5a00; font-weight: 700; } .lv-任意 { color: #52606d; }
.pb { break-after: page; }
a { color: #1e5aa8; text-decoration: none; }
.cover { height: 250mm; display: flex; flex-direction: column; justify-content: center; break-after: page; }
.cover-band { color: #fff; background: #1e5aa8; padding: 6px 12px; font-weight: 700; font-size: 11pt; width: fit-content; border-radius: 3px; }
.cover-title { font-size: 30pt; margin: 18px 0 6px; color: #12355b; border: none; }
.cover-sub { font-size: 12pt; color: #3e4c59; margin: 0 0 40px; }
.cover-meta p { margin: 2px 0; font-size: 10pt; color: #3e4c59; }
.toc { break-after: page; }
.toc-title { font-size: 16pt; color: #1e5aa8; border-bottom: 2.5px solid #1e5aa8; }
.toc ol { list-style: none; padding: 0; columns: 2; column-gap: 8mm; font-size: 8.4pt; line-height: 1.45; }
.toc li { break-inside: avoid; }
.toc li.l1 { font-weight: 700; margin-top: 4px; }
.toc li.l2 { padding-left: 2.2em; font-size: 7.9pt; }
.toc a { color: #1f2933; }
.shot { width: 100%; border: 1px solid #c3ccd6; margin: 4px 0 4px; }
figure { margin: 6px 0 10px; break-inside: avoid; }
figcaption { font-size: 8pt; color: #52606d; text-align: center; }
.wide { page: wide; break-before: page; }
.wide img.diagram { width: 100%; max-height: 165mm; object-fit: contain; border: 1px solid #d9e2ec; }
.wide h2 { margin-top: 0; }
.kv td:first-child { width: 22%; background: #f4f6f8; font-weight: 700; }
.small { font-size: 7.8pt; }
.badge { display: inline-block; padding: 0 5px; border-radius: 3px; font-size: 7.8pt; background: #e6edf7; color: #1e5aa8; }
.arch { width: 100%; }
.cell-ok { background: #e3f4e8; color: #1d6b36; font-weight: 700; } .cell-cond { background: #fff4d6; color: #8a5a00; font-weight: 700; }
.cell-ng { background: #fde2e1; color: #a61b1b; font-weight: 700; } .cell-na { background: #f4f6f8; color: #7b8794; }
"""
