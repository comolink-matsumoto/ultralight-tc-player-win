# UltraLight TC Player for Windows

個人利用向けの軽量タイムコード確認・IN / OUT取得ツールです。

H.264のmp4動画を主対象に、動画を見ながら現在位置の `hh:mm:ss:ff` を確認し、IN / OUTからffmpeg切り出し・H.265再エンコード・GIF生成コマンドをコピーすることを目的にしています。H.265 / HEVC動画も対応環境で確認できます。

タイムコードは `現在位置 / フル尺` の形式で表示します。

```text
TC 00:01:23:12 / 00:10:30:00
```

## 開発環境

- Windows 11
- .NET SDK 10.0.300 以上
- Visual Studio Community 2022 または `dotnet` CLI
- ffmpeg 7.1.1 以上
- H.265再生を追加費用なしで利用する場合: 64bit版 VLC 3.x（オプション）

## H.265 / HEVC再生

- H.264は従来のWPF MediaElementで再生します。
- MP4 / MOV / M4Vではファイル内の動画サンプル記述（`hvc1` / `hev1` 等）を確認し、HEVCの場合だけインストール済みのVLC 3.xのLibVLC APIを初期化します。ffmpeg / ffprobeの起動は不要です。
- `C:\Program Files\VideoLAN\VLC\` にある `libvlc.dll`、`libvlccore.dll`、`plugins\` を使用します。VLC本体は起動せず、ライブラリは同梱・再配布しません。外部NuGetパッケージも追加していません。
- VLCが未導入、または初期化できない場合は従来のWindows再生基盤を試します。Windows側でHEVCが利用できない場合は再生エラーを表示します。H.264再生にVLCは不要です。
- VLCのGPU支援はVLC・GPU・ドライバーの対応状況に依存します。
- UI、IN / OUT、Cut / Encode / GIFコマンドはH.264と共通です。Cutコマンドの `-c copy` はH.265のまま切り出します。

## ビルド

```powershell
dotnet build
```

## 実行

```powershell
dotnet run
```

## 公開用ビルド

Windows 11 x64向けの自己完結型・単一EXEを生成します。.NETランタイムは同梱し、WPFの互換性を優先してトリミングは行いません。

公開版 v0.1.2（2026-12-22）では、H.265再生とH.265専用Encodeコマンドを追加しています。配布ZIPは `UltraLight-TC-Player-v0.1.2-win-x64.zip`、チェックサムは同名の `.sha256` ファイルです。ZIPには単一EXE、アプリのLICENSE、.NETランタイムのライセンス・第三者通知を含めます。VLCやffmpeg、サンプル動画は同梱しません。

```powershell
dotnet publish -c Release
```

出力先:

```text
bin\Release\net10.0-windows\win-x64\publish\
```

公開版はコード署名を行わないため、ダウンロード時や初回起動時にWindows SmartScreenの警告が表示される場合があります。配布元とSHA-256チェックサムを確認したうえで実行してください。

## MVP操作

- `Open`: 動画ファイルを開く
- ドラッグ＆ドロップ: 動画ファイルを開く
- `Space`: 再生 / 一時停止
- タイムラインをクリック: クリックした位置へシーク
- タイムラインのつまみをドラッグ: 任意の位置へシーク
- `Right Arrow`: 目安の1フレーム送り
- `Left Arrow`: 目安の1フレーム戻し
- `I`: 現在位置をINに設定
- `O`: 現在位置をOUTに設定
- `Esc`: 選択中のINまたはOUTをクリア
- `Delete`: IN / OUTを両方クリア
- `Clear In` / `Clear Out` / `Clear All`: IN / OUTをクリア
- `Command`: `Cut` / `Encode` / `GIF` のコマンド生成を切り替え
- `CRF`: Encode時のH.265画質・圧縮設定をテキストボックスで指定。整数 `0` から `51`、初期値は `36`
- `Preset`: Encode時の速度・圧縮効率を指定。初期値は `medium`
- `GIF FPS`: GIF生成時のfpsを整数 `1` から `30` で指定。初期値は `12`
- `Width`: GIF生成時の横サイズを `320 / 480 / 640 / 960 / 1280 / 1920` から選択。初期値は `640`
- `Colors`: GIF生成時の最大色数を整数 `4` から `256` で指定。初期値は `216`
- `Copy`: IN / OUTが揃った時に表示中のffmpegコマンドをコピー

## UI

- 現在位置とフル尺を `hh:mm:ss:ff / hh:mm:ss:ff` 形式で表示します。
- Play / PauseボタンとMute / Mutedボタンは、表示切り替え時もサイズが変わりません。
- タイムコード・FPSとIN / OUT操作を段分けし、狭いウィンドウ幅でも表示が重なりにくい構成にしています。

## ffmpegコマンド

IN / OUTが揃うと、以下の形式でコマンドを生成します。

```powershell
ffmpeg -ss 00:00:10.000 -to 00:00:25.000 -i "C:\Videos\sample.mp4" -c copy "C:\Videos\sample-cut.mp4"
```

出力ファイル名は、再生中のソースファイル名から `source-cut.ext` として生成します。

## H.265 Encodeコマンド

`Encode` は `libx265` によるH.265専用の再エンコードモードです。入力動画のコーデックにかかわらずH.265で出力し、コーデック選択はありません。IN / OUTが揃い、OUTがINより後で、CRFが有効な場合だけコマンドを生成・コピーできます。

- CRF: 整数 `0`〜`51`、初期値 `36`。入力が空欄・非整数・範囲外の場合はCopy不可とし、自動補正はしません。
- Preset: `ultrafast / superfast / veryfast / faster / fast / medium / slow / slower / veryslow`、初期値 `medium`。
- 音声は `-c:a copy` で再エンコードしません。出力は同じフォルダの `source-encoded.mp4` とします。ただしMOV入力では `source-encoded.mov` としてMOVコンテナを維持します。M4V入力はFFmpegのiPod muxerでHEVCを扱えないためMP4出力にします。
- `-n` / `-y` は付与せず、同名ファイルが存在する場合はffmpeg側の確認に任せます。
- アプリはコマンド生成・コピーのみを行い、ffmpegは実行しません。実際の実行には `libx265` 対応のffmpegが必要です。

```powershell
ffmpeg -ss 00:00:10.000 -to 00:00:25.000 -i "C:\Videos\sample.mp4" -c:v libx265 -crf 36 -preset medium -c:a copy "C:\Videos\sample-encoded.mp4"
```

CRFを高くすると一般的に容量が小さくなる一方、画質が低下します。再エンコード後の容量は素材・設定によって変動し、元動画より小さくなることは保証しません。

開発時の検証: `sample.mp4`（H.264）と `sample-h265.mp4`（HEVC）の各0.5秒を、アプリ外のffmpegで `-c:v libx265 -crf 36 -preset medium -c:a copy` 指定で一時フォルダへ出力し、ffprobeで両方ともHEVC・1920×1080であることを確認しました。元動画は変更していません。

## GIF生成コマンド

IN / OUTが揃った時に、通常の切り出しとは別にGIF生成用のffmpegコマンドを生成できます。アプリ内ではGIF生成を実行せず、既存方針どおりコマンドのコピーまで行います。

出力ファイル名は、再生中のソースファイル名に `Colors` の値を付けて `.gif` として生成します。

```text
sample.mp4 -> sample_216.gif
sample.mp4 -> sample_128.gif
```

GIF FPSは整数 `1` から `30` までを指定可能にし、初期値は `12` とします。

GIFの横サイズはプルダウンで指定します。初期値は `640` です。

```text
320 / 480 / 640 / 960 / 1280 / 1920
```

横動画・縦動画のどちらも、横幅を選択値に固定します。高さはアスペクト比を維持して自動計算し、余白や黒帯は追加しません。

GIFの最大色数は `Colors` で指定します。初期値は `216` です。`palettegen=max_colors` と出力ファイル名に反映し、透明色は予約しません。

```powershell
ffmpeg -ss 00:00:10.000 -to 00:00:25.000 -i "C:\Videos\sample.mp4" -filter_complex "[0:v]fps=12,scale=640:-2:flags=lanczos,split[a][b];[a]palettegen=max_colors=216:reserve_transparent=0[p];[b][p]paletteuse" -an -loop 0 "C:\Videos\sample_216.gif"
```

## 既知の制限

- FPSはWindowsのファイルプロパティから取得を試み、取得できない場合は30fpsとして扱います。
- H.265をLibVLCで再生する場合は、取得でき次第LibVLCのFPSを優先します。
- HEVCの識別は一般的なMP4 / MOV / M4Vのサンプル記述に対応します。特殊なコンテナ・暗号化された動画等の識別は保証しません。
- HEVCの再生・シーク・フレーム操作の応答は、動画のGOP構造、解像度、GPU、ドライバー等に依存します。VLCのシークはミリ秒単位であり、厳密なフレーム一致は保証しません。
- VLC 4.xや32bit版VLC、標準以外のインストールパスは現段階の対応対象外です。
- タイムコードはプレイヤー位置とFPSから算出する確認用表示です。
- 29.97 / 59.94 fpsのドロップフレーム表記には未対応です。
- VFR動画では表示やフレーム移動に誤差が出る可能性があります。
- 左右キーのフレーム移動は `1 / fps` 秒ぶんシークする目安操作です。
- `-c copy` の切り出しは高速・無劣化ですが、キーフレーム位置の都合で切り出し位置が表示位置と少しずれる可能性があります。
- GIF生成コマンドは再エンコードを行うため、FPS、横サイズ、最大色数の指定によって画質とファイルサイズが変わります。
- Encodeはソフトウェアエンコーダー `libx265` を使用するため、実行時にCPU負荷が高くなることがあります。出力形式がソースの音声コーデックをサポートしない場合は、外部ffmpegでの音声設定変更が必要です。
- MVPではアプリ内でffmpegは実行せず、コマンドのコピーまで行います。

## ライセンス

Copyright (c) 2026 k8gma2mo10

このプロジェクトは[Apache License 2.0](LICENSE)で公開しています。

H.265再生ではユーザーが個別にインストールした[VideoLAN VLC](https://www.videolan.org/vlc/)のLibVLC 3.xを動的に利用します。VLCおよびそのプラグインは各ライセンスに従います。アプリにはVLCのバイナリを同梱していません。将来同梱配布を行う場合は、別途ライセンス・HEVC関連の権利条件を確認してください。

## H.265検証チェックリスト

- `sample.mp4`（H.264）と `sample-h265.mp4`（HEVC）をそれぞれ開き、映像・音声・FPS・尺を確認する。
- 両動画を交互に開き、再生 / 一時停止、左右キー、シーク、音量、ミュート、IN / OUT、Cut / GIFコマンド生成とCopyを確認する。
- EncodeでCRF初期値36、Preset初期値medium、H.265固定、`source-encoded.mp4`（MOV入力は `.mov`）出力、CRF変更時の再生成と不正入力時のCopy無効化を確認する。
- H.265再生中のドラッグ＆ドロップ、ウィンドウサイズ変更、終了後のファイル解放を確認する。
- タスクマネージャーでCPU、メモリ、GPUのVideo Decodeを確認する。4K / 10bit / 60fps、長尺動画のレスポンスも追加検証する。
- VLC未導入の環境でH.264再生が継続でき、H.265はWindows側で再生できない場合にエラーを表示することを確認する。

開発環境でのサンプル検証（2026-12-22、VLC 3.0.24 x64）:

- 両動画の29.97fps・尺の取得と再生位置の進行を確認。H.264 → H.265 → H.264 → H.265の順に切り替え可能でした。
- 一時停止、2秒付近での目安の1フレーム送り / 戻し（2.000 → 2.033 → 2.000秒）、IN / OUTとCut / GIFコマンド生成、Clear Allをプログラムによる操作で確認しました。
- H.265再生時にIntel GPUのD3D11VAハードウェアデコードをログで確認しました。検証環境ではタスクバー用サムネイルの取得に関するVLCのアクセス拒否ログも出ましたが、再生位置の進行・操作の検証は完了しました。
- 実際の映像・音声の目視/聴取、キー入力、ドラッグ＆ドロップ、Copy、シークバーのマウス操作、VLC未導入環境、CPU/メモリ負荷の比較は別途手動確認が必要です。
