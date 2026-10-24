"""research/out/*.json (調査結果) をまとめて、アプリに埋め込む定義 src/CloudSecNavi.Core/Data/definitions.json を作る。

ここで足すもの:
  - 端末 8 種の名前と説明
  - 情報源 (手動で取りに行く先。信頼の根拠つき)
  - NVD の検索語
  - 方式ごとの WatchKeywords (脆弱性情報・お知らせを方式に結び付ける語)
使い方: python -I research/build_definitions.py
"""
import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "CloudSecNavi.Core" / "Data" / "definitions.json"
GROUPS = ["aws-a", "aws-b", "azure-a", "azure-b"]

DEVICES = [
    {"id": "windows", "name": "Windows PC (社給)", "description": "会社が管理する Windows 10/11 の PC"},
    {"id": "mac", "name": "Mac", "description": "macOS の PC"},
    {"id": "linux", "name": "Linux PC", "description": "Ubuntu などのデスクトップ Linux"},
    {"id": "ios", "name": "iPhone / iPad", "description": "iOS / iPadOS の端末"},
    {"id": "android", "name": "Android", "description": "Android のスマートフォン・タブレット"},
    {"id": "browser", "name": "ブラウザのみ (BYOD・シンクライアント)", "description": "クライアントを入れられない個人端末やシンクライアント。Web ブラウザだけで使う"},
    {"id": "onprem", "name": "拠点の社内 LAN の端末", "description": "本社・支店などの社内ネットワークにつながった端末 (拠点の回線・VPN 機器を経由)"},
    {"id": "iot", "name": "IoT・センサー機器", "description": "センサー・ゲートウェイなど、人が操作しない組込み機器"},
]

WATCH = {
    "aws-site-to-site-vpn": ["Site-to-Site VPN", "IPsec", "IKE", "Transit Gateway", "Virtual Private Gateway", "VPN", "FortiOS", "PAN-OS", "Cisco ASA", "Juniper", "SonicWall"],
    "aws-direct-connect": ["Direct Connect", "MACsec", "BGP", "Transit Gateway"],
    "aws-client-vpn": ["Client VPN", "OpenVPN"],
    "aws-verified-access": ["Verified Access"],
    "aws-workspaces": ["WorkSpaces", "PCoIP", "DCV", "AppStream", "WORKSPACES_GATEWAYS"],
    "aws-ssm-session-manager": ["Session Manager", "Systems Manager", "SSM Agent"],
    "aws-ec2-instance-connect-endpoint": ["Instance Connect", "OpenSSH", "EC2_INSTANCE_CONNECT"],
    "aws-public-web": ["CloudFront", "AWS WAF", "Shield", "Application Load Balancer", "Elastic Load Balancing", "Cognito", "CLOUDFRONT_ORIGIN_FACING"],
    "aws-iot-core": ["IoT Core", "Device Defender", "MQTT", "IoT Device SDK", "Greengrass"],
    "azure-site-to-site-vpn": ["VPN Gateway", "Site-to-Site", "IPsec", "IKE", "Virtual WAN", "GatewayManager", "VPN", "FortiOS", "PAN-OS", "Cisco ASA", "Juniper", "SonicWall"],
    "azure-expressroute": ["ExpressRoute", "MACsec", "BGP"],
    "azure-p2s-vpn": ["Point-to-Site", "P2S", "Azure VPN Client", "OpenVPN", "SSTP", "IKEv2"],
    "azure-iot-hub": ["IoT Hub", "Device Provisioning", "Defender for IoT", "MQTT", "AzureIoTHub"],
    "azure-entra-private-access": ["Private Access", "Global Secure Access", "Application Proxy", "Entra", "Conditional Access", "AzureActiveDirectory"],
    "azure-virtual-desktop": ["Virtual Desktop", "Windows 365", "Remote Desktop", "RDP", "Windows App", "WindowsVirtualDesktop"],
    "azure-bastion": ["Bastion", "Just-in-time", "Remote Desktop", "OpenSSH", "GatewayManager"],
    "azure-public-web": ["Front Door", "Application Gateway", "Web Application Firewall", "WAF", "DDoS", "App Service", "AzureFrontDoor"],
}

REMOTE_ACCESS_VENDORS = ["VPN", "Fortinet", "FortiOS", "FortiGate", "Palo Alto Networks", "PAN-OS", "GlobalProtect", "Ivanti", "Pulse", "Cisco", "Citrix", "NetScaler",
                         "SonicWall", "Check Point", "Juniper", "F5", "OpenSSH", "OpenVPN", "Remote Desktop", "IPsec", "IKE", "Zyxel", "WatchGuard", "Array Networks"]

SOURCES = [
    {"id": "cisa-kev", "name": "CISA 悪用が確認された脆弱性カタログ (KEV)", "kind": "kev",
     "url": "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json",
     "publisher": "CISA", "trust": "米国 CISA (政府機関)", "cloud": "共通",
     "keywords": REMOTE_ACCESS_VENDORS + ["Microsoft Windows", "Microsoft Azure", "Amazon", "AWS", "Microsoft Entra", "Active Directory"],
     "description": "実際に悪用が確認された脆弱性。VPN 機器・リモート接続ソフト・Windows/クラウド関連を方式に結び付ける。新規の追加は関係が無くても残す"},
    {"id": "nvd", "name": "NVD 脆弱性データベース (検索語ごと)", "kind": "nvd",
     "url": "https://services.nvd.nist.gov/rest/json/cves/2.0",
     "publisher": "NIST", "trust": "米国 NIST (政府機関)", "cloud": "共通", "keywords": [],
     "description": "設定の期間 (既定 30 日) に公開された CVE を、定義の NVD 検索語で検索する"},
    {"id": "msrc-update-guide", "name": "Microsoft セキュリティ更新プログラム ガイド (MSRC)", "kind": "rss",
     "url": "https://api.msrc.microsoft.com/update-guide/rss",
     "publisher": "Microsoft", "trust": "クラウド事業者公式 (MSRC)", "cloud": "Azure",
     "keywords": ["Remote Desktop", "RDP", "VPN", "IKE", "IPsec", "Kerberos", "Entra", "Azure", "Routing and Remote Access", "Netlogon", "Active Directory", "TCP/IP", "Hyper-V", "Windows App", "Defender"],
     "description": "Microsoft 製品の脆弱性と更新。リモート接続・認証・Azure 関連に絞る"},
    {"id": "aws-security-bulletins", "name": "AWS セキュリティ情報 (Security Bulletins)", "kind": "rss",
     "url": "https://aws.amazon.com/security/security-bulletins/rss/feed/",
     "publisher": "AWS", "trust": "クラウド事業者公式", "cloud": "AWS", "keywords": [],
     "description": "AWS が出すセキュリティ情報 (全件)"},
    {"id": "aws-security-blog", "name": "AWS Security Blog", "kind": "rss",
     "url": "https://aws.amazon.com/blogs/security/feed/",
     "publisher": "AWS", "trust": "クラウド事業者公式", "cloud": "AWS", "keywords": [],
     "description": "AWS のセキュリティ ブログ (設定の勧め・新機能の解説)"},
    {"id": "aws-whats-new", "name": "AWS の新着情報 (What's New)", "kind": "rss",
     "url": "https://aws.amazon.com/about-aws/whats-new/recent/feed/",
     "publisher": "AWS", "trust": "クラウド事業者公式", "cloud": "AWS",
     "keywords": ["VPN", "Direct Connect", "Transit Gateway", "WorkSpaces", "Verified Access", "WAF", "CloudFront", "Shield", "Systems Manager", "Session Manager",
                  "Instance Connect", "IoT Core", "IoT Device Defender", "GuardDuty", "CloudTrail", "Security Hub", "VPC", "Network Firewall", "PrivateLink",
                  "IAM Identity Center", "Route 53 Resolver", "Elastic Load Balancing", "Application Load Balancer", "Flow Logs", "AppStream", "Secure Browser"],
     "description": "AWS の新機能・変更。接続方式・セキュリティ・ログに関係する語で絞る"},
    {"id": "azure-updates", "name": "Azure の更新情報 (Azure Updates)", "kind": "rss",
     "url": "https://www.microsoft.com/releasecommunications/api/v2/azure/rss",
     "publisher": "Microsoft", "trust": "クラウド事業者公式", "cloud": "Azure",
     "keywords": ["VPN Gateway", "ExpressRoute", "Virtual WAN", "Bastion", "Front Door", "Application Gateway", "Web Application Firewall", "WAF", "Firewall", "DDoS",
                  "Virtual Desktop", "Windows 365", "IoT Hub", "Private Link", "Private Endpoint", "Network Watcher", "flow log", "Entra", "Defender", "Sentinel",
                  "Monitor", "Log Analytics", "Virtual Network", "NSG", "Network Security", "Global Secure Access", "Retirement"],
     "description": "Azure の新機能・提供終了。接続方式・セキュリティ・ログに関係する語で絞る"},
    {"id": "jpcert-alerts", "name": "JPCERT/CC 注意喚起・お知らせ", "kind": "rss",
     "url": "https://www.jpcert.or.jp/rss/jpcert.rdf",
     "publisher": "JPCERT/CC", "trust": "JPCERT コーディネーションセンター", "cloud": "共通", "keywords": [],
     "description": "国内の注意喚起 (全件)"},
    {"id": "ipa-alerts", "name": "IPA 重要なセキュリティ情報", "kind": "rss",
     "url": "https://www.ipa.go.jp/security/alert-rss.rdf",
     "publisher": "IPA", "trust": "独立行政法人 情報処理推進機構", "cloud": "共通", "keywords": [],
     "description": "国内の緊急対策情報 (全件)"},
    {"id": "aws-ip-ranges", "name": "AWS の IP アドレス範囲 (ip-ranges.json)", "kind": "aws-ip-ranges",
     "url": "https://ip-ranges.amazonaws.com/ip-ranges.json",
     "publisher": "AWS", "trust": "クラウド事業者公式", "cloud": "AWS", "keywords": [],
     "description": "東京・大阪・GLOBAL のサービス別 IP 範囲。SG・FW・プロキシの許可リストの根拠。前回からの増減を出す"},
    {"id": "azure-service-tags", "name": "Azure の IP 範囲とサービス タグ (パブリック クラウド)", "kind": "azure-service-tags",
     "url": "https://www.microsoft.com/en-us/download/details.aspx?id=56519",
     "publisher": "Microsoft", "trust": "クラウド事業者公式", "cloud": "Azure", "keywords": [],
     "description": "週ごとに公開される JSON。東日本・西日本と接続方式に関係するタグの増減を出す"},
]

NVD_KEYWORDS = ["OpenVPN", "IPsec", "IKEv2", "GlobalProtect", "FortiOS", "Ivanti Connect Secure", "Cisco ASA", "NetScaler", "SonicWall",
                "Remote Desktop", "OpenSSH", "Azure VPN", "AWS Client VPN", "MQTT"]


def main():
    patterns, plogs, pctrls, pfacts, notes = [], [], [], [], []
    for g in GROUPS:
        p = ROOT / "research" / "out" / f"{g}.json"
        if not p.exists():
            print(f"missing {p}", file=sys.stderr)
            continue
        d = json.loads(p.read_text(encoding="utf-8"))
        patterns += d.get("patterns", [])
        plogs += d.get("platformLogs", [])
        pctrls += d.get("platformControls", [])
        pfacts += d.get("facts", [])
        notes += [f"[{g}] {n}" for n in d.get("notes", [])]

    order = {k: i for i, k in enumerate(WATCH)}
    patterns.sort(key=lambda x: order.get(x["id"], 999))
    for pt in patterns:
        pt["watchKeywords"] = WATCH.get(pt["id"], [])
    # 共通ログ・共通対策の id はクラウドで衝突しないよう接頭辞をそろえる
    for x in plogs + pctrls:
        pre = x.get("cloud", "").lower() + "-"
        if not x["id"].startswith(pre):
            x["id"] = pre + x["id"]

    definition = {
        "version": 1,
        "title": "クラウド接続セキュリティナビ 定義",
        "capturedAt": "2026-10-24",
        "note": "事前調査 (AWS / Azure 公式ドキュメント) による初版",
        "devices": DEVICES,
        "patterns": patterns,
        "platformLogs": plogs,
        "platformControls": pctrls,
        "facts": pfacts,
        "sources": SOURCES,
        "nvdKeywords": NVD_KEYWORDS,
        "researchNotes": notes,
    }
    OUT.write_text(json.dumps(definition, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    (ROOT / "research" / "notes.txt").write_text("\n".join(notes) + "\n", encoding="utf-8")
    fill_readme(definition)
    nf = sum(len(p.get("facts", [])) for p in patterns) + len(pfacts)
    print(f"patterns={len(patterns)} facts={nf} platformLogs={len(plogs)} platformControls={len(pctrls)} notes={len(notes)} -> {OUT}")


def fill_readme(d):
    """README.md の PATTERNS / SOURCES の印の間を、定義から作った表で置き換える。"""
    readme = ROOT / "README.md"
    text = readme.read_text(encoding="utf-8")
    cats = ["拠点接続", "専用線接続", "リモートアクセス VPN", "ゼロトラスト(ZTNA)", "仮想デスクトップ", "管理者アクセス", "インターネット公開", "IoT"]
    mark = {"可": "○", "条件付き": "△", "不可": "×", "対象外": "－"}
    devs = [x["id"] for x in d["devices"]]
    rows = ["| 区分 | クラウド | 方式 | 対策 | ログ | 手順 | 裏付け | " + " | ".join(x["name"] for x in d["devices"]) + " |",
            "|---|---|---|---|---|---|---|" + "---|" * len(devs)]
    for p in sorted(d["patterns"], key=lambda p: (cats.index(p["category"]) if p["category"] in cats else 99, p["cloud"])):
        sup = {x["device"]: mark.get(x["support"], "?") for x in p["devices"]}
        rows.append(f"| {p['category']} | {p['cloud']} | {p['name']} | {len(p['controls'])} | {len(p['logs'])} | {len(p['buildSteps'])} | {len(p['facts'])} | "
                    + " | ".join(sup.get(i, "?") for i in devs) + " |")
    rows.append("")
    rows.append(f"クラウド共通: ログ {len(d['platformLogs'])} 件・対策 {len(d['platformControls'])} 件 (裏付け {len(d['facts'])} 件)。○ 可・△ 条件付き・× 不可・－ 対象外。")
    src = ["| 情報源 | 発行元 | 信頼の根拠 | 種類 | 絞り込み |", "|---|---|---|---|---|"]
    for x in d["sources"]:
        kw = "全件" if not x["keywords"] else f"{len(x['keywords'])} 語で絞る (新着は残す)"
        src.append(f"| {x['name']} | {x['publisher']} | {x['trust']} | {x['kind']} | {kw} |")
    src.append("")
    src.append("NVD の検索語: " + "、".join(d["nvdKeywords"]))
    def put(t, name, body):
        a, b = f"<!-- {name} -->", f"<!-- /{name} -->"
        if b in t:
            return t[:t.index(a)] + a + "\n" + body + "\n" + t[t.index(b):]
        return t.replace(a, a + "\n" + body + "\n" + b)
    text = put(text, "PATTERNS", "\n".join(rows))
    text = put(text, "SOURCES", "\n".join(src))
    readme.write_text(text, encoding="utf-8")


if __name__ == "__main__":
    main()
