# サードパーティー製プログラム

YamaPlaylistGuard は、次の外部プログラムと連携します。**どちらもこのパッケージには同梱していません。** YamaPlaylistGuard の [MIT License](LICENSE) は、これらのプログラムには適用されません。それぞれの利用条件に従ってください。

記載内容は 2026-12-22 に確認したものです。最新の条件は各配布元で確認してください。

## YamaPlayer

- 著作権者：やま@kwxxw
- 配布元：<https://booth.pm/ja/items/4768863>、<https://github.com/koorimizuw/YamaPlayer>
- 用途：編集対象の動画プレイヤー（`net.kwxxw.yama-stream` 1.5.22）。利用者が別途導入します。
- 利用条件：配布元の「利用規約」（以下は BOOTH の商品ページからの引用）

> 許可：
>
> - 改変
> - ワールドの一部としてVRChatでの公開
> - 有償・無償問わず販売ワールドアセットへの取り組み
>
> 禁止：
>
> - 自作発言
> - apiを本アセット以外の場所での利用
>
> クレジット記載は任意です、ただし販売ワールドアセットへ取り組む場合クレジット記載は必須です。
>
> 本アセットの著作権はやま@kwxxwに帰属します。

## yt-dlp

- 配布元：<https://github.com/yt-dlp/yt-dlp>
- 用途：YouTube プレイリストの読み込み。利用者の確認後、公式の最新リリースから OS の一時フォルダへ実行ファイル（`yt-dlp.exe`、`yt-dlp_macos`、`yt-dlp_linux`）をダウンロードし、別プロセスとして実行します。
- ライセンス：yt-dlp 自体は [Unlicense](https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE)。PyInstaller でまとめられた実行ファイルは、全体として [GPLv3+](https://www.gnu.org/licenses/gpl-3.0.html)（以下は yt-dlp の README からの引用）

> While yt-dlp is licensed under the Unlicense, many of the release files contain code from other projects with different licenses.
>
> Most notably, the PyInstaller-bundled executables include GPLv3+ licensed code, and as such the combined work is licensed under GPLv3+.

実行ファイルに含まれる各プログラムのライセンスは、yt-dlp の [THIRD_PARTY_LICENSES.txt](https://github.com/yt-dlp/yt-dlp/blob/master/THIRD_PARTY_LICENSES.txt) を参照してください。
