# Quake Test Drill Peer from P2PQuake

正式名はQuake Test Drill Peer from P2PQuake、略称はQTDPです。P2P地震情報Windows版（epsp-peer-cs）の非公式派生で、訓練・検証専用です。接続先をローカルの模擬接続先に替えています。

> [!WARNING]
> 表示される情報は実際の地震・津波・緊急地震速報ではありません。実P2Pネットワーク・実サーバーへは接続しません。

画面にはウォーターマーク「実際の情報ではありません」が常時付きます。設定でも消せません。疑似情報にも訓練表記を付けてください。付け方は通信仕様に書いています。

設定画面の接続にある「電文内の訓練表記を無視する」（既定は無効）を有効にすると、【訓練】などの表記を外して実際と同じ表示にします。この設定でもウォーターマークは消えません。

### 位置づけと見解

QTDPは既存のP2P地震情報（epsp-peer-cs）を訓練・検証用に派生させたソフトです。実際の地震情報の配信の事情には関与しません。表示されるデータはシミュレーションで、本物の地震・津波・緊急地震速報ではありません。

実サービスへ接続せず、実データから予報や警報を生成することもありません。そのため、気象業務法や各サービスの規約に抵触しない前提で作っています。画面のウォーターマーク「実際の情報ではありません」は、設定でも消せません。

この見解は法解釈の保証ではありません。利用する環境や使い方によっては、別の判断が必要になる場合があります。

## 概要

模擬接続で受け取った地震情報、津波予報、緊急地震速報、地震感知情報を表示します。接続状態、ピア数、ピア分布、「揺れた！」ボタンも模擬接続前提で動きます。その送信先は模擬接続先だけです。本体の自動更新とクラッシュ送信（Sentry）、ポート開放・UPnPは無効です。

## 通信仕様

接続先は設定画面の接続にある模擬接続先で、既定は `127.0.0.1:8765` です。設定で変更できます。ホストはループバック／プライベートアドレスのみ有効で、それ以外を指定すると `127.0.0.1` に寄せます。

形式はP2P地震情報JSON API v2に合わせます。QTDPが使う経路は次のとおりです。

| 用途 | 経路 | 内容 |
| --- | --- | --- |
| 履歴 | `GET /p2pquake/v2/history?limit=100&offset=0&codes=551&codes=552&codes=556&codes=9611` | 情報の配列を新しい順に返します |
| 配信 | `WS /p2pquake/v2/ws` | 情報が発生するたびにJSONを1件ずつ送ります。切断時は3秒おきに再接続します |
| ピア状態 | `GET /p2pquake/v2/peers` | 接続総数・自ピア接続数・地域別ピア数を返します。10秒おきに取得し、接続状態・ピア数・ピア分布の表示に使います |
| 「揺れた！」送信 | `POST /p2pquake/v2/userquake` | `{"areaCode": 425}` の形で、設定した発信地域のコードをJSONで送ります |

情報コードは次のとおりです。履歴の `codes` には `554` を含めません。`554` は配信だけで受け取ります。

- `551` 地震情報
- `552` 津波予報
- `554` 緊急地震速報の発表検出
- `556` 緊急地震速報
- `9611` 地震感知情報

訓練表記は次のとおり付けてください。

- 全メッセージに `training: true` を付けます。
- 地震情報のコメントには「【訓練】」を入れます。
- QTDPは `training` の有無で受信を判定しません。`training: true` のない電文も情報コードに応じてそのまま表示します。実際の情報と取り違えないため、配信側で表記を外さないでください。

ピア状態と地震感知情報の形式を含め、模擬配信を用意する場合の詳しい仕様は[模擬接続の飛ばし方](docs/mock-connection.md)を見てください。

## 関連するソフト

- [Yuresou](https://github.com/aoiro-labo/Yuresou)は疑似電文を作って模擬配信するシナリオ作成ソフトです。QTDPの模擬接続先として使えます。
- [Quake Test Drill Viewer from KEVi（QTDV）](https://github.com/aoiro-labo/QuakeTestDrillViewer)はKyoshinEewViewer for ingenをもとにした訓練・検証専用の派生です。

## ビルドと発行

Windows上で.NET 6.0 SDKを使います。画面は `WpfClient/WpfClient.csproj`（`net6.0-windows10.0.18362.0`）で、全体は `Client.sln` です。

```powershell
dotnet build .\Client.sln
dotnet test .\Client.sln
```

配布用に発行するコマンドは次のとおりです。

```powershell
dotnet publish .\WpfClient\WpfClient.csproj /p:Configuration=Release /p:PublishProfile=FolderProfile
```

発行先は `WpfClient\bin\Release\net6.0-windows10.0.18362.0\publish\` です。発行設定はwin-x64、単一ファイル、フレームワーク依存です。

## ライセンス

派生元は[P2P地震情報（epsp-peer-cs）](https://github.com/p2pquake/epsp-peer-cs)です。MITライセンスで、著作権表示とライセンス文は `LICENSE` に保持しています。
