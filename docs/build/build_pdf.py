"""仕様書・機能説明書を HTML から A4 の PDF にし、見出しから PDF のしおりを付ける。

  python docs/build/build_pdf.py
    1. spec.py / manual.py で docs/仕様書.html・docs/機能説明書.html を作る
    2. Microsoft Edge (headless) で PDF に印刷する
    3. PyMuPDF で各見出しのページを探し、しおり (章 → 節) と文書情報を入れる
"""
import pathlib
import re
import subprocess
import sys

import pymupdf

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parents[1]
DOCS = ROOT / "docs"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"

for script in ("spec.py", "manual.py"):
    subprocess.run([sys.executable, str(HERE / script)], check=True, cwd=HERE)


def toc_entries(html_text):
    """HTML の見出し (目次の元) を順に返す: (level, 検索する文字列, しおりの題名)。"""
    out = []
    for m in re.finditer(r'<h1 id="c\d+" class="chapter">(第 (\d+) 章　(.*?))</h1>|<h2 id="c\d+-\d+">((\d+\.\d+)　(.*?))</h2>', html_text):
        import html as h
        if m.group(1):
            out.append((1, h.unescape(m.group(1)), f"{m.group(2)}. {h.unescape(m.group(3))}"))
        else:
            out.append((2, h.unescape(m.group(4)), f"{m.group(5)} {h.unescape(m.group(6))}"))
    return out


def norm(s):
    return re.sub(r"\s+", "", s)


for name, title in (("仕様書", "クラウド接続セキュリティナビ 仕様書"), ("機能説明書", "クラウド接続セキュリティナビ 機能説明書")):
    src = DOCS / f"{name}.html"
    raw_pdf = DOCS / f"{name}.raw.pdf"
    pdf = DOCS / f"{name}.pdf"
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--no-pdf-header-footer", "--run-all-compositor-stages-before-draw",
                    "--virtual-time-budget=20000", f"--print-to-pdf={raw_pdf}", src.as_uri()], check=True, timeout=600)
    doc = pymupdf.open(raw_pdf)
    texts = [norm(doc[i].get_text()) for i in range(len(doc))]
    toc = [[1, "表紙", 1]]
    toc_page = next((i for i in range(1, len(doc)) if "目次" in texts[i][:20]), 1)
    toc.append([1, "目次", toc_page + 1])
    page = toc_page + 1
    missing = []
    for level, needle, label in toc_entries(src.read_text(encoding="utf-8")):
        key = norm(needle)
        found = next((i for i in range(page, len(doc)) if key in texts[i]), None)
        if found is None:
            missing.append(label)
            continue
        page = found
        toc.append([level, label, found + 1])
    doc.set_toc(toc)
    doc.set_metadata({"title": title, "author": "クラウド接続セキュリティナビ", "subject": "AWS / Azure 端末別接続の経路・セキュリティ・ログ", "creator": "Microsoft Edge (headless) + PyMuPDF"})
    doc.save(pdf, garbage=3, deflate=True)
    doc.close()
    raw_pdf.unlink()
    links = sum(1 for p in pymupdf.open(pdf) for l in p.get_links() if l.get("kind") in (pymupdf.LINK_URI, pymupdf.LINK_GOTO, pymupdf.LINK_NAMED))
    print(f"{pdf.name}: {len(pymupdf.open(pdf))} ページ ・ {pdf.stat().st_size / 1024 / 1024:.1f} MB ・ しおり {len(toc)} ・ リンク {links} ・ 見出しが見つからない {missing}")
