"""仕様書 (開発・運用担当者向け) の HTML を作る。"""
import re

from common import (APP_VERSION, DEF, DOC_DATE, KIND, ROOT, Doc, e, link, patterns, table)

d = Doc("仕様書", "端末ごとの AWS / Azure 接続経路・セキュリティ・ログを図解し、公式情報を手動で更新するデスクトップアプリ")
P = patterns()
n_facts = sum(len(p["facts"]) for p in P) + len(DEF["facts"])
n_pages = len({f["url"] for p in P for f in p["facts"]} | {f["url"] for f in DEF["facts"]})

# ---------------------------------------------------------------- 1
d.h1("概要")
d.h2("目的")
d.p("社内の端末 (社給 PC・モバイル・ブラウザのみの個人端末・拠点の LAN 端末・IoT 機器) から AWS / Azure 上の業務システムへつなぐ方式について、"
    "通信がどこを通り (NW 経路)、どこでどの対策を掛け (セキュリティ)、どこに何の記録が残るか (ログ)、どう作るか (構築手順) を、"
    "公式ドキュメントで確かめた事実だけで図解し、評価できるようにする。セキュリティの観点を中心に置く。")
d.p("あわせて、クラウド事業者の公式情報と、信頼できるセキュリティ情報 (公的機関・事業者の脆弱性情報) を利用者が<b>手動で</b>ダウンロードし、"
    "<b>ファイル</b>と <b>SQL Server</b> のそれぞれに履歴として残せるようにする。図解の内容 (定義) の更新も手動とする。")
d.h2("対象範囲")
d.raw(table(["項目", "内容"], [
    ["クラウド", "AWS・Microsoft Azure (Microsoft Entra を含む)"],
    ["接続方式", f"{len(P)} 方式 (AWS {sum(p['cloud']=='AWS' for p in P)}・Azure {sum(p['cloud']=='Azure' for p in P)})。拠点接続・専用線接続・リモートアクセス VPN・ゼロトラスト・仮想デスクトップ・管理者アクセス・インターネット公開・IoT"],
    ["端末", "、".join(x["name"] for x in DEF["devices"])],
    ["図解する内容", "NW 経路 (区域・通信・プロトコル)、各箇所のセキュリティ対策とログ、認証基盤・制御面、端末ごとの可否と条件"],
    ["根拠", f"公式ドキュメント {n_pages} ページから切り出した英文の一節 {n_facts} 件 (定義 v{DEF['version']}・{DEF['capturedAt']} 確認)"],
    ["情報の取得", f"情報源 {len(DEF['sources'])} 件 + 公式ページ {n_pages} 件を手動ダウンロード。自動取得・自動更新はしない"],
    ["保存先", "ファイル (データフォルダ) / SQL Server (Express 可) のいずれか、または両方。保存先ごとに独立した履歴"],
], "kv"))
d.h2("用語")
d.raw(table(["用語", "意味"], [
    ["方式 (pattern)", "端末からクラウドの業務システムへつなぐ 1 つのやり方 (例: AWS Client VPN)"],
    ["hop", "経路上の箱 1 つ (端末・回線・接続終端・ハブ・検査・業務システムなど)。認証基盤・制御面は経路の外の hop として扱う"],
    ["定義", "方式・端末・対策・ログ・手順・脅威・制約・裏付け・情報源をまとめた JSON。アプリに埋め込んだ版 1 と、利用者が手動で更新した版がある"],
    ["裏付け (fact)", "定義の記述の根拠。公式ページの URL と、そのページ本文にそのまま載っている英文の一節 (anchor)、日本語の要約の組"],
    ["一節の照合", "取り直した公式ページに anchor がまだ載っているかを調べること。載っていなければ「要確認」"],
    ["情報源 (source)", "手動で取りに行く先 (CISA KEV・NVD・MSRC・RSS・IP 範囲など)。公式ページも facts の URL ごとに 1 情報源になる"],
    ["保存先 (store)", "ファイル保存 (FileHistoryStore) と SQL Server 保存 (SqlHistoryStore)。同じ操作の口を持つ"],
    ["WatchKeywords", "方式ごとの語 (製品名・プロトコル名)。脆弱性情報やお知らせをその方式に結び付けるのに使う"],
]))

# ---------------------------------------------------------------- 2
d.h1("システム構成")
d.h2("全体構成")
d.raw("""<svg class="arch" viewBox="0 0 900 360" xmlns="http://www.w3.org/2000/svg" font-family="Yu Gothic UI, Meiryo, sans-serif" font-size="12">
<defs><marker id="ar" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0,0 L10,5 L0,10 z" fill="#52606d"/></marker></defs>
<rect x="10" y="130" width="120" height="70" rx="8" fill="#f4f6f8" stroke="#7b8794"/><text x="70" y="160" text-anchor="middle" font-weight="bold">利用者</text><text x="70" y="180" text-anchor="middle" font-size="10.5">画面操作・コマンド</text>
<rect x="170" y="40" width="270" height="270" rx="10" fill="#eef4fb" stroke="#1e5aa8" stroke-width="1.5"/><text x="305" y="62" text-anchor="middle" font-weight="bold" fill="#1e5aa8">CloudSecNavi.exe (WinForms・.NET 10)</text>
<rect x="190" y="78" width="230" height="58" rx="6" fill="#fff" stroke="#1e5aa8"/><text x="305" y="100" text-anchor="middle" font-weight="bold">CloudSecNavi.App</text><text x="305" y="120" text-anchor="middle" font-size="10.5">9 タブの画面・--download・--shots</text>
<rect x="190" y="150" width="230" height="145" rx="6" fill="#fff" stroke="#1e5aa8"/><text x="305" y="172" text-anchor="middle" font-weight="bold">CloudSecNavi.Core</text>
<text x="200" y="194" font-size="10.5">・定義 (検査・差分・版管理)</text><text x="200" y="212" font-size="10.5">・取得 (HttpFetcher)・解析 (Analyzer)</text><text x="200" y="230" font-size="10.5">・保存 (File / Sql HistoryStore)</text><text x="200" y="248" font-size="10.5">・図の配置・SVG・手順書 HTML</text><text x="200" y="266" font-size="10.5">・セキュリティ評価 (Assessor)</text><text x="200" y="284" font-size="10.5">・一節の照合 (OfficialText)</text>
<rect x="520" y="20" width="370" height="78" rx="8" fill="#fdf6e9" stroke="#b07a00"/><text x="705" y="42" text-anchor="middle" font-weight="bold" fill="#8a5a00">インターネット (手動ダウンロード時だけ)</text><text x="530" y="64" font-size="10.5">AWS / Microsoft 公式ドキュメント・更新情報・IP 範囲</text><text x="530" y="84" font-size="10.5">CISA KEV・NVD API・MSRC・JPCERT/CC・IPA</text>
<rect x="520" y="118" width="370" height="78" rx="8" fill="#e3f4e8" stroke="#1d6b36"/><text x="705" y="140" text-anchor="middle" font-weight="bold" fill="#1d6b36">ファイル (データフォルダ)</text><text x="530" y="162" font-size="10.5">downloads\\ 本文・history\\ 履歴 (JSON Lines)</text><text x="530" y="182" font-size="10.5">definitions\\ 現在の定義と版・state\\ 一節の状態</text>
<rect x="520" y="216" width="370" height="78" rx="8" fill="#e8f3fc" stroke="#0f5a9c"/><text x="705" y="238" text-anchor="middle" font-weight="bold" fill="#0f5a9c">SQL Server (使う操作のときだけ接続)</text><text x="530" y="260" font-size="10.5">CloudSecNaviDb: t_download (本文は GZip)・t_fact_check</text><text x="530" y="280" font-size="10.5">t_feed_item・t_definition_version・t_assessment・t_operation_log</text>
<rect x="190" y="318" width="230" height="34" rx="6" fill="#fff" stroke="#7b8794" stroke-dasharray="5 3"/><text x="305" y="340" text-anchor="middle" font-size="10.5">埋め込みの定義 (definitions.json・版 1)</text>
<line x1="130" y1="165" x2="188" y2="110" stroke="#52606d" stroke-width="1.6" marker-end="url(#ar)"/>
<line x1="420" y1="200" x2="518" y2="60" stroke="#52606d" stroke-width="1.6" marker-end="url(#ar)"/>
<line x1="420" y1="215" x2="518" y2="157" stroke="#52606d" stroke-width="1.6" marker-end="url(#ar)"/>
<line x1="420" y1="235" x2="518" y2="255" stroke="#52606d" stroke-width="1.6" marker-end="url(#ar)"/>
<line x1="305" y1="318" x2="305" y2="297" stroke="#52606d" stroke-width="1.4" marker-end="url(#ar)"/>
</svg>""")
d.p("起動時に読むのは設定ファイルと定義 (JSON) だけで、インターネットと SQL Server には利用者が該当の操作をしたときだけ接続する。")
d.h2("プロジェクト構成")
d.raw(table(["プロジェクト", "種類", "役割"], [
    ["src/CloudSecNavi.Core", "クラス ライブラリ (net10.0-windows)", "定義モデル・検査・差分・版管理、取得・解析、ファイル / SQL Server 保存、図の配置・SVG、手順書 HTML、セキュリティ評価。埋め込みリソース: definitions.json・schema.sql"],
    ["src/CloudSecNavi.App", "WinForms 実行ファイル (CloudSecNavi.exe)", "メイン画面 (9 タブ)、ダイアログ、GDI+ 描画、コマンドライン (--download・--shots・--settings)"],
    ["tests/CloudSecNavi.Tests", "xUnit 2.9.3", "単体・結合テスト 45 件 (SQL Server 実機・画面生成を含む)"],
    ["db/01_create_schema.sql", "SQL", "SQL Server の表と索引。何度流してもよい (無い表だけ作る)"],
    ["research/", "調査資料", "SCHEMA.md (定義の書式)・verify_anchor.py (一節の照合)・out/*.json (調査結果)・build_definitions.py (定義の組み立て)・notes.txt"],
    ["build/", "スクリプト", "make-icon.ps1 (アイコン生成)・create-shortcut.ps1 (発行とショートカット)"],
    ["起動.cmd / 手動ダウンロード.cmd", "バッチ", "発行済みでなければ発行して起動 / 画面を開かずに手動ダウンロード"],
]))
d.h2("使用技術・依存")
d.raw(table(["項目", "内容"], [
    ["言語・実行環境", "C# (LangVersion latest)・.NET 10 (Windows デスクトップ ランタイム)"],
    ["画面", "Windows Forms (デザイナー不使用・コードで構築)、図は GDI+ で自前描画"],
    ["外部パッケージ", "Microsoft.Data.SqlClient 6.1.7 のみ (SQL Server 保存時だけ読み込まれる)"],
    ["データベース", "SQL Server 2022 Express で確認 (既定 .\\SQLEXPRESS、Windows 認証)"],
    ["発行", "framework-dependent・win-x64・ReadyToRun。Release 出力 dist\\ (約 18MB)"],
    ["テスト", "xUnit 2.9.3・Microsoft.NET.Test.Sdk 17.14.1"],
], "kv"))

# ---------------------------------------------------------------- 3
d.h1("動作環境と非機能要件")
d.h2("動作環境")
d.raw(table(["項目", "要件"], [
    ["OS", "Windows 10 / 11 (x64)"],
    ["ランタイム", ".NET 10 デスクトップ ランタイム"],
    ["SQL Server", "任意。SQL Server 保存を使う場合のみ (Express 可)。DB と表はアプリの「SQL Server を準備」で作成"],
    ["ネットワーク", "手動ダウンロード時だけ HTTPS (443) で外部へ。Windows のプロキシ設定に従う (既定の資格情報を使用)"],
    ["画面", "1000 × 640 以上 (既定 1400 × 900)。高 DPI (PerMonitorV2) 対応"],
], "kv"))
d.h2("低スペック PC への配慮 (要件と実装)")
d.raw(table(["要件", "実装"], [
    ["速く起動する", "起動時は設定と定義 JSON (約 0.6MB) を読むだけ。ネットワーク・SQL Server に触らない。タブの中身は初めて開いたときに生成。ReadyToRun 発行で JIT を減らす"],
    ["メモリを食わない", "ワークステーション GC・非同時 GC。差分表示は 400 万マス (約 16MB) を超えると行の出現回数による比較に切り替える"],
    ["大きなファイルで止まらない", "取得は 1 ファイル 64MB まで (設定で 4〜512MB)。取得・解析・保存は UI スレッド外 (Task.Run + ConfigureAwait(false))。中止ボタン"],
    ["履歴を何度も読まない", "ファイル保存のダウンロード履歴は、ファイル長が変わらない間はメモリ上の一覧を使う"],
], "kv"))
d.h2("実測 (Intel N95・メモリ 16GB・Windows 11 Pro)")
d.raw(table(["項目", "結果"], [
    ["起動 (発行版を 3 回)", "1.70 秒 / 1.21 秒 / 1.25 秒 (ウィンドウが入力待ちになるまで)・作業メモリ 65〜66MB"],
    ["情報源 11 件を両方へ", "22 件すべて成功。2 回目は「変化なし」と判定"],
    ["公式ページ 319 件を両方へ", f"638 件すべて成功・一節 {n_facts} 件すべて一致"],
    ["SQL Server の本文圧縮", "KEV 1.8MB → 199KB、サービス タグ 4.9MB → 609KB など (GZip)"],
], "kv"))

# ---------------------------------------------------------------- 4
d.h1("画面構成")
d.p("メイン画面は上部の「端末」選択 (全タブ共通) と 9 つのタブ、下部のステータスバー (定義の版・方式数・裏付け数と要確認数・データフォルダ・起動時間) からなる。操作の詳細は「機能説明書」に記す。")
d.raw(table(["#", "タブ", "主な機能", "外部接続"], [
    ["1", "方式と図解", "方式一覧 (区分別)、経路図 (クリックで箇所の詳細)、端末ごとの可否、PNG/SVG 保存、図のコピー、手順書 HTML 出力", "なし"],
    ["2", "セキュリティ評価", "対策のチェック、点数・判定、脅威の守られ方、評価の保存 (ファイル / SQL Server) と履歴", "SQL 保存時のみ"],
    ["3", "ログ", "方式ごとのログ一覧、調べたいことからの逆引き、既定で無効のログの抽出", "なし"],
    ["4", "構築手順", "手順一覧、詳細、CLI のコピー", "なし"],
    ["5", "端末別比較", "方式 × 端末の可否表、セルの条件表示、もう一方のクラウドの同区分", "なし"],
    ["6", "情報の手動更新", "情報源の選択、ファイル / SQL Server / 両方へのダウンロード、結果と新着・関係項目", "インターネット・SQL"],
    ["7", "履歴", "保存先別の履歴 (ダウンロード・定義の版・評価・操作)、差分、本文、一節の結果", "SQL 表示時のみ"],
    ["8", "定義", "定義の取り込み・書き出し、要確認の裏付けの確認と修正、情報源の編集、版の巻き戻し、調査メモ", "SQL 記録時のみ"],
    ["9", "設定", "データフォルダ、接続文字列、接続テスト、DB 準備、操作者名、NVD 期間、取得上限、既定の表示元", "SQL 操作時のみ"],
]))

# ---------------------------------------------------------------- 5
d.h1("定義データ仕様")
d.p("定義は JSON (UTF-8・camelCase)。アプリに埋め込んだ版 1 (src/CloudSecNavi.Core/Data/definitions.json) と、利用者が更新した版 (データフォルダ\\definitions\\current.json) がある。"
    "起動時は current.json を優先し、無い・読めない・検査で誤りがある場合は埋め込みの版で起動して警告を出す。")
d.h2("全体 (Definition)")
d.raw(table(["項目", "型", "内容"], [
    ["version", "整数", "版。更新のたびに +1"], ["title / capturedAt / note", "文字列", "題名 / 公式確認日 / この版の変更内容"],
    ["devices", "配列", "端末 8 種 (id・name・description)"], ["patterns", "配列", "方式 (下記)"],
    ["platformLogs / platformControls", "配列", "クラウド共通のログ・対策 (cloud = AWS | Azure を持つ)"],
    ["facts", "配列", "共通ログ・共通対策の裏付け"], ["sources", "配列", "手動で取りに行く情報源"],
    ["nvdKeywords", "文字列配列", "NVD を検索する語"], ["researchNotes", "文字列配列", "事前調査で確かめきれなかったこと・公式どうしの食い違い"],
], widths=["26%", "14%", "60%"]))
d.h2("方式 (Pattern) と構成要素")
d.raw(table(["要素", "項目", "内容"], [
    ["Pattern", "id・cloud・name・category・summary・useCases・watchKeywords", "id は aws- / azure- で始まる。category は 8 区分のいずれか"],
    ["devices[]", "device・support・client・note・factRef", "support = 可 | 条件付き | 不可 | 対象外。8 端末すべてを持つ"],
    ["hops[]", "id・kind・name・zone・protocol・detail・security[]・logs[]", "kind = " + " | ".join(KIND) + "。identity / management は経路の外。security は対策の title、logs はログの name と一致させる"],
    ["controls[]", "id・layer・title・detail・level・setting・threat・factRef", "layer = ID・認証 | 端末 | ネットワーク | 暗号化 | アクセス制御 | 監視・ログ | 運用・鍵管理 | データ保護。level = 必須 | 推奨 | 任意"],
    ["logs[]", "id・name・service・hop・records・answers[]・enable・defaultOn・retention・factRef", "answers はこのログで答えられる調査の問い。defaultOn = true | false | null (不明)"],
    ["buildSteps[]", "no・title・detail・console・cli・security・factRef", "CLI は公式 CLI リファレンスで確かめたコマンド・オプションのみ"],
    ["threats[]", "threat・impact・mitigations[]", "mitigations は controls の id"],
    ["limits[]", "text・factRef", "上限・制約・提供終了予定"],
    ["facts[]", "id・url・anchor・ja", "anchor は公式ページ本文にそのまま載る英文の一節 (8〜25 語)"],
    ["sources[]", "id・name・kind・url・publisher・trust・cloud・keywords[]・description・enabled", "kind = rss | kev | nvd | aws-ip-ranges | azure-service-tags | page"],
], widths=["15%", "35%", "50%"]))
d.h2("検査 (DefinitionValidator)")
d.p("取り込み・編集・巻き戻しの前に必ず検査し、<b>誤り</b>が 1 件でもあれば適用しない。<b>警告</b>は表示だけ。")
d.raw(table(["区分", "検査内容"], [
    ["誤り", "version ≥ 1、方式が 1 件以上、id の重複 (方式・fact・情報源・hop・対策)、cloud が AWS / Azure、主経路の hop が 2 つ以上、kind・support・level・情報源 kind の値、"
             "factRef の参照先、脅威の mitigations の参照先、fact と情報源の URL が https の絶対 URL、anchor が空でない"],
    ["警告", "8 端末のいずれかの可否が無い、hop の logs がログ一覧 (方式 + 共通) に無い、ログの hop が無い"],
]))
d.h2("収録数 (定義 v1)")
rows = []
for p in P:
    rows.append([e(p["category"]), e(p["cloud"]), e(p["name"]), len(p["hops"]), len(p["controls"]), len(p["logs"]), len(p["buildSteps"]), len(p["threats"]), len(p["limits"]), len(p["facts"])])
rows.append(["", "", "<b>クラウド共通</b>", "", len(DEF["platformControls"]), len(DEF["platformLogs"]), "", "", "", len(DEF["facts"])])
d.raw(table(["区分", "クラウド", "方式", "hop", "対策", "ログ", "手順", "脅威", "制約", "裏付け"], rows, "small",
            ["13%", "7%", "36%", "6%", "6%", "6%", "6%", "6%", "6%", "8%"]))
d.p(f"合計: 裏付け {n_facts} 件 (公式ページ {n_pages} 件)・調査メモ {len(DEF['researchNotes'])} 件。")

# ---------------------------------------------------------------- 6
d.h1("情報源と手動ダウンロード仕様")
d.h2("情報源")
rows = []
for s in DEF["sources"]:
    rows.append([e(s["name"]) + f'<br><span class="mono">{e(s["id"])}</span>', e(s["publisher"]) + "<br>" + e(s["trust"]), e(s["kind"]), e(s["cloud"]),
                 f'<span class="mono">{e(s["url"])}</span>', ("全件" if not s["keywords"] else e("、".join(s["keywords"])))])
d.raw(table(["情報源", "発行元・信頼の根拠", "種類", "対象", "URL", "絞り込む語"], rows, "small", ["18%", "15%", "9%", "6%", "25%", "27%"]))
d.p("NVD の検索語: " + e("、".join(DEF["nvdKeywords"])))
d.p(f"このほか、facts の URL ごとに公式ページの情報源 (kind = page、id = doc- + URL の SHA-256 先頭 12 桁) を作る ({n_pages} 件)。")
d.h2("処理の流れ (DownloadService)")
d.raw("""<ol>
<li>利用者が情報源と保存先 (ファイル / SQL Server / 両方) を選び、確認ダイアログで OK を押す (コマンドラインでは引数で指定)。</li>
<li>保存先ごとに準備する (フォルダ作成 / DB と表の作成)。準備できない保存先は全情報源を「保存失敗」とし、使える保存先だけで続ける。</li>
<li>情報源ごとに 1 回だけ取得する (種類別の取得方法は下表)。</li>
<li>保存先ごとに、その保存先にある<b>成功した最新の取得分</b>を前回として読み、解析・比較する。</li>
<li>記録 (本文・一節の確認結果・項目) を保存する。取得失敗も記録する (本文なし。前回の比較対象にはしない)。</li>
<li>終わったら保存先ごとに操作の記録 (件数・成功・失敗・変化あり) を残す。一節の確認結果を画面の「要確認」状態 (state\\fact-status.json) に反映する。</li>
</ol>""")
d.h2("種類別の取得・解析")
d.raw(table(["種類", "取得", "解析・比較", "保存する項目"], [
    ["page", "docs.aws.amazon.com の .html は同じ場所の .md (公式 Markdown 版)。それ以外はそのまま", "本文を正規化し SHA-256。その URL を出典とする全 fact の一節を照合。見つからなければ近い行 (一節の単語を 5 割以上含む行) を 3 つまで残す", "一節の確認結果"],
    ["kev", "JSON 1 回", "cveID ごとに 1 項目。前回に無い cveID を新着。ランサムウェア悪用の有無を深刻度に", "新着・語に当たるもの・方式に関係するもの"],
    ["nvd", "検索語ごとに CVE API 2.0 (keywordSearch・pubStartDate/pubEndDate・resultsPerPage=200)。間隔 6.5 秒。要る項目だけを 1 つの JSON にまとめる", "CVE id で重複をまとめ、検索語を併記。CVSS v4.0 → v3.1 → v3.0 の順に基本値", "すべて"],
    ["rss", "1 回 (RSS 2.0・RSS 1.0 (RDF)・Atom を判別)", "guid → link → 題名を鍵に新着判定。HTML 断片は文字列化", "新着・語に当たるもの・方式に関係するもの"],
    ["aws-ip-ranges", "JSON 1 回", "東京・大阪・GLOBAL の IPv4/IPv6 を「サービス|地域|範囲」の集合にし、前回との増減をサービス × 地域ごとに 1 項目", "変化した組 (初回は全組)"],
    ["azure-service-tags", "案内ページ (details.aspx?id=56519) から ServiceTags_Public_yyyyMMdd.json の URL を拾い、JSON を取得", "東日本・西日本の地域タグと接続方式に関係するタグ (AzureFrontDoor.*・GatewayManager・WindowsVirtualDesktop など 17 種) の範囲の増減", "変化したタグ (初回は全タグ)"],
], widths=["12%", "28%", "40%", "20%"]))
d.h2("変化の判定")
d.raw(table(["結果", "条件"], [
    ["失敗", "HTTP 2xx 以外・時間切れ・上限超過・通信エラー (本文は保存しない)"],
    ["要確認", "公式ページで一節が 1 件でも見つからない、または本文を読み取れない (形式の変化。本文は保存する)"],
    ["初回", "その保存先に成功した前回分が無い"],
    ["変化なし", "前回と SHA-256 が同じ (公式ページは正規化後の本文、それ以外は取得したバイト列)"],
    ["変化あり", "上記以外"],
]))
d.h2("一節の照合 (OfficialText) の正規化")
d.ul([
    "HTML は script / style / head / noscript / svg を捨て、ブロック要素 (p・div・li・tr・h1〜h6 など) で改行し、残りのタグを空白にして実体参照を戻す。",
    "Markdown・HTML とも、比較は <code>*</code> <code>`</code> <code>\\</code> を外し、空白 (改行・NBSP を含む) を 1 つにつめた形どうしの部分一致 (大文字小文字は区別)。",
    "事前調査に使った research/verify_anchor.py は同じ規則で実装し、定義の全一節を検査している (ng = 0)。",
])
d.h2("方式への結び付け (KeywordMatcher)")
d.ul([
    "照合する文字列は 題名 + 分類 + 要約。方式の WatchKeywords と情報源の keywords を大文字小文字を区別せずに探す。",
    "5 文字以下の英数字だけの語 (VPN・RDP・WAF・DCV・IKE など) は前後が英数字でないときだけ一致とする (誤一致を減らす)。",
    "情報源の cloud が AWS / Azure のときは同じクラウドの方式にだけ結び付ける。共通の情報源は全方式が対象。",
    "保存する項目 = 情報源の語に当たるもの + 方式に関係するもの + 新着 (関係が無くても新着は残す)。情報源に語が無ければ全件。",
])
d.h2("通信の仕様 (HttpFetcher)")
d.ul([
    "User-Agent はブラウザ相当 + CloudSecNavi/1.0 (Microsoft の一部サイトがブラウザ以外を 403 で断るため)。Accept-Language は en-US 優先。",
    "自動解凍 (gzip・deflate・brotli)、接続待ち 20 秒、全体 120 秒。Content-Length または読み取り中に上限を超えたら打ち切る。",
    "プロキシは Windows の設定に従い、既定の資格情報を渡す。",
])

# ---------------------------------------------------------------- 7
d.h1("保存仕様")
d.h2("ファイル保存 (FileHistoryStore)")
d.p("データフォルダの既定は <code>ドキュメント\\CloudSecNavi</code> (設定で変更可)。")
d.raw(table(["パス", "内容", "形式"], [
    ["downloads\\&lt;情報源 id&gt;\\yyyyMMdd-HHmmss-fff.&lt;拡張子&gt;", "取得した本文 (そのまま)。拡張子は Content-Type から json / xml / md / html / txt", "取得したまま"],
    ["history\\downloads.jsonl", "ダウンロードの記録 1 行 1 件 (下表の項目)", "JSON Lines (UTF-8)"],
    ["history\\checks\\&lt;鍵&gt;.json", "一節の確認結果 (factId・patternId・url・found・nearest)", "JSON"],
    ["history\\items\\&lt;鍵&gt;.json", "保存した項目 (key・title・link・published・summary・category・severity・matchedPatterns・matchedKeywords・isNew)", "JSON"],
    ["history\\definitions.jsonl", "定義の版の記録 (version・appliedAt・operator・action・reason・summary・sha256・filePath)", "JSON Lines"],
    ["definitions\\current.json", "現在の定義 (一時ファイルに書いてから置き換え)", "JSON"],
    ["definitions\\history\\vNNNN_yyyyMMdd-HHmmss-fff.json", "版ごとの定義の全体", "JSON"],
    ["history\\assessments.jsonl", "セキュリティ評価の記録", "JSON Lines"],
    ["history\\operations.jsonl", "操作の記録 (at・operator・machine・action・detail)", "JSON Lines"],
    ["state\\fact-status.json", "一節の最新の確認結果 (found・checkedAt・nearest・store・acknowledgedAt)", "JSON"],
], widths=["38%", "47%", "15%"]))
d.p("鍵 = 取得日時 (yyyyMMdd-HHmmss-fff) + _ + 情報源 id。書きかけで壊れた行は読み飛ばす。")
d.h2("ダウンロード記録の項目 (両保存先共通)")
d.raw(table(["項目", "内容"], [
    ["sourceId / sourceName / sourceKind / url", "情報源と実際に取得した URL (サービス タグは JSON の URL)"],
    ["fetchedAt / httpStatus / contentType / bytes", "取得日時 (時差付き)・HTTP 状態・種類・バイト数"],
    ["sha256 / prevSha256", "比較に使うハッシュと前回のハッシュ"],
    ["change / summary / error", "初回・変化なし・変化あり・要確認・失敗 / 要約 / 失敗理由"],
    ["operator / machine / definitionVersion", "操作者 (設定、無ければ Windows のユーザー名)・PC 名・定義の版"],
    ["itemCount / newItemCount / matchedCount / factTotal / factMissing", "項目数・新着数・方式に関係した数・照合した一節の数・見つからなかった数"],
    ["contentPath", "(ファイル保存のみ) 本文ファイルのデータフォルダからの相対パス"],
]))
schema = (ROOT / "db" / "01_create_schema.sql").read_text(encoding="utf-8")
d.h2("SQL Server 保存 (SqlHistoryStore)")
d.p("接続文字列の既定は <code>Server=.\\SQLEXPRESS;Database=CloudSecNaviDb;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=5;</code>。"
    "準備 (EnsureReady) で master に接続して DB が無ければ作り、埋め込みの schema.sql を流す。SQL はすべてパラメーター化、複数表への書き込みは 1 トランザクション、"
    "一節の結果と項目は SqlBulkCopy で一括投入する。本文は GZip で圧縮して保存する。")
for m in re.finditer(r"CREATE TABLE dbo\.(\w+) \((.*?)\n    \);", schema, re.S):
    name, body = m.group(1), m.group(2)
    comment = ""
    cm = re.search(r"-- (.+)\n\s+CREATE TABLE dbo\." + name, schema)
    if cm:
        comment = cm.group(1)
    rows = []
    for line in body.strip().split("\n"):
        line = line.strip().rstrip(",")
        if not line or line.startswith("--"):
            continue
        cmt = ""
        if "--" in line:
            line, cmt = [x.strip() for x in line.split("--", 1)]
            line = line.rstrip(",")
        parts = line.split(None, 2)
        col, typ, rest = parts[0], parts[1], parts[2] if len(parts) > 2 else ""
        flags = []
        if "PRIMARY KEY" in rest: flags.append("主キー (IDENTITY)")
        if "REFERENCES" in rest: flags.append("外部キー (" + re.search(r"REFERENCES (\S+)", rest).group(1) + "・ON DELETE CASCADE)")
        if "DEFAULT" in rest: flags.append("既定 " + re.search(r"DEFAULT \((\d+)\)", rest).group(1))
        null = "NULL 可" if re.search(r"(?<!NOT )NULL", rest) and "NOT NULL" not in rest else ("NOT NULL" if "NOT NULL" in rest or "PRIMARY KEY" in rest else "")
        rows.append([f'<span class="mono">{e(col)}</span>', f'<span class="mono">{e(typ)}</span>', null, e("・".join(flags + ([cmt] if cmt else [])))])
    d.h3(f"{name}　{comment}")
    d.raw(table(["列", "型", "NULL", "備考"], rows, "small", ["28%", "22%", "12%", "38%"]))
idx = re.findall(r"CREATE INDEX (\w+) ON dbo\.(\w+) \(([^)]*)\)( INCLUDE \([^)]*\))?", schema)
d.h3("索引")
d.raw(table(["索引", "表", "列"], [[f'<span class="mono">{e(i[0])}</span>', e(i[1]), e(i[2] + (i[3] or ""))] for i in idx], "small"))

# ---------------------------------------------------------------- 8
d.h1("定義の更新仕様")
d.p("定義は次の手動操作でだけ変わる (自動で取り込む・書き換えることはしない)。どの操作も、検査 → 現在の定義との違いの表示 → 利用者の確認 → 適用 の順に進む。")
d.raw(table(["操作", "内容", "記録の action"], [
    ["定義ファイルを取り込む", "JSON を選ぶ → 読み込み → 理由を入力 → 検査・差分表示 → 適用", "取り込み"],
    ["一節・内容を直す", "要確認の裏付けを選び、anchor・日本語の内容・URL を入力 (候補として近い行を表示)。適用後はその fact の確認状態を消し、次の手動ダウンロードで確かめ直す", "一節の更新"],
    ["確認済みにする", "公式の記述は変わったが定義はこのままでよい場合。fact-status.json に確認日時を入れ、操作の記録を残す (定義の版は変えない)", "(操作の記録のみ)"],
    ["情報源を編集", "表で情報源 (使う・id・名前・種類・URL・発行元・信頼の根拠・クラウド・語) と NVD の検索語を編集", "情報源の編集"],
    ["前の版に戻す", "ファイル (または SQL Server) の版の履歴から選び、その内容を新しい版として適用", "元に戻す"],
    ["埋め込みの版に戻す", "アプリに埋め込んだ版 1 の内容を新しい版として適用", "元に戻す"],
], widths=["20%", "62%", "18%"]))
d.h2("版と記録")
d.ul([
    "新しい版の番号 = 現在の版 + 1 (巻き戻しも番号は増える)。note が空または前と同じなら「操作: 理由」を入れる。",
    "現在の定義は definitions\\current.json に一時ファイル経由で原子的に置き換える。",
    "記録はファイルへ必ず残す。定義タブの「SQL Server にも記録」がオンなら SQL Server にも残す (失敗しても定義の更新は成功とし、失敗を表示)。",
    "保存先に版の履歴が 1 件も無いときは、更新前の版を action「初期」として先に記録する (いつでも戻せるように)。",
    "差分 (DefinitionDiff) は 方式・裏付け・情報源 の追加・削除・変更と、共通ログ・共通対策・端末・NVD 検索語の変更を出す。",
])
d.h2("要確認の状態 (FactStatusBook)")
d.raw(table(["状態", "条件", "表示"], [
    ["未確認", "まだ照合していない", "「未確認」"],
    ["一致", "最新の照合で一節が見つかった", "「一致 (日付)」"],
    ["要確認", "最新の照合で見つからず、確認済みの印が無い", "図の札に ※、評価・ログ・定義タブで赤背景、ステータスバーに件数"],
    ["不一致・確認済み", "見つからないが確認済みの印がある (見つからない状態が続く限り印を保つ。再び見つかったら消す)", "「不一致・確認済み (日付)」"],
]))

# ---------------------------------------------------------------- 9
d.h1("セキュリティ評価仕様")
d.ul([
    "対象 = 方式の対策 + その方式のクラウドの共通対策 (キーは platform: + id)。",
    "重み: 必須 3・推奨 2・任意 1。点数 = 実施済みの重みの合計、満点 = 全対策の重みの合計、割合は四捨五入 (MidpointRounding.AwayFromZero)。",
    "脅威ごとに、mitigations のうち実施済みが 0 件なら「無防備」、一部なら「一部対策」、全部なら「対策済み」。",
    "判定: 必須の未実施あり → 「要対応 (必須の対策に未実施あり)」、無防備の脅威あり → 「要対応 (無防備の脅威あり)」、80% 以上 → 「良好」、それ以外 → 「改善の余地あり」。",
    "チェック状態は設定ファイル (方式 id → 対策キーの一覧) に 1 件ずつ保存する。評価の保存時は点数・満点・必須の未実施数・実施済み一覧・メモを記録する。",
])

# ---------------------------------------------------------------- 10
d.h1("図解・出力仕様")
d.h2("図の配置 (DiagramLayout)")
d.raw(table(["要素", "規則"], [
    ["主経路", "kind が identity / management 以外の hop を定義の順に左から右へ。箱 172 × 92、間隔 104 (論理ピクセル)"],
    ["区域の帯", "続く同じ zone の hop を 1 本の帯でまとめ、区域名を帯の下端に書く。色は 社外・社内拠点・インターネット・通信事業者網・AWS・Azure・Microsoft 網 で塗り分け"],
    ["通信", "箱と箱の間の矢印の上に、次の hop の protocol を 5 行まで折り返して書く"],
    ["札", "箱の下に セキュリティ (緑、6 件まで + 「ほか N 件」) と ログ (橙、4 件まで)。要確認の裏付けを持つ対策は先頭に ※"],
    ["経路の外", "identity / management は上段に破線の箱で置き、identity は 接続終端 → 公開入口 → 業務システム、management は 業務システム → 接続終端 → ハブ の順で最初に見つかった箱へ破線の矢印"],
    ["端末", "端末を選ぶと端末の箱にクライアント名、副題に可否。条件付き (黄)・不可 / 対象外 (赤) は下端に条件の帯"],
    ["文字の折り返し", "全角 1.0・半角 0.55 で幅を見積もり、英単語は行の後半に空白があればそこで折る"],
    ["選択", "クリックした箱は橙の太枠。当たり判定は箱の矩形"],
], "kv"))
d.h2("出力")
d.raw(table(["出力", "仕様"], [
    ["PNG", "倍率 2 で描画し 192 dpi を設定 (Office に貼っても原寸)"],
    ["SVG", "同じ部品から生成 (画面と同じ見た目)。文字は HTML エスケープ"],
    ["図のコピー", "PNG 画像をクリップボードへ"],
    ["手順書 HTML", "1 ファイル (CSS 内蔵・SVG 埋め込み・ライト/ダーク対応・印刷用改ページ)。章: 概要・図解・端末ごとの可否・NW 経路・セキュリティ対策と評価・脅威と対策・ログ・構築手順・制約・関連する脆弱性とお知らせ (ファイル保存の最新分)・出典。外部リンクはすべて target=\"_blank\" rel=\"noopener\""],
], "kv"))

# ---------------------------------------------------------------- 11
d.h1("アプリ自身のセキュリティ設計")
d.raw(table(["脅威", "対策"], [
    ["XML の外部実体 (XXE)・実体展開攻撃", "XmlReaderSettings で DtdProcessing.Ignore・XmlResolver = null・MaxCharactersFromEntities = 1024。外部実体を含む XML は読み取りエラー → 「要確認」として本文だけ残す (テストで確認)"],
    ["SQL インジェクション", "SQL はすべてパラメーター化。DB 名は QUOTENAME 相当 ([ ] のエスケープ) で動的 SQL に渡す"],
    ["秘密情報の漏えい", "既定は Windows 認証 (パスワードを持たない)。API キーを使わない (NVD はキーなしの上限を守る)。トークン・パスワードを保存する機能を持たない"],
    ["改ざんされた定義の取り込み", "取り込み前に検査 (URL は https のみ・参照整合性・値の列挙) と差分表示・確認。全版を履歴に残し巻き戻せる"],
    ["出力物への埋め込み (XSS)", "手順書 HTML・SVG の文字はすべて HTML エスケープ。外部リンクは rel=\"noopener\""],
    ["巨大な応答による停止", "取得上限 (既定 64MB)・時間切れ 120 秒・中止ボタン"],
    ["通信先の偽装", "情報源は https のみ (検査で http を拒否)。証明書検証は .NET 既定 (無効化しない)"],
    ["設定・定義の破損", "書き込みは一時ファイル → 置き換え。読めない設定は既定で起動し .bak を残す。読めない定義は埋め込みの版で起動して警告"],
    ["意図しない自動通信", "起動時・定期実行は無し。取得は確認ダイアログを経た手動操作 (またはコマンドの明示実行) のみ"],
]))

# ---------------------------------------------------------------- 12
d.h1("コマンドラインと設定")
d.h2("コマンドライン")
d.raw(table(["引数", "動作"], [
    ["(なし)", "通常起動"],
    ["--settings &lt;パス&gt;", "別の設定ファイルで起動 (検証用)"],
    ["--download file|sql|both [--group sec|news|ip|page|feeds|all] [--only id1,id2]", "画面を開かずに手動ダウンロード。結果を標準出力へ。終了コード = 失敗件数"],
    ["--shots &lt;フォルダ&gt;", "全タブの画面 (PrintWindow)、iPad 選択時の図解、全方式の図 (PNG・SVG) と手順書 HTML を保存して終了"],
]))
d.p("手動ダウンロード.cmd file|sql|both [グループ] は発行版で --download を呼ぶ。タスク スケジューラ等への登録は行わない。")
d.h2("設定ファイル (%APPDATA%\\CloudSecNavi\\settings.json)")
d.raw(table(["項目", "既定", "内容"], [
    ["connectionString", ".\\SQLEXPRESS / CloudSecNaviDb (Windows 認証)", "SQL Server の接続文字列"],
    ["dataRoot", "空 (= ドキュメント\\CloudSecNavi)", "データフォルダ。環境変数を展開する"],
    ["historyView", "File", "履歴タブの既定の表示元 (File | Sql)"],
    ["nvdDays", "30", "NVD で見る期間 (1〜120 日)"],
    ["maxDownloadMb", "64", "1 ファイルの取得上限 (4〜512MB)"],
    ["operator", "空 (= Windows のユーザー名)", "履歴に残す操作者名"],
    ["checked", "{}", "セキュリティ評価のチェック (方式 id → 対策キー)"],
], widths=["20%", "35%", "45%"]))

# ---------------------------------------------------------------- 13
d.h1("テスト仕様と結果")
tests = [
    ("DefinitionTests", [
        ("Small_definition_is_valid_and_roundtrips", "定義の検査が通り、JSON の往復で内容が変わらない"),
        ("Validator_reports_broken_references_and_values", "factRef・水準・脅威の参照・可否・重複・http を誤りとして出す"),
        ("Diff_lists_added_removed_and_changed", "方式・裏付け・情報源の追加・削除・変更を差分に出す"),
        ("Apply_increments_version_and_records_history_in_files", "適用で版 +1・current.json・初期版の記録・操作の記録、巻き戻しで内容が戻り版は 3"),
        ("Apply_rejects_invalid_definition_without_changing_anything", "誤りのある定義は適用せず current.json も作らない"),
        ("Broken_current_file_falls_back_to_bundled_with_warning", "壊れた current.json では埋め込みの版で起動し警告"),
        ("Fact_status_keeps_acknowledgement_while_still_missing", "確認済みの印は不一致が続く間は保ち、一致で消える"),
        ("Settings_default_connection_string_survives_json", "接続文字列の \\ が JSON 往復で保たれ、壊れた設定は既定 + .bak"),
    ]),
    ("ParserTests", [
        ("Rss2_items_are_parsed_with_dates_and_clean_text", "RSS 2.0 の日時 (時差・PDT 略号) と HTML 断片の文字列化"),
        ("Rdf_and_atom_items_are_parsed", "RSS 1.0 (RDF)・Atom の項目・リンク・分類"),
        ("External_entities_are_not_resolved", "外部実体を含む XML を展開しない (読み取りエラー)"),
        ("Kev_items_mark_ransomware_use", "KEV の版・項目・ランサムウェア悪用の深刻度"),
        ("Aws_ip_ranges_diff_reports_added_and_removed_for_watched_regions", "監視地域だけを集計し、増減をサービス × 地域で出す"),
        ("Service_tags_with_bom_are_parsed_and_diffed", "BOM 付きサービス タグの解析と監視タグの増減"),
        ("Service_tags_json_url_is_found_in_download_page", "案内ページから JSON の URL を拾う"),
        ("Short_keywords_need_word_boundaries (6 例)", "短い語は単語の区切りでだけ一致、長い語は大文字小文字を区別しない"),
        ("Official_text_matches_python_verifier_rules", "HTML 正規化・記号と空白の無視・.md への読み替えが Python 版と同じ"),
        ("Line_diff_falls_back_to_counting_for_large_inputs", "大きな入力で出現回数比較に切り替えても差分を出す"),
    ]),
    ("DownloadTests", [
        ("Page_first_same_changed_and_missing_anchor_are_recorded", "公式ページで 初回 → 変化なし → 変化あり → 要確認、近い行・本文・操作の記録"),
        ("Failed_fetch_is_recorded_without_content", "失敗を本文なしで記録し、前回にしない"),
        ("Kev_new_items_and_pattern_matches", "KEV の新着判定と方式への結び付け、関係の無い新着も残す"),
        ("Rss_keeps_only_related_items_and_marks_new", "語に当たる項目だけを残し、クラウド違いの方式には結び付けない"),
        ("Service_tags_follow_download_page_link", "案内ページ → JSON の 2 段取得"),
        ("Nvd_queries_each_keyword_and_bundles_results", "検索語ごとの問い合わせ・期間指定・重複のまとめ・要る項目だけの保存"),
        ("Both_stores_record_independently_and_unreachable_sql_is_reported", "SQL Server に届かなくてもファイルは保存し、失敗を報告"),
    ]),
    ("SqlStoreTests (.\\SQLEXPRESS に検証用 DB を作成・削除)", [
        ("Schema_is_created_twice_without_error_and_download_roundtrips", "表の作成を 2 回流せる、本文 (GZip)・一節・前回ハッシュ・操作の往復"),
        ("Feed_items_definitions_and_assessments_roundtrip", "項目・定義の版・評価の往復"),
        ("Gzip_roundtrip", "圧縮と展開"),
    ]),
    ("DiagramAndReportTests", [
        ("Layout_puts_main_path_left_to_right_and_side_hops_above", "主経路の並び・経路の外の位置・選択枠・当たり判定・札"),
        ("Conditional_device_shows_band_and_review_mark", "条件付きの帯と要確認の ※"),
        ("Svg_is_well_formed_and_escapes_text", "SVG が整形式で文字をエスケープ"),
        ("Wrap_respects_width_and_line_limit", "折り返しの幅と行数・省略記号"),
        ("Assessment_scores_weights_and_threat_coverage", "重み・満点・必須の未実施・無防備/一部・割合・判定"),
        ("Report_has_all_sections_and_external_links_open_in_new_tab", "手順書の全章と、外部リンクがすべて新しいタブ"),
    ]),
    ("BundledAndUiTests", [
        ("Bundled_definition_is_valid", "埋め込みの定義が誤り 0・警告 0"),
        ("Bundled_definition_covers_both_clouds_and_all_devices", "各クラウド 8 方式以上、全方式が 8 端末・対策 6・ログ 3・手順 5・脅威 3・裏付け 8 以上、対策に裏付け"),
        ("Bundled_facts_point_to_official_sites_only", "裏付けの URL が amazon.com / amazonaws.com / microsoft.com のみ"),
        ("Bundled_sources_are_https_and_cover_security_feeds", "情報源が https で KEV・NVD・IP 範囲 2 種を含む"),
        ("Every_bundled_pattern_renders_and_reports", "全方式 × 全端末で図・SVG・手順書を作れる"),
        ("Main_form_opens_every_tab", "メイン画面の全タブを生成し、方式と端末を切り替えても落ちない"),
    ]),
]
for cls, items in tests:
    d.h3(cls)
    d.raw(table(["テスト", "確かめること"], [[f'<span class="mono">{e(n)}</span>', e(t)] for n, t in items], "small", ["45%", "55%"]))
d.h2("結果")
d.raw(table(["項目", "結果"], [
    ["dotnet test", "45 件すべて合格 (失敗 0・スキップ 0)"],
    ["一節の照合 (Python 版)", "research/out の 4 ファイル計 609 件 (aws-a 120・aws-b 179・azure-a 118・azure-b 192) を検査し ng = 0"],
    ["実ネットでの手動ダウンロード", "情報源 11 件 × 2 保存先 = 22 件成功、2 回目は変化なし。公式ページ 319 件 × 2 = 638 件成功・一節 609 件すべて一致"],
    ["画面", "--shots で全 9 タブ・全 17 方式の図を目視確認"],
], "kv"))

# ---------------------------------------------------------------- 14
d.h1("制約と未確認事項")
d.h2("アプリの制約")
d.ul([
    "対象は AWS と Azure (Entra を含む) の 17 方式。Google Cloud・オンプレミス製品単体の設定手順は持たない。",
    "定義の内容は版の時点 (定義 v1 は 2026-10-24) の公式情報。最新かどうかは「情報の手動更新」で公式ページを取り直して確かめる。",
    "図は定義の hop 順に描く。分岐・冗長経路 (2 本のトンネル等) は箱の説明と札で表し、線の分岐としては描かない。",
    "NVD は API キーを使わないため、検索語 14 個で約 1.5 分かかる。",
    "料金・性能の比較は持たない。",
])
d.h2(f"事前調査で確かめきれなかったこと ({len(DEF['researchNotes'])} 件)")
d.p("推測で埋めず、定義の researchNotes に残した (定義タブの「調査で確かめきれなかったこと」でも表示)。")
d.raw("<ol class='small'>" + "".join(f"<li>{e(n)}</li>" for n in DEF["researchNotes"]) + "</ol>")

out = ROOT / "docs" / "仕様書.html"
out.write_text(d.render([
    f"文書版: 1.0　作成日: {DOC_DATE}",
    f"対象: CloudSecNavi {APP_VERSION} / 定義 v{DEF['version']} (公式確認 {DEF['capturedAt']})",
    "読み手: 開発・運用・セキュリティ担当者",
]), encoding="utf-8")
print("wrote", out, "toc", len(d.toc))
