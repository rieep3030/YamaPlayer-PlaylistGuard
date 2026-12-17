using System;
using System.Text.RegularExpressions;

namespace YamaPlaylistGuard.Core
{
    /// <summary>
    /// 重複判定用のキーを URL から作る。
    /// YouTube の動画 URL は動画 ID で正規化し（"yt:" + ID）、
    /// それ以外は前後の空白を除いた URL の完全一致で比較する（"url:" + URL）。
    /// </summary>
    public static class UrlKey
    {
        const string YouTubePrefix = "yt:";
        const string UrlPrefix = "url:";

        static readonly Regex VideoIdPattern = new Regex("^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);

        /// <summary>重複判定用のキーを返す。空の URL には null を返す。</summary>
        public static string From(string url)
        {
            if (url == null) return null;
            string trimmed = url.Trim();
            if (trimmed.Length == 0) return null;

            string videoId = TryGetYouTubeVideoId(trimmed);
            if (videoId != null) return YouTubePrefix + videoId;
            return UrlPrefix + trimmed;
        }

        /// <summary>YouTube の動画 URL なら動画 ID を、そうでなければ null を返す。</summary>
        public static string TryGetYouTubeVideoId(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            string s = url.Trim();
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                s = "https://" + s;
            }

            Uri uri;
            if (!Uri.TryCreate(s, UriKind.Absolute, out uri)) return null;

            string host = uri.Host.ToLowerInvariant();
            string[] segments = uri.AbsolutePath.Trim('/').Split('/');

            if (host == "youtu.be")
            {
                return Valid(segments[0]);
            }

            if (!IsYouTubeHost(host)) return null;

            // /watch?v=ID
            if (segments.Length >= 1 && segments[0] == "watch")
            {
                return Valid(GetQueryValue(uri.Query, "v"));
            }

            // /shorts/ID, /embed/ID, /live/ID, /v/ID
            if (segments.Length >= 2)
            {
                switch (segments[0])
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
                   host == "music.youtube.com" ||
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
                if (pair.Substring(0, eq) == name) return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return null;
        }
    }
}
