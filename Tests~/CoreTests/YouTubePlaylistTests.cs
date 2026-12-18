using System;
using System.Collections.Generic;
using YamaPlaylistGuard.Core;

// 0.5.0 YouTube プレイリストの取り込み（Editor/Core/YouTubePlaylist.cs）のテスト。
static class YouTubePlaylistTests
{
    public static void Run(Action<string, object, object> eq)
    {
        const string id = "PLabcDEF123_-xyz";
        const string url = "https://www.youtube.com/playlist?list=" + id;

        // 入力の解釈
        string[] accepted =
        {
            "https://www.youtube.com/playlist?list=" + id,
            "https://youtube.com/playlist?list=" + id + "&si=abc",
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=" + id + "&index=3",
            "https://m.youtube.com/playlist?LIST=" + id,
            "https://music.youtube.com/playlist?list=" + id,
            "www.youtube.com/playlist?list=" + id,
            "\u200B " + id + " \u3000",
            id,
        };
        foreach (string a in accepted)
        {
            bool ok = YouTubePlaylist.TryNormalize(a, out string u, out string i);
            eq("accept: " + a, true, ok);
            eq("url: " + a, url, u);
            eq("id: " + a, id, i);
        }
        string[] rejected =
        {
            "",
            "   ",
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",        // list なし
            "https://notyoutube.com/playlist?list=" + id,           // 別ホスト
            "https://youtu.be/dQw4w9WgXcQ?list=" + id,              // youtu.be は対象外
            "ftp://www.youtube.com/playlist?list=" + id,            // http(s) 以外
            "https://www.youtube.com/playlist?list=" + id + "\"&x", // 引数を壊す文字
            "PL\" --exec calc \"",                                  // 引数注入
            "https://www.youtube.com/playlist?list=abc def",        // 途中に空白
            id + " " + id,                                          // 2 つ
            "a",                                                    // 短すぎる
        };
        foreach (string r in rejected)
        {
            bool ok = YouTubePlaylist.TryNormalize(r, out string u, out string i);
            eq("reject: " + r, false, ok);
            eq("reject url null: " + r, null, u);
        }

        // ハッシュ一覧
        string sums =
            "64dc23fcd1838b1c085d20b4e60c63add7d8847f93348f58f28dc91ddf9a07cf  yt-dlp\n" +
            "4ECF269CF8D492DF9A1E5C8B52658A2B531BB18CB7739045229707FA3D8C76B6  yt-dlp.exe\r\n" +
            "1f5896e8d8f6a29c97ce1b9831923284cbe852d086a52b9d7286065e5bbed619 *yt-dlp_macos\n" +
            "57fb976d662123be366065e364f0f4a8924007c2988c7b1ca3b309201333cc7a  yt-dlp_linux\n" +
            "abc  yt-dlp_linux_aarch64\n" +
            "\n";
        eq("sum exe lower", "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6", YouTubePlaylist.FindSha256(sums, "yt-dlp.exe"));
        eq("sum macos binary mark", "1f5896e8d8f6a29c97ce1b9831923284cbe852d086a52b9d7286065e5bbed619", YouTubePlaylist.FindSha256(sums, "yt-dlp_macos"));
        eq("sum linux exact", "57fb976d662123be366065e364f0f4a8924007c2988c7b1ca3b309201333cc7a", YouTubePlaylist.FindSha256(sums, "yt-dlp_linux"));
        eq("sum not prefix", "64dc23fcd1838b1c085d20b4e60c63add7d8847f93348f58f28dc91ddf9a07cf", YouTubePlaylist.FindSha256(sums, "yt-dlp"));
        eq("sum invalid hash", null, YouTubePlaylist.FindSha256(sums, "yt-dlp_linux_aarch64"));
        eq("sum missing", null, YouTubePlaylist.FindSha256(sums, "yt-dlp_win.zip"));
        eq("sum empty", null, YouTubePlaylist.FindSha256("", "yt-dlp.exe"));
        eq("sum null", null, YouTubePlaylist.FindSha256(null, "yt-dlp.exe"));

        // 取得結果の振り分け
        var entries = new List<PlaylistEntry>
        {
            new PlaylistEntry { Id = "dQw4w9WgXcQ", Title = "曲A", Duration = 212 },
            new PlaylistEntry { Id = "aaaaaaaaaaa", Title = "[Private video]", Duration = 0 },
            new PlaylistEntry { Id = "bbbbbbbbbbb", Title = "[Deleted video]" },
            null,
            new PlaylistEntry { Id = "bad id", Title = "x", Duration = 10 },
            new PlaylistEntry { Id = null, Title = "y", Duration = 10 },
            new PlaylistEntry { Id = "ccccccccccc", Title = null, Duration = 0.5 },
            new PlaylistEntry { Id = "dQw4w9WgXcQ", Title = "曲A（重複）", Duration = 212 },
        };
        PlaylistSelection sel = YouTubePlaylist.Select(entries);
        eq("selected count", 3, sel.Tracks.Count);
        eq("selected url", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", sel.Tracks[0].Url);
        eq("selected title", "曲A", sel.Tracks[0].Title);
        eq("null title empty", "", sel.Tracks[1].Title);
        eq("duplicate kept for planner", "https://www.youtube.com/watch?v=dQw4w9WgXcQ", sel.Tracks[2].Url);
        eq("excluded count", 4, sel.Excluded.Count);
        eq("excluded private url", true, sel.Excluded[0].StartsWith("https://www.youtube.com/watch?v=aaaaaaaaaaa"));
        eq("null entries", 0, YouTubePlaylist.Select(null).Tracks.Count);

        // 読み込んだ行は一括追加の判定で入力内の重複として扱われる
        var drafts = new List<TrackDraft>();
        foreach (ImportedTrack t in sel.Tracks)
        {
            var d = new TrackDraft();
            d.ChangeUrl(t.Url);
            d.ApplyTitle(d.Revision, t.Title);
            drafts.Add(d);
        }
        var plan = AddPlanner.Plan(TrackDraft.Collect(drafts), new HistoryIndex(new HistoryData(), "A"), null);
        eq("import plan add", PlanStatus.Add, plan[0].Status);
        eq("import plan dup", PlanStatus.SkipDuplicateInInput, plan[2].Status);
        eq("import title not edited", false, TrackDraft.Collect(drafts)[0].TitleEdited);
        eq("import title kept", "曲A", TrackDraft.Collect(drafts)[0].Title);
    }
}
