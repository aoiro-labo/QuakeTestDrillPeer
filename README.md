# Quake Test Drill Peer from P2PQuake

## 注意

> [!WARNING]
> 本リポジトリは訓練・検証専用です。表示される情報は実際の地震・津波・緊急地震速報ではありません。実P2Pネットワーク・実サーバーへは接続しません。

画面には消せない訓練表示（ウォーターマーク）が付きます。疑似情報にも訓練標記を付けてください。

設定「接続」の「電文内の訓練表記を無視する」を有効にすると、【訓練】などの表記を外して実際と同じ表示にします。既定は無効です。

### 位置づけと見解

QTDPは既存のP2P地震情報（epsp-peer-cs）を訓練・検証用に派生させたソフトです。実際の地震情報の配信の事情には関与しません。表示されるデータはシミュレーションで、本物の地震・津波・緊急地震速報ではありません。

実サービスへ接続せず、実データから予報や警報を生成することもありません。そのため、気象業務法や各サービスの規約に抵触しない前提で作っています。画面のウォーターマーク「実際の情報ではありません」は、設定でも消せません。

この見解は法解釈の保証ではありません。利用する環境や使い方によっては、別の判断が必要になる場合があります。

## 概要

正式名は Quake Test Drill Peer from P2PQuake、略称は QTDP です。P2P地震情報 Windows版（epsp-peer-cs）の非公式派生で、接続先をローカルの模擬接続先に替えています。

模擬接続で受け取った地震情報、津波予報、緊急地震速報、地震感知情報を表示します。接続済み標記、ピア数、ピア分布、「揺れた！」ボタンも模擬接続前提で動きます。「揺れた！」の送信先は模擬接続先だけです。自動更新、クラッシュ送信（Sentry）、ポート開放・UPnPは無効です。

## 通信仕様

接続先は設定「接続」の模擬接続先で、既定は `127.0.0.1:8765` です。設定で変更できます。ホストはループバック／プライベートアドレスのみ有効です。

形式はP2P地震情報JSON API v2に合わせます。履歴は `GET /p2pquake/v2/history`、配信はWebSocketの `WS /p2pquake/v2/ws` で受け取ります。ピア状態と「揺れた！」の経路を含め、詳しくは[模擬接続の飛ばし方](docs/mock-connection.md)を見てください。

情報コードは次のとおりです。

- `551` 地震情報
- `552` 津波予報
- `554` 緊急地震速報の発表検出
- `556` 緊急地震速報
- `9611` 地震感知情報

全メッセージに `training: true` を付けてください。地震情報のコメントには「」を入れてください。

## 関連ツール

- [Yuresou](https://github.com/aoiro-labo/Yuresou) は疑似電文を作って模擬配信するシナリオ作成ソフトです。QTDPの模擬接続先として使えます。
- [Quake Test Drill Viewer from KEVi（QTDV）](https://github.com/aoiro-labo/QuakeTestDrillViewer) は KyoshinEewViewer for ingen をもとにした訓練・検証専用の派生です。
- [模擬接続の飛ばし方](https://github.com/aoiro-labo/QuakeTestDrillPeer/blob/training-peer/docs/mock-connection.md) には Yuresouを使わずに模擬配信を用意する場合の接続先、形式、訓練標記をまとめています。

## ビルド

Windows上で、.NET 6.0 SDKを使ってビルドします。画面のプロジェクトは `WpfClient/WpfClient.csproj` で、ターゲットは `net6.0-windows10.0.18362.0` です。ソリューションは `Client.sln` です。

```powershell
dotnet build.\Client.sln
dotnet test.\Client.sln
```

配布用に発行する場合は、次のコマンドを使います。

```powershell
dotnet publish.\WpfClient\WpfClient.csproj /p:Configuration=Release /p:PublishProfile=FolderProfile
```

発行先は `WpfClient\bin\Release\net6.0-windows10.0.18362.0\publish\` です。発行設定は win-x64、単一ファイル、フレームワーク依存です。

## ライセンス

派生元は [P2P地震情報（epsp-peer-cs）](https://github.com/p2pquake/epsp-peer-cs) です。MITライセンスで、著作権表示とライセンス文は `LICENSE` に保持しています。
