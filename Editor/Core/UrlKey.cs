using System;
using System.Text.RegularExpressions;

namespace YamaPlaylistGuard.Core
{
    /// <summary>
    /// 重複判定用のキーを URL から作る。
    /// YouTube の動画 URL は動画 ID で正規化し（"yt:" + ID）、
    /// それ以外は前後の空白・ゼロ幅文字を除き、スキームがなければ https:// を補った URL の完全一致で比較する（"url:" + URL）。
    /// </summary>
    public static class UrlKey
    {
        const string YouTubePrefix = "yt:";
        const string UrlPrefix = "url:";

        // \z: $ は末尾の改行の手前にも一致するため使わない。
        static readonly Regex VideoIdPattern = new Regex(@"^[A-Za-z0-9_-]{11}\z", RegexOptions.Compiled);
        static readonly Regex SchemePattern = new Regex(@"^[A-Za-z][A-Za-z0-9+.\-]*://", RegexOptions.Compiled);

        // コピー＆ペーストで混入しやすい不可視文字。前後にあれば空白と同じく取り除く。
        static readonly char[] InvisibleChars = { '\u200B', '\u200C', '\u200D', '\u2060', '\uFEFF' };

        static bool IsBlank(char c)
        {
            return char.IsWhiteSpace(c) || Array.IndexOf(InvisibleChars, c) >= 0;
        }

        /// <summary>前後の空白とゼロ幅文字を取り除く。null は空文字にする。</summary>
        public static string Clean(string url)
        {
            if (url == null) return "";
            int start = 0, end = url.Length;
            while (start < end && IsBlank(url[start])) start++;
            while (end > start && IsBlank(url[end - 1])) end--;
            return url.Substring(start, end - start);
        }

        /// <summary>前後を除いた後も、途中に空白やゼロ幅文字が残っていれば true。</summary>
        public static bool IsMalformed(string url)
        {
            foreach (char c in Clean(url))
            {
                if (IsBlank(c)) return true;
            }
            return false;
        }

        /// <summary>保存する形の URL を返す。前後を除き、スキームがなければ https:// を補う。空なら空文字。</summary>
        public static string ToStoredUrl(string url)
        {
            string s = Clean(url);
            if (s.Length == 0 || SchemePattern.IsMatch(s)) return s;
            return "https://" + s;
        }

        /// <summary>重複判定用のキーを返す。空の URL には null を返す。</summary>
        public static string From(string url)
        {
            string stored = ToStoredUrl(url);
            if (stored.Length == 0) return null;

            string videoId = TryGetYouTubeVideoId(stored);
            if (videoId != null) return YouTubePrefix + videoId;
            return UrlPrefix + stored;
        }

        /// <summary>YouTube の動画 URL なら動画 ID を、そうでなければ null を返す。</summary>
        public static string TryGetYouTubeVideoId(string url)
        {
            string s = ToStoredUrl(url);
            if (s.Length == 0) return null;

            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

            string host = uri.Host.ToLowerInvariant().TrimEnd('.');
            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            string first = segments[0].ToLowerInvariant();

            if (host == "youtu.be" || host == "www.youtu.be")
            {
                return Valid(segments[0]);
            }

            if (!IsYouTubeHost(host)) return null;

            // /watch?v=ID
            if (first == "watch")
            {
                return Valid(GetQueryValue(uri.Query, "v"));
            }

            // /shorts/ID, /embed/ID, /live/ID, /v/ID
            if (segments.Length >= 2)
            {
                switch (first)
                {
                    case "shorts":
                    case "embed":
                    case "live":
                    case "v":
                        return Valid(segments[1]);
                }
            }
            return null;
        }

        static bool IsYouTubeHost(string host)
        {
            return host == "youtube.com" || host == "www.youtube.com" || host == "m.youtube.com" ||
                   host == "music.youtube.com" || host == "gaming.youtube.com" ||
                   host == "youtube-nocookie.com" || host == "www.youtube-nocookie.com";
        }

        static string Valid(string id)
        {
            if (id == null) return null;
            return VideoIdPattern.IsMatch(id) ? id : null;
        }

        static string GetQueryValue(string query, string name)
        {
            if (string.IsNullOrEmpty(query)) return null;
            foreach (string pair in query.TrimStart('?').Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(pair.Substring(0, eq), name, StringComparison.OrdinalIgnoreCase)) return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return null;
        }
    }
}
