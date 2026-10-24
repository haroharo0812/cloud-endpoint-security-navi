# 調査結果の書式 (定義ファイル `patterns` の 1 件分)

アプリ「クラウド接続セキュリティナビ」は、AWS / Azure の「端末からクラウド上の業務システムへつなぐ方式」ごとに
NW 経路・セキュリティ対策・ログ・構築手順を図解する。下の JSON が 1 方式 (pattern) 分の定義。
**セキュリティの観点を最重視する**(認証・端末状態・通信制御・暗号化・ログによる追跡)。

調査日は 2026-10-24。事実は必ず公式ドキュメント (docs.aws.amazon.com / aws.amazon.com / learn.microsoft.com / azure.microsoft.com)
で確かめ、`facts[]` に **ページ本文にそのまま載っている英文の一節 (anchor)** を付けて残す。
アプリは後で同じページを取り直し、この一節が残っているかで「公式の記述が変わったか」を判定する。

## anchor のルール (重要)

- 本文にある英文を **そのまま** 8〜25 語ほど切り出す。言い換え・省略・… は不可。
- 表のセルをまたぐ・リンク文字列をまたぐと一致しにくい。1 文の中から取る。
- 必ず `python -I research/verify_anchor.py URL "anchor"` で `OK` を確認する(アプリと同じ正規化)。
  正規化後の本文は `python -I research/verify_anchor.py --dump URL` で見られる。
- docs.aws.amazon.com の `.html` URL を書く(スクリプトが自動で公式 Markdown 版 `.md` を取る)。
- learn.microsoft.com は `https://learn.microsoft.com/en-us/...` の英語版 URL を書く(クエリ文字列なし)。
- 最終ファイルは `python -I research/verify_anchor.py --json research/out/<ファイル>.json` で **ng=0** になること。

## 書式

```jsonc
{
  "id": "aws-client-vpn",                 // 一意。aws- / azure- で始まる kebab-case
  "cloud": "AWS",                          // "AWS" | "Azure"
  "name": "AWS Client VPN (リモートアクセス VPN)",
  "category": "リモートアクセス VPN",     // 拠点接続 | 専用線接続 | リモートアクセス VPN | ゼロトラスト(ZTNA) | 仮想デスクトップ | 管理者アクセス | インターネット公開 | IoT
  "summary": "日本語 2〜4 文。何をどうつなぐ方式か。",
  "useCases": ["在宅勤務の社給 PC から VPC 内の業務システムへ", "..."],

  // 端末ごとの可否。device は次の 8 つを必ず全部書く:
  //   windows / mac / linux / ios (iPhone・iPad) / android / browser (ブラウザだけ・BYOD・シンクライアント) / onprem (拠点の社内 LAN にいる端末) / iot (センサー等の組込み機器)
  "devices": [
    {"device": "windows", "support": "可", "client": "AWS 提供クライアント", "note": "条件・制約を日本語で", "factRef": "f-aws-cvpn-03"}
    // support は "可" | "条件付き" | "不可" | "対象外"(その方式の想定外)。根拠があれば factRef。
  ],

  // NW 経路 (端末 → … → 業務システム の順)。図の箱 1 つ = 1 hop。4〜8 個。
  "hops": [
    {
      "id": "h1",
      "kind": "device",                   // device | access(回線) | internet | edge(CDN/WAF/公開入口) | gateway(VPN/接続終端) | hub(TGW/vWAN/Hub VNet) | firewall | workload(業務システム) | identity(IdP/認証) | management(制御面)
      "name": "利用者端末",
      "zone": "社外",                      // 社外 | 社内拠点 | インターネット | 通信事業者網 | AWS | Azure | Microsoft 網
      "protocol": "OpenVPN (TLS) UDP/TCP 443 または 1194",   // この hop へ入る通信 (分かる範囲で正確に)
      "detail": "日本語。この hop で何が起きるか",
      "security": ["相互 TLS 証明書認証", "SAML による利用者認証"],   // 短い札。controls[].title と対応させる
      "logs": ["Client VPN 接続ログ"]                                  // logs[].name と完全一致させる
    }
  ],
  // identity / management の hop は経路の外 (上側) に描く。主経路は device から workload まで。

  // セキュリティ対策 (最重視)。8〜20 件。
  "controls": [
    {
      "id": "c1",
      "layer": "ID・認証",                // ID・認証 | 端末 | ネットワーク | 暗号化 | アクセス制御 | 監視・ログ | 運用・鍵管理 | データ保護
      "title": "SAML 連携 + 多要素認証",
      "detail": "日本語。何を、どこで、どう設定するか。具体的な設定名・値を書く。",
      "level": "必須",                     // 必須 | 推奨 | 任意  (公式が推奨と書いていれば推奨以上)
      "setting": "Client VPN エンドポイントの認証オプション (federated-authentication)",
      "threat": "パスワード漏えいによるなりすまし接続",
      "factRef": "f-aws-cvpn-05"
    }
  ],

  // ログ。各 hop で取れるログ + 方式全体で取るべきログ。4〜12 件。
  "logs": [
    {
      "id": "l1",
      "name": "Client VPN 接続ログ",
      "service": "CloudWatch Logs",       // 出力先
      "hop": "h3",                         // 主に関係する hop
      "records": "日本語。何が記録されるか (項目名を具体的に)",
      "answers": ["誰が・いつ・どこから接続したか", "認証の失敗"],   // このログで答えられる調査の問い
      "enable": "日本語。有効化方法",
      "defaultOn": false,                  // 既定で有効なら true、無効 false、不明 null
      "retention": "日本語。保持期間 (既定値と設定範囲)",
      "factRef": "f-aws-cvpn-08"
    }
  ],

  // 構築手順。6〜14 ステップ。実在するコンソール操作と CLI だけを書く (存在しないオプションは絶対に書かない)。
  "buildSteps": [
    {
      "no": 1,
      "title": "サーバー証明書を ACM に用意",
      "detail": "日本語",
      "console": "AWS Certificate Manager > 証明書をインポート",
      "cli": "aws acm import-certificate --certificate fileb://server.crt --private-key fileb://server.key --certificate-chain fileb://ca.crt",
      "security": "このステップのセキュリティ上の注意 (日本語)",
      "factRef": "f-aws-cvpn-02"
    }
  ],

  // 脅威と対策の対応 (threat modeling)。4〜10 件。mitigations は controls[].id。
  "threats": [
    {"threat": "端末の盗難・紛失による不正接続", "impact": "日本語", "mitigations": ["c1", "c4"]}
  ],

  // 上限・制約・提供終了予定など、設計上知っておくべきこと。
  "limits": [
    {"text": "日本語", "factRef": "f-aws-cvpn-10"}
  ],

  // 裏付け。上の factRef はすべてここの id を指す。1 方式あたり 10〜30 件。
  "facts": [
    {"id": "f-aws-cvpn-01", "url": "https://docs.aws.amazon.com/vpn/latest/clientvpn-admin/what-is.html",
     "anchor": "AWS Client VPN is a managed client-based VPN service", "ja": "この一節が述べていること (日本語)"}
  ]
}
```

## 出力ファイル

`research/out/<グループ名>.json` に次の形で保存する。

```jsonc
{
  "group": "aws-a",
  "patterns": [ /* 上の pattern を複数 */ ],
  // グループに割り当てがあれば: クラウド全体で使うログ基盤 (logs と同じ書式 + "cloud") と全体共通の対策 (controls と同じ書式 + "cloud")
  "platformLogs": [],
  "platformControls": [],
  "facts": [],          // platformLogs / platformControls が参照する facts
  "notes": ["確かめきれなかったこと・公式に記載が見つからなかったことを日本語で (推測で埋めない)"]
}
```

- 推測で埋めない。公式に書かれていないことは書かないか、notes に「確認できず」と残す。
- 日本語の文は です・ます調ではなく「〜する」「〜できる」の常体で簡潔に。
- 提供終了・新規受付終了・既定値の変更 (2025〜2026 年) は特に注意して拾い、limits に入れる。
