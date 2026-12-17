using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace YamaPlaylistGuard
{
    /// <summary>YouTube の oEmbed（APIキー不要）で動画タイトルを取得する。</summary>
    public static class YouTubeTitleFetcher
    {
        const int TimeoutSeconds = 10;

        [Serializable]
        class OEmbedResponse
        {
            public string title;
        }

        public class Result
        {
            public string Title;
            public string Error;
        }

        public static async Task<Result> FetchAsync(string videoId)
        {
            string videoUrl = "https://www.youtube.com/watch?v=" + videoId;
            string requestUrl = "https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(videoUrl);

            using (UnityWebRequest req = UnityWebRequest.Get(requestUrl))
            {
                req.timeout = TimeoutSeconds;
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                req.SendWebRequest().completed += _ => tcs.TrySetResult(true);
                await tcs.Task;

                if (req.result != UnityWebRequest.Result.Success)
                {
                    // 存在しない・非公開・埋め込み不可の動画は 401/404 などになる
                    return new Result { Error = "タイトル取得失敗 (" + req.responseCode + " " + req.error + ")" };
                }
                try
                {
                    OEmbedResponse res = JsonUtility.FromJson<OEmbedResponse>(req.downloadHandler.text);
                    if (res == null || string.IsNullOrEmpty(res.title))
                        return new Result { Error = "タイトル取得失敗 (応答にtitleがありません)" };
                    return new Result { Title = res.title };
                }
                catch (Exception ex)
                {
                    return new Result { Error = "タイトル取得失敗 (" + ex.Message + ")" };
                }
            }
        }
    }
}
