using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace YamaPlaylistGuard.Core
{
    /// <summary>yt-dlp が返したプレイリストの 1 動画分（必要な項目だけ）。</summary>
    public class PlaylistEntry
    {
        public string Id;
        public string Title;
        /// <summary>再生時間（秒）。取れない場合は 0。</summary>
        public double Duration;
    }

    public class ImportedTrack
    {
        public string Url;
        public string Title;
    }

    public class PlaylistSelection
    {
        /// <summary>一括追加の行に読み込む曲（プレイリストの順）。</summary>
        public List<ImportedTrack> Tracks = new List<ImportedTrack>();
        /// <summary>除外した動画（再生時間が取れない、ID が不正）。表示用の URL または説明。</summary>
        public List<string> Excluded = new List<string>();
    }

    /// <summary>YouTube プレイリストの取り込みで使う、Unity に依存しない処理。</summary>
    public static class YouTubePlaylist
    {
        // プレイリスト ID に使われる文字だけを受け付ける（外部プロセスの引数に余計な文字を渡さないため）。
        static readonly Regex PlaylistIdPattern = new Regex(@"^[A-Za-z0-9_-]{2,64}\z", RegexOptions.Compiled);
        static readonly Regex Sha256Pattern = new Regex(@"^[0-9A-Fa-f]{64}\z", RegexOptions.Compiled);

        const string PlaylistUrlPrefix = "https://www.youtube.com/playlist?list=";
        const string VideoUrlPrefix = "https://www.youtube.com/watch?v=";

        /// <summary>
        /// 入力（list= を含む YouTube の URL、またはプレイリスト ID）を
        /// https://www.youtube.com/playlist?list=ID の形にそろえる。受け付けない入力なら false。
        /// </summary>
        public static bool TryNormalize(string input, out string playlistUrl, out string playlistId)
        {
            playlistUrl = null;
            playlistId = null;
            string s = UrlKey.Clean(input);
            if (s.Length == 0 || UrlKey.IsMalformed(s)) return false;

            string id = null;
            if (PlaylistIdPattern.IsMatch(s))
            {
                id = s;
            }
            else
            {
                Uri uri;
                if (!Uri.TryCreate(UrlKey.ToStoredUrl(s), UriKind.Absolute, out uri)) return false;
                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
                string host = uri.Host.ToLowerInvariant().TrimEnd('.');
                if (host != "youtube.com" && host != "www.youtube.com" && host != "m.youtube.com" && host != "music.youtube.com")
                    return false;
                id = GetQueryValue(uri.Query, "list");
            }
            if (id == null || !PlaylistIdPattern.IsMatch(id)) return false;
            playlistId = id;
            playlistUrl = PlaylistUrlPrefix + id;
            return true;
        }

        /// <summary>
        /// GNU 形式のハッシュ一覧（「ハッシュ  ファイル名」の行）から、fileName のハッシュ（小文字）を返す。無ければ null。
        /// </summary>
        public static string FindSha256(string sums, string fileName)
        {
            if (string.IsNullOrEmpty(sums) || string.IsNullOrEmpty(fileName)) return null;
            foreach (string raw in sums.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                int space = line.IndexOf(' ');
                if (space <= 0) continue;
                string hash = line.Substring(0, space);
                string name = line.Substring(space).TrimStart(' ');
                if (name.StartsWith("*")) name = name.Substring(1); // バイナリモードの印
                if (name == fileName && Sha256Pattern.IsMatch(hash)) return hash.ToLowerInvariant();
            }
            return null;
        }

        /// <summary>
        /// 読み込む曲と除外する動画に分ける。再生時間が取れない動画（非公開・削除済みなど）と、ID が動画 ID の形でないものは除外する。
        /// </summary>
        public static PlaylistSelection Select(IEnumerable<PlaylistEntry> entries)
        {
            var result = new PlaylistSelection();
            if (entries == null) return result;
            foreach (PlaylistEntry e in entries)
            {
                if (e == null) continue;
                string id = e.Id ?? "";
                bool validId = UrlKey.TryGetYouTubeVideoId("https://youtu.be/" + id) == id && id.Length > 0;
                if (!validId)
                {
                    result.Excluded.Add("（動画 ID が不正: " + id + "）" + (e.Title ?? ""));
                    continue;
                }
                string url = VideoUrlPrefix + id;
                if (!(e.Duration > 0))
                {
                    result.Excluded.Add(url + "　" + (e.Title ?? ""));
                    continue;
                }
                result.Tracks.Add(new ImportedTrack { Url = url, Title = e.Title ?? "" });
            }
            return result;
        }

        /// <summary>
        /// 動画を 1 件以上取得できたが、一部しか取得できていない可能性があるときの説明を返す。問題がなければ null。
        /// exitCode は yt-dlp の終了コード、unparsedLines は標準出力のうち読み取れなかった行数。
        /// </summary>
        public static string DescribeIncomplete(int exitCode, int unparsedLines)
        {
            if (exitCode == 0 && unparsedLines <= 0) return null;
            var reasons = new List<string>();
            if (exitCode != 0) reasons.Add("yt-dlp の終了コードが " + exitCode + " でした");
            if (unparsedLines > 0) reasons.Add("読み取れなかった出力が " + unparsedLines + " 行ありました");
            return "プレイリストの一部しか取得できていない可能性があります（" + string.Join("、", reasons) + "）。";
        }

        static string GetQueryValue(string query, string name)
        {
            if (string.IsNullOrEmpty(query)) return null;
            foreach (string pair in query.TrimStart('?').Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(pair.Substring(0, eq), name, StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return null;
        }
    }
}
