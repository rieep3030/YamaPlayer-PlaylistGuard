using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using YamaPlaylistGuard.Core;

namespace YamaPlaylistGuard
{
    /// <summary>
    /// yt-dlp で YouTube プレイリストの動画一覧を取得する。
    /// 実行ファイルは YamaPlayer 1.5.22 と同じ場所（OS の一時フォルダ、Editor/Playlist/YtdlpResolver.cs:17-32 と同じファイル名）を共有する。
    /// 使う前に、最新リリースの SHA2-256SUMS とハッシュを照合し、一致しなければ確認のうえ最新版をダウンロードして照合する。
    /// 認証情報（Cookie など）は渡さないため、公開・限定公開のプレイリストだけが対象。
    /// </summary>
    public static class YtDlpRunner
    {
#if UNITY_EDITOR_WIN
        const string FileName = "yt-dlp.exe";
#elif UNITY_EDITOR_OSX
        const string FileName = "yt-dlp_macos";
#else
        const string FileName = "yt-dlp_linux";
#endif
        const string ReleaseBase = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
        const string SumsFile = "SHA2-256SUMS";
        const int DownloadTimeoutSeconds = 120;
        const double RunTimeoutSeconds = 120;
        const string ProgressTitle = "YamaPlaylistGuard";

        public static string ExecutablePath => Path.Combine(Path.GetTempPath(), FileName);

#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
        [DllImport("libc", EntryPoint = "chmod", SetLastError = true)]
        static extern int Chmod(string path, uint mode);
#endif

        [Serializable]
        class EntryJson
        {
            public string id;
            public string title;
            public float duration;
            public string playlist_title;
        }

        public class Result
        {
            public List<PlaylistEntry> Entries = new List<PlaylistEntry>();
            public string PlaylistTitle = "";
            /// <summary>失敗・キャンセル時の説明。成功時は null。</summary>
            public string Error;
            /// <summary>動画は取得できたが、一部しか取得できていない可能性があるときの説明。問題がなければ null。</summary>
            public string Warning;
        }

        /// <summary>playlistUrl は YouTubePlaylist.TryNormalize で作った URL を渡すこと。</summary>
        public static async Task<Result> FetchPlaylistAsync(string playlistUrl)
        {
            try
            {
                string error = await EnsureExecutableAsync();
                if (error != null) return new Result { Error = error };
                return await RunAsync(playlistUrl);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ------------------------------------------------------ 実行ファイルの準備と検証

        static async Task<string> EnsureExecutableAsync()
        {
            EditorUtility.DisplayProgressBar(ProgressTitle, "yt-dlp のハッシュ一覧を確認中…", 0.1f);
            var sums = await DownloadAsync(ReleaseBase + SumsFile, null);
            if (sums.Error != null) return "yt-dlp のハッシュ一覧（" + SumsFile + "）を取得できませんでした。\n" + sums.Error;
            string expected = YouTubePlaylist.FindSha256(sums.Text, FileName);
            if (expected == null) return "yt-dlp のハッシュ一覧に " + FileName + " がありません。";

            string path = ExecutablePath;
            bool exists = File.Exists(path);
            if (exists && Sha256Of(path) == expected) return null;

            string message = (exists
                    ? "一時フォルダの yt-dlp が最新版のハッシュと一致しません（古い版か、内容が異なります）。最新版をダウンロードして置き換えますか？\nYamaPlayer 本体の取り込み機能も同じファイルを使います。"
                    : "YouTube のプレイリストを読み込むには yt-dlp が必要です。最新版をダウンロードしますか？") +
                "\n\n取得元: " + ReleaseBase + FileName +
                "\n保存先: " + path +
                "\nダウンロード後に " + SumsFile + " のハッシュと照合し、一致しなければ削除します。";
            if (!EditorUtility.DisplayDialog("yt-dlp のダウンロード", message, "ダウンロード", "キャンセル"))
                return "yt-dlp のダウンロードをキャンセルしました。";

            string temp = path + ".download";
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
                var download = await DownloadAsync(ReleaseBase + FileName, temp);
                if (download.Error != null) return "yt-dlp をダウンロードできませんでした。\n" + download.Error;
                if (Sha256Of(temp) != expected)
                {
                    File.Delete(temp);
                    return "ダウンロードした yt-dlp のハッシュが " + SumsFile + " と一致しないため、削除しました。新しい版の公開と重なった可能性があります。時間をおいてもう一度試してください。";
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { /* 削除できなくても次回上書きする */ }
                return "yt-dlp を保存できませんでした（実行中の場合は終了してから試してください）。\n" + ex.Message;
            }
#if UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
            if (Chmod(path, 0x1ED) != 0) // 0755
                return "yt-dlp に実行権限を付けられませんでした: " + path;
#endif
            return null;
        }

        static string Sha256Of(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        class DownloadResult
        {
            public string Text;
            public string Error;
        }

        // savePath が null なら本文を文字列で返し、指定があればファイルに保存する。進捗バーのキャンセルで中止できる。
        static async Task<DownloadResult> DownloadAsync(string url, string savePath)
        {
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = DownloadTimeoutSeconds;
                if (savePath != null) req.downloadHandler = new DownloadHandlerFile(savePath) { removeFileOnAbort = true };
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    if (EditorUtility.DisplayCancelableProgressBar(ProgressTitle, "ダウンロード中: " + url, req.downloadProgress))
                    {
                        req.Abort();
                        return new DownloadResult { Error = "キャンセルしました。" };
                    }
                    await Task.Delay(100);
                }
                if (req.result != UnityWebRequest.Result.Success)
                    return new DownloadResult { Error = req.responseCode + " " + req.error };
                return new DownloadResult { Text = savePath == null ? req.downloadHandler.text : null };
            }
        }

        // ------------------------------------------------------ 実行

        static async Task<Result> RunAsync(string playlistUrl)
        {
            // --ignore-config: 利用者の設定ファイルや一時フォルダに置かれた yt-dlp.conf の影響を受けないようにする。
            // --no-plugin-dirs: 一時フォルダなどに置かれた yt-dlp-plugins のコードを読み込まないようにする。
            var info = new ProcessStartInfo(ExecutablePath,
                "--ignore-config --no-plugin-dirs --flat-playlist -j --no-warnings --extractor-args \"youtube:lang=ja\" \"" + playlistUrl + "\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath(),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using (Process process = Process.Start(info))
            {
                if (process == null) return new Result { Error = "yt-dlp を起動できませんでした。" };
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                double started = EditorApplication.timeSinceStartup;
                while (!process.HasExited)
                {
                    bool cancel = EditorUtility.DisplayCancelableProgressBar(ProgressTitle, "YouTube のプレイリストを読み込み中…", 0.5f);
                    bool timeout = EditorApplication.timeSinceStartup - started > RunTimeoutSeconds;
                    if (cancel || timeout)
                    {
                        try { process.Kill(); } catch (Exception) { /* すでに終了している */ }
                        return new Result { Error = cancel ? "読み込みをキャンセルしました。" : "yt-dlp が " + RunTimeoutSeconds + " 秒以内に終わらなかったため中止しました。" };
                    }
                    await Task.Delay(200);
                }

                string output = await stdout;
                string errors = await stderr;
                var result = new Result();
                int unparsed = 0;
                foreach (string raw in output.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (!line.StartsWith("{")) { unparsed++; continue; }
                    EntryJson json;
                    try { json = JsonUtility.FromJson<EntryJson>(line); }
                    catch (Exception) { unparsed++; continue; }
                    if (json == null) { unparsed++; continue; }
                    if (result.PlaylistTitle.Length == 0 && !string.IsNullOrEmpty(json.playlist_title)) result.PlaylistTitle = json.playlist_title;
                    result.Entries.Add(new PlaylistEntry { Id = json.id, Title = json.title, Duration = json.duration });
                }
                if (result.Entries.Count == 0)
                {
                    result.Error = "動画を取得できませんでした（終了コード " + process.ExitCode + "）。非公開のプレイリストは読み込めません。\n" + LastLines(errors, 5);
                }
                else
                {
                    string incomplete = YouTubePlaylist.DescribeIncomplete(process.ExitCode, unparsed);
                    if (incomplete != null) result.Warning = incomplete + "\n" + LastLines(errors, 5);
                }
                return result;
            }
        }

        static string LastLines(string text, int count)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string[] lines = text.Replace("\r", "").TrimEnd('\n').Split('\n');
            int start = Math.Max(0, lines.Length - count);
            return string.Join("\n", lines, start, lines.Length - start);
        }
    }
}
