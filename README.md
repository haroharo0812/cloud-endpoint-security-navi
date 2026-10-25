# クラウド接続セキュリティナビ (AWS / Azure)

端末ごと (Windows・Mac・Linux・iPhone/iPad・Android・ブラウザのみ・拠点 LAN・IoT) に、
AWS と Azure へつなぐ方式の **NW 経路・セキュリティ対策・ログ・構築手順** を図解する Windows デスクトップアプリ。
セキュリティの観点 (認証・端末状態・通信制御・暗号化・ログによる追跡) を中心にまとめている。

AWS / Azure の公式情報と、信頼できるセキュリティ情報 (CISA KEV・NVD・MSRC・JPCERT/CC・IPA ほか) を
**手動で** ダウンロードし、**ファイル** と **SQL Server** のそれぞれに履歴を残せる。
定義 (図解する内容) の更新も手動。自動で取りに行ったり書き換えたりする仕組みは持たない。

- C# / .NET 10 WinForms (デザイナー不使用)・外部パッケージは Microsoft.Data.SqlClient だけ
- 低スペック PC (Intel N95・メモリ 16GB で確認) でも 1 秒前後で起動する

資料: [docs/仕様書.pdf](docs/仕様書.pdf) (25 頁・開発/運用/セキュリティ担当向け)・[docs/機能説明書.pdf](docs/機能説明書.pdf) (204 頁・画面ごとの使い方と収録 17 方式の全内容)。どちらも A4・しおり付き。

## 起動

```
起動.cmd                                   … dist が無ければ発行してから起動
pwsh -File build/create-shortcut.ps1       … 発行してデスクトップにショートカットを作る
```

必要なもの: .NET 10 デスクトップ ランタイム。SQL Server (Express 可) は「SQL Server へ保存」を使うときだけ要る。

## 画面 (9 タブ)

| タブ | できること |
|---|---|
| ① 方式と図解 | 方式を選ぶと、端末 → 回線 → 接続終端 → ハブ → 業務システムの経路を図で出す。箱の下に対策 (緑) とログ (橙)、上に認証基盤・制御面。箱をクリックするとその箇所の対策とログの詳細。上の「端末」を変えると、その端末のクライアント名と可否 (条件付き・不可は帯で警告) が図に入る。PNG / SVG 保存、コピー、手順書 HTML 出力 |
| ② セキュリティ評価 | 方式の対策 + クラウド共通の対策に実施済みの印を付けると、重み (必須 3・推奨 2・任意 1) で点数化。必須の未実施・無防備の脅威を出す。評価はファイル / SQL Server に保存して履歴を残せる |
| ③ ログ | 方式ごとのログ (出力先・既定で有効か・保持期間・記録項目)。「調べたいこと」(誰がいつ接続したか 等) を選ぶと、全方式から答えられるログを探す。既定で無効 (要有効化) のものだけに絞れる |
| ④ 構築手順 | ステップごとのコンソール操作・CLI (コピー可)・そのステップのセキュリティ上の注意 |
| ⑤ 端末別比較 | 方式 × 端末の可否表 (○ 可・△ 条件付き・× 不可・－ 対象外)。セルを選ぶと条件と、もう一方のクラウドの同じ区分の方式を並べる |
| ⑥ 情報の手動更新 | 情報源を選んで「ファイルへ」「SQL Server へ」「両方へ」ダウンロード。保存先ごとに前回分と比べて、変化・新着・方式に関係する項目・公式ページの一節の不一致を出す |
| ⑦ 履歴 | ファイル / SQL Server それぞれの履歴 (ダウンロード・定義の版・評価・操作)。前回との差分、保存した本文、一節の確認結果 |
| ⑧ 定義 | 定義ファイルの取り込み (検査 → 違いの確認 → 適用)、公式の記述が変わった裏付けの確認・一節の修正、情報源の編集、前の版へ戻す |
| ⑨ 設定 | データフォルダ、SQL Server 接続文字列 (接続テスト・DB と表の作成)、操作者名、NVD の期間、取得上限 |

## 収録している方式 (定義 v1・2026-10-24 に公式ドキュメントで確認)

<!-- PATTERNS -->
| 区分 | クラウド | 方式 | 対策 | ログ | 手順 | 裏付け | Windows PC (社給) | Mac | Linux PC | iPhone / iPad | Android | ブラウザのみ (BYOD・シンクライアント) | 拠点の社内 LAN の端末 | IoT・センサー機器 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 拠点接続 | AWS | AWS Site-to-Site VPN (拠点間 IPsec VPN) | 12 | 6 | 10 | 30 | － | － | － | － | － | － | ○ | △ |
| 拠点接続 | Azure | Azure VPN Gateway サイト間 VPN (S2S) | 14 | 7 | 11 | 30 | － | － | － | － | － | － | ○ | △ |
| 専用線接続 | AWS | AWS Direct Connect (専用線接続) | 12 | 5 | 10 | 30 | － | － | － | － | － | － | ○ | △ |
| 専用線接続 | Azure | Azure ExpressRoute (専用線・プライベート ピアリング) | 15 | 7 | 10 | 30 | － | － | － | － | － | － | ○ | △ |
| リモートアクセス VPN | AWS | AWS Client VPN (リモートアクセス VPN) | 13 | 5 | 11 | 30 | ○ | ○ | △ | △ | △ | × | － | － |
| リモートアクセス VPN | Azure | Azure VPN Gateway ポイント対サイト VPN (P2S) | 13 | 5 | 10 | 28 | ○ | ○ | △ | △ | △ | × | － | － |
| ゼロトラスト(ZTNA) | AWS | AWS Verified Access (ゼロトラストアクセス) | 11 | 4 | 11 | 30 | ○ | ○ | △ | △ | △ | ○ | ○ | － |
| ゼロトラスト(ZTNA) | Azure | Microsoft Entra Private Access (Global Secure Access) | 15 | 4 | 12 | 41 | ○ | ○ | × | ○ | ○ | △ | △ | － |
| 仮想デスクトップ | AWS | Amazon WorkSpaces Personal (仮想デスクトップ) | 16 | 4 | 11 | 39 | ○ | ○ | ○ | △ | △ | △ | ○ | － |
| 仮想デスクトップ | Azure | Azure Virtual Desktop (仮想デスクトップ) | 16 | 6 | 12 | 45 | ○ | ○ | △ | ○ | ○ | ○ | ○ | － |
| 管理者アクセス | AWS | AWS Systems Manager Session Manager (管理者アクセス) | 16 | 5 | 9 | 29 | ○ | ○ | ○ | △ | △ | ○ | ○ | － |
| 管理者アクセス | AWS | EC2 Instance Connect Endpoint (管理者アクセス) | 10 | 4 | 7 | 25 | ○ | ○ | ○ | △ | △ | △ | ○ | － |
| 管理者アクセス | Azure | Azure Bastion (管理者の RDP / SSH) | 14 | 5 | 10 | 39 | ○ | ○ | △ | △ | △ | ○ | ○ | － |
| インターネット公開 | AWS | インターネット公開 Web (CloudFront + AWS WAF + ALB) | 14 | 6 | 12 | 27 | ○ | ○ | ○ | ○ | ○ | ○ | ○ | △ |
| インターネット公開 | Azure | インターネット公開 Web (Azure Front Door + WAF) | 14 | 7 | 14 | 38 | ○ | ○ | ○ | ○ | ○ | ○ | ○ | △ |
| IoT | AWS | AWS IoT Core (IoT・センサー端末の接続) | 11 | 4 | 9 | 23 | △ | △ | △ | △ | △ | △ | ○ | ○ |
| IoT | Azure | Azure IoT Hub (デバイス接続・メッセージ ルーティング) | 14 | 7 | 10 | 30 | － | － | － | － | － | － | △ | ○ |

クラウド共通: ログ 20 件・対策 24 件 (裏付け 65 件)。○ 可・△ 条件付き・× 不可・－ 対象外。
<!-- /PATTERNS -->

## 手動更新の仕組み

### 情報源 (信頼の根拠つき)

<!-- SOURCES -->
| 情報源 | 発行元 | 信頼の根拠 | 種類 | 絞り込み |
|---|---|---|---|---|
| CISA 悪用が確認された脆弱性カタログ (KEV) | CISA | 米国 CISA (政府機関) | kev | 30 語で絞る (新着は残す) |
| NVD 脆弱性データベース (検索語ごと) | NIST | 米国 NIST (政府機関) | nvd | 全件 |
| Microsoft セキュリティ更新プログラム ガイド (MSRC) | Microsoft | クラウド事業者公式 (MSRC) | rss | 15 語で絞る (新着は残す) |
| AWS セキュリティ情報 (Security Bulletins) | AWS | クラウド事業者公式 | rss | 全件 |
| AWS Security Blog | AWS | クラウド事業者公式 | rss | 全件 |
| AWS の新着情報 (What's New) | AWS | クラウド事業者公式 | rss | 26 語で絞る (新着は残す) |
| Azure の更新情報 (Azure Updates) | Microsoft | クラウド事業者公式 | rss | 27 語で絞る (新着は残す) |
| JPCERT/CC 注意喚起・お知らせ | JPCERT/CC | JPCERT コーディネーションセンター | rss | 全件 |
| IPA 重要なセキュリティ情報 | IPA | 独立行政法人 情報処理推進機構 | rss | 全件 |
| AWS の IP アドレス範囲 (ip-ranges.json) | AWS | クラウド事業者公式 | aws-ip-ranges | 全件 |
| Azure の IP 範囲とサービス タグ (パブリック クラウド) | Microsoft | クラウド事業者公式 | azure-service-tags | 全件 |

NVD の検索語: OpenVPN、IPsec、IKEv2、GlobalProtect、FortiOS、Ivanti Connect Secure、Cisco ASA、NetScaler、SonicWall、Remote Desktop、OpenSSH、Azure VPN、AWS Client VPN、MQTT
<!-- /SOURCES -->

公式ページ (定義の裏付け) は、facts の URL ごとに 1 情報源になる。docs.aws.amazon.com は公式の Markdown 版 (.md) を取る。

### ダウンロードと比較

1. ⑥で情報源を選び、保存先 (ファイル / SQL Server / 両方) のボタンを押す。確認ダイアログのあと取得する
2. 保存先ごとに、その保存先にある前回分 (成功したもの) と比べる
   - 公式ページ: 正規化した本文のハッシュ + 定義の一節 (英文) がまだ載っているか。載っていなければ「要確認」にし、近い行を候補として残す
   - KEV / NVD / RSS: 前回に無かった項目を「新着」、方式の WatchKeywords に当たる項目を「方式に関係」とする。新着は関係が無くても残す
   - IP 範囲: 東京・大阪・GLOBAL (AWS)、東日本・西日本と接続方式に関係するタグ (Azure) のプレフィックスの増減
3. 結果は「初回 / 変化なし / 変化あり / 要確認 / 失敗」。失敗も履歴に残す (前回の比較対象にはしない)
4. 一節の不一致は画面の「要確認」札 (図の ※、評価・ログ・定義タブ) に出る。**定義は自動では変えない**

NVD は API キーなしの上限 (30 秒に 5 回) を守るため、検索語ごとに 6.5 秒あけて問い合わせる。
XML は DTD・外部実体を読まない設定で開く (XXE 対策)。HTTP は Windows のプロキシ設定に従う。

### 保存先

| | ファイル | SQL Server |
|---|---|---|
| 本文 | `downloads\<情報源>\yyyyMMdd-HHmmss-fff.json/xml/html/md` (取得したまま) | `t_download.content_gzip` (GZip 圧縮) |
| ダウンロード履歴 | `history\downloads.jsonl` | `t_download` |
| 一節の確認結果 | `history\checks\<鍵>.json` | `t_fact_check` |
| 新着・関係する項目 | `history\items\<鍵>.json` | `t_feed_item` |
| 定義の版 | `history\definitions.jsonl` + `definitions\history\vNNNN_*.json` | `t_definition_version` |
| セキュリティ評価 | `history\assessments.jsonl` | `t_assessment` |
| 操作 | `history\operations.jsonl` | `t_operation_log` |

データフォルダの既定は `ドキュメント\CloudSecNavi`。SQL Server の既定は `.\SQLEXPRESS` の `CloudSecNaviDb`
(⑨の「SQL Server を準備」で作成。スクリプトは `db\01_create_schema.sql`、何度流してもよい)。

### 定義の更新 (手動)

- **取り込み**: 定義ファイル (JSON) を選ぶ → 検査 (誤りがあれば取り込まない) → 現在の定義との違いを表示 → OK で適用
- **一節の修正**: 要確認の裏付けを選び、公式ページの現行の一節・日本語の内容・URL を直す
- **確認済みにする**: 公式の記述は変わったが定義はこのままでよい場合
- **情報源の編集**: 取りに行く先・絞り込む語・NVD の検索語
- **前の版に戻す / 埋め込みの版に戻す**

どの操作でも版が 1 つ上がり、ファイルの履歴に必ず残る (「SQL Server にも記録」をオンにすると SQL Server にも)。
最初の変更のときは元の版も履歴に入れるので、いつでも戻せる。

### コマンドで手動ダウンロード

```
CloudSecNavi.exe --download file|sql|both [--group sec|news|ip|page|feeds|all] [--only id1,id2]
手動ダウンロード.cmd both feeds
```

タスク スケジューラ等への登録はしない (手動で実行する用)。

## 低スペック PC への配慮

- 起動時に読むのは設定と定義 (JSON 1 つ) だけ。ネットワークにも SQL Server にもつながない
- タブの中身は初めて開いたときに作る
- 発行は ReadyToRun (起動時の JIT を減らす)・ワークステーション GC・非同時 GC
- 差分表示は 400 万マスを超えると行の出現回数の比較に切り替える (メモリを食わない)
- 取得は 1 ファイル 64MB まで (設定で変更可)

## フォルダ構成

```
src/CloudSecNavi.Core   定義・取得・解析・保存 (ファイル/SQL Server)・図の配置・SVG・手順書 HTML・評価
src/CloudSecNavi.App    WinForms 画面 (9 タブ)・--download・--shots
tests/CloudSecNavi.Tests  xUnit (SQL Server 実機テストを含む。つながらない環境では中身を飛ばす)
db/01_create_schema.sql   SQL Server の表
research/                 事前調査 (SCHEMA.md・verify_anchor.py・out/*.json・build_definitions.py)
docs/screenshots          全タブの画面と全方式の図 (--shots で再生成)
docs/build                仕様書・機能説明書の生成 (HTML → Edge で A4 PDF → しおり)
```

## 開発

```
dotnet test tests/CloudSecNavi.Tests
python -I research/verify_anchor.py --json research/out/aws-a.json      … 一節が公式ページにあるか (アプリと同じ正規化)
python -I research/build_definitions.py                                   … 調査結果から埋め込みの定義を作る
dist\CloudSecNavi.exe --shots docs\screenshots                            … 画面と図を保存
python docs/build/build_pdf.py                                            … 仕様書・機能説明書の PDF を作り直す (PyMuPDF・Edge が要る)
```
