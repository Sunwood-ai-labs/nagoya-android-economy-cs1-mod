# 比較実験一式（アンドロイドの台数・学歴・勤務帯・受け取り時間）

名古屋駅周辺の街で行った90日の比較実験の、コード・条件・手順・実行記録です。

## 入っているもの

| 場所 | 内容 |
|---|---|
| `android-mod/` | 実験に使ったアンドロイドMODのソース（学歴・夜勤・勤務時間・受け取り時間の切り替え） |
| `bridge/` | 実験用の Agent Bridge のソース（開始残高、ロボット追加、90日の計測） |
| `run_experiment.py` | 条件を指定して1ケースを実行するスクリプト |
| `SKILL.md` | AIエージェントに会話で実行させるためのスキル |
| `verification/` | 公開版コードでの再実行の記録（2026-12-05、1ケース） |
| `studies/` | 実験ごとの条件（PROTOCOL）、報告（REPORT）、集計値、分析スクリプト |
| `run-logs.zip` | 実行中の生ログ（JSON Lines） |

## 必要なもの

- Windows、Cities: Skylines（初代、Steam版）、CitiesHarmony、[DualRoadAccess](https://github.com/Sunwood-ai-labs/cs1-dual-road-access)（住民と車の経路に影響します）
- .NET Framework 3.5 の C# コンパイラ、Python 3.10 以上
- 開始セーブと地図データ（[experiment-data ブランチ](https://github.com/Sunwood-ai-labs/nagoya-android-economy-cs1-mod/tree/experiment-data)）

## 開始データを受け取る

[experiment-data ブランチ](https://github.com/Sunwood-ai-labs/nagoya-android-economy-cs1-mod/tree/experiment-data) にあります。**利用条件はコードのMITとは別で、開始セーブは無料かつ非営利の利用に限ります。** 先に `ATTRIBUTION.txt` を読んでください。

```powershell
git clone --depth 1 --branch experiment-data https://github.com/Sunwood-ai-labs/nagoya-android-economy-cs1-mod C:\cs1data
Expand-Archive C:\cs1data\nagoya-data.zip -DestinationPath C:\cs1data
Copy-Item C:\cs1data\*.crp "$env:LOCALAPPDATA\Colossal Order\Cities_Skylines\Saves\"
```

パスが長いと読み込みに失敗するため、短い場所に展開してください。

配布していないもの: 都市計画決定GISの元データと、そこから作った区画の格子ファイル。開始セーブには、そのデータを元に作ったゲーム内の区画が含まれます。

## ゲームなしで確かめる：報告の数値を再生成する

```powershell
Expand-Archive run-logs.zip -DestinationPath . -Force
cd studies/2026-11-30-android-receiving-window
python analyze.py   # REPORT.md と RESULT.json を作り直す
```

`2026-11-29-android-dose-response` は、先に `RESULT.json` を退避してから実行します。

## ゲームで実行する

```powershell
$managed = '<SteamLibrary>\steamapps\common\Cities_Skylines\Cities_Data\Managed'
$harmony = '<CitiesHarmony.Harmony.dll のパス>'
.\android-mod\build.ps1 -ManagedDirectory $managed -HarmonyAssembly $harmony -OutputDirectory .build\android
.\bridge\build.ps1 -ManagedDirectory $managed -HarmonyAssembly $harmony -OutputDirectory .build\bridge

python run_experiment.py --robots 1000 --education high --label higher `
  --game '<Cities.exe>' --data-root C:\cs1data\data --android-assets C:\cs1data\data\android --build .build
```

初回は、ビルドした2つのDLLを `%LOCALAPPDATA%\Colossal Order\Cities_Skylines\Addons\Mods\NagoyaAndroidDemo` と `...\Mods\SkylinesAgentBridge` に置き、ゲームのコンテンツマネージャーで CitiesHarmony、DualRoadAccess と合わせて有効にしてから、ゲームを閉じて実行します。実行中は2つのMODのDLLを差し替え、終了時に元へ戻します。結果は `runs/<label>.json` に保存されます。

## 注意

- `studies/` のスクリプトと記録は、当時の実行環境のまま残しています。`<NAGOYA_DATA_ROOT>` などは公開時に置き換えたパスです。置き換えのあるファイルは、当時のハッシュと一致しません。
- ロボットの追加先は、開始セーブの建物IDに基づきます。別の都市では作り直しが必要です。
- 各条件の実行回数は1〜2回です。結果はゲーム内の計算で、現実の名古屋の予測ではありません。
