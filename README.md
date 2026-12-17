# YamaPlaylistGuard

VRChat向け動画プレイヤー YamaPlayer のプレイリストに、**一度入れた曲を重複して追加しない**ためのUnityエディタ拡張です。

- 対象：YamaPlayer **1.5.22**（`net.kwxxw.yama-stream`）、Unity 2022.3
- YamaPlayer本体のファイルは変更しません。シーン上のプレイリスト（`PlayList` コンポーネント）に曲を追加します。

> 2.0系（2.0.0-beta.x）はプレイリストの内部構造とJSON形式が異なるため、対象外です。

## ALCOM で導入

1. ALCOM の「リポジトリ」から次の URL を追加します。

   ```text
   https://raw.githubusercontent.com/rieep3030/YamaPlayer-PlaylistGuard/vpm/index.json
   ```

2. YamaPlayer 1.5.22 を導入済みのプロジェクトでパッケージ管理を開きます。
3. `YamaPlaylistGuard` を検索して追加し、変更を適用します。

## Git URL で導入

Unityの Package Manager →「+」→「Add package from git URL...」に、このリポジトリのURLを入力します。

```
https://github.com/rieep3030/YamaPlayer-PlaylistGuard.git
```

または、cloneしたフォルダをUnityプロジェクトの `Packages/` の下に置きます。

## 使い方

メニュー **Tools > YamaPlaylistGuard** でウィンドウを開きます。

1. **追加先**で、YamaPlayer・プレイリスト・プレイヤー種別（既定は AVProVideoPlayer）を選びます。シーンにYamaPlayerが1つだけなら自動で選ばれます。「プレイリスト」の末尾にある「＋ 新規作成…」を選び、名前を入力して「作成」を押すと、空のリストが末尾に追加され、自動で選択されます。作成は Undo で取り消せます。作成後はシーンを保存してください。
2. **1件ずつ追加**：URLを入力します。YouTubeのURLを貼り付けると、右側にサムネイル、URLの下にタイトルが自動で表示されます。タイトルは編集できます。URLを変更するとプレビューとタイトルがリセットされます。重複している場合は、その場で警告が出ます。
3. **一括追加**：リスト右下の「＋」で入力欄を増やし、各行に動画URLを入力します。YouTube のタイトルと右側のサムネイルを確認し、必要ならタイトルを編集して「一括追加」を押します。左のハンドルをドラッグして順序を変更できます。行を選んで右下の「−」を押すと、その行を削除します。最後の1行は入力欄が空になります。URLが空の行は無視します。
4. 重複した曲は追加せずに飛ばし、「前回の結果」に理由と一緒に一覧で表示します。

使い始める前からプレイリストに入っている曲は、「既存の曲を履歴に取り込む」で履歴に入れられます。

## 重複の判定

**選択中のプレイリストだけ**を対象に、重複判定と履歴の取り込みを行います。別のプレイリストにある動画は追加できます。

| 判定 | 内容 |
|---|---|
| 履歴にある | このツールで追加した曲、または取り込んだ曲。プレイリストから消した後も追加しません |
| プレイリストに入っている | 追加先にすでにある曲を除外します |
| 今回の入力内で重複 | 一括入力の中で同じ曲が2回以上出てきたとき、2回目以降を飛ばします |

**同じ曲の判定方法**

- YouTubeは**動画ID**で比較します。`youtu.be/ID`、`watch?v=ID&t=10s`、`shorts/ID`、`embed/ID`、`live/ID`、`music.youtube.com` などは同じ曲として扱います。
- YouTube以外のURLは、前後の空白を除いた**完全一致**で比較します。

## 履歴ファイル

`ProjectSettings/YamaPlaylistGuardHistory.json`（UTF-8、BOMなし）

- v0.2.0 からはプレイリストの Unity オブジェクト ID ごとに記録します。シーンを保存してから使ってください。未保存シーンでは一時 ID を使います。YamaPlayer 本体でプレイリストが再作成されると ID が変わるため、必要に応じて既存の曲を取り込んでください。
- v0.1.0 の履歴は、選択した YamaPlayer 内でプレイリスト名が一意の場合のみ名前で照合します。旧履歴にはシーンやプレイヤーの識別情報がないため、別のシーンやプレイヤーにある同名のリストも一致します。
- ウィンドウの「再読み込み」で読み直せます。
- 曲を再び追加できるようにするには、このファイルから該当する要素を手作業で消してから「再読み込み」を押します。
- ファイルが壊れていて読めない場合は、上書きせずに追加を止めます。

## 注意

- **YamaPlayer本体の「Playlist Editor」を未保存のまま開いていると**、そちらで保存したときに、このツールで追加した曲が上書きされます。本体のPlaylist Editorは、保存時にプレイリストをすべて作り直すためです（YamaPlayer 1.5.22 `Editor/Playlist/PlaylistEditor.cs:319`）。
- 追加はUndo（Ctrl+Z）で取り消せますが、**履歴の記録は残ります**。シーンを保存せずに閉じた場合も、履歴は残ります。
- タイトルの取得には、YouTubeのoEmbed（`https://www.youtube.com/oembed`）を使います。サムネイルは動画IDを使って `i.ytimg.com` から取得します。非公開・削除済み・埋め込み不可の動画は取得に失敗します。その場合は、タイトルを空欄にしたまま追加します。

## 構成

```
Editor/
  Core/                       Unityに依存しない判定ロジック
    UrlKey.cs                   URL → 重複判定キー
    TrackDraft.cs               動画ごとの入力とタイトル取得の管理
    AddPlanner.cs               追加する／飛ばすの判定
    History.cs                  履歴データ
  HistoryFile.cs              履歴ファイルの読み書き
  PlaylistAccess.cs           YamaPlayer 1.5.22 のプレイリスト読み書き
  YouTubeTitleFetcher.cs      タイトル取得（oEmbed）
  YamaPlaylistGuardWindow.cs  エディタウィンドウ
Tests~/CoreTests/             Editor/Core のテスト（Unityは読み込みません）
```
