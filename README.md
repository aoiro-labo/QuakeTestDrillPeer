# Quake Test Drill Peer from P2PQuake

> [!WARNING]
> 本リポジトリはP2P地震情報 Windows版（epsp-peer-cs）をもとにした非公式の訓練・検証用派生です。訓練専用で、ローカルの模擬接続で疑似情報（訓練標記付き）を受信します。実P2Pネットワーク・実サーバーへは接続しません。

略称は QTDP です。表示される情報はすべて訓練用で、実際の地震・津波・
緊急地震速報ではありません。画面には消せない訓練表示
（ウォーターマーク）が付きます。

## 概要

P2P地震情報の見た目と操作感のまま、接続先だけを模擬接続先に替えた
訓練専用版です。接続済み標記、ピア数、ピア分布、「揺れた！」ボタン、
地震感知情報の表示は模擬接続前提で動きます。「揺れた！」は模擬接続先へ
だけ送り、実ネットワークへは出しません。

- 受信先は設定「接続」の模擬接続先（既定 `127.0.0.1:8765`）です。
  ホストはループバック／プライベートアドレスのみ有効です。
- 形式はP2P地震情報JSON API v2（コード551・552・554・556・9611）に
  合わせ、全メッセージに `training: true` が付きます。
- 自動更新、クラッシュ送信（Sentry）、ポート開放・UPnPは無効です。

## 通信仕様

模擬接続先が用意する経路は次のとおりです。詳細は[模擬接続の飛ばし方](docs/mock-connection.md)にあります。

- 地震情報・津波情報・緊急地震速報・地震感知情報（JSON API v2 形式、履歴とWebSocket）
- ピア状態（接続総数・地域別ピア数）
- 「揺れた！」の受付（模擬接続先へだけ送信）

## 関連ソフト・資料

- [Yuresou](https://github.com/aoiro-labo/Yuresou)
  疑似電文を作って模擬配信するシナリオ作成ソフトです。QTDPの模擬接続先として使えます。
- [Quake Test Drill Viewer from KEVi（QTDV）](https://github.com/aoiro-labo/QuakeTestDrillViewer)
  KyoshinEewViewer for ingen をもとにした訓練・検証専用の派生です。
- [模擬接続の飛ばし方](https://github.com/aoiro-labo/QuakeTestDrillPeer/blob/training-peer/docs/mock-connection.md)
  Yuresouを使わずに模擬配信を用意する場合の接続先・形式・訓練標記と、電文リファレンスへのリンク集です。

## ビルド

.NET 6 SDK が必要です（WPFクライアントのターゲットは `net6.0-windows10.0.18362.0`）。

```powershell
git clone https://github.com/aoiro-labo/QuakeTestDrillPeer.git
cd QuakeTestDrillPeer
git checkout training-peer
dotnet build WpfClient/WpfClient.csproj -c Release
```

生成される実行ファイルは `QTDP.exe` です。

## ライセンス

派生元は [P2P地震情報（epsp-peer-cs）](https://github.com/p2pquake/epsp-peer-cs)
です。MITライセンスで、著作権表示とライセンス文は `LICENSE` に保持しています。
