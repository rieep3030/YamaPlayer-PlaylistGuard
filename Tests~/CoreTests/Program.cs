using System;
using System.Collections.Generic;
using YamaPlaylistGuard.Core;

// 依存パッケージなしの簡易テスト。失敗があれば終了コード 1。
static class Program
{
    static int _failed, _passed;

    static void Eq<T>(string name, T expected, T actual)
    {
        if (Equals(expected, actual)) { _passed++; return; }
        _failed++;
        Console.WriteLine("NG " + name + "\n   expected: " + expected + "\n   actual  : " + actual);
    }

    static int Main()
    {
        UrlKeyTests();
        BulkParserTests();
        PlannerTests();
        HistoryTests();
        Console.WriteLine("passed " + _passed + ", failed " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    static void UrlKeyTests()
    {
        const string id = "dQw4w9WgXcQ";
        string[] same =
        {
            "https://www.youtube.com/watch?v=dQw4w9WgXcQ",
            "https://youtube.com/watch?v=dQw4w9WgXcQ&t=10s",
            "https://www.youtube.com/watch?list=PLxxxx&v=dQw4w9WgXcQ&index=2",
            "https://m.youtube.com/watch?v=dQw4w9WgXcQ",
            "https://music.youtube.com/watch?v=dQw4w9WgXcQ&si=abc",
            "https://youtu.be/dQw4w9WgXcQ",
            "https://youtu.be/dQw4w9WgXcQ?si=abcdef&t=3",
            "https://www.youtube.com/shorts/dQw4w9WgXcQ",
            "https://www.youtube.com/embed/dQw4w9WgXcQ",
            "https://www.youtube.com/live/dQw4w9WgXcQ?feature=share",
            "https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ",
            "  https://www.youtube.com/watch?v=dQw4w9WgXcQ  ",
            "www.youtube.com/watch?v=dQw4w9WgXcQ",
            "HTTPS://WWW.YOUTUBE.COM/watch?v=dQw4w9WgXcQ",
        };
        foreach (string u in same) Eq("yt key: " + u, "yt:" + id, UrlKey.From(u));

        // 動画IDは大文字小文字を区別する
        Eq("id case sensitive", false, UrlKey.From("https://youtu.be/dQw4w9WgXcQ") == UrlKey.From("https://youtu.be/DQW4W9WGXCQ"));

        // YouTube の動画でないもの → URL 完全一致（前後空白のみ除去）
        Eq("playlist only", "url:https://www.youtube.com/playlist?list=PLxxxx", UrlKey.From("https://www.youtube.com/playlist?list=PLxxxx"));
        Eq("bad id length", "url:https://youtu.be/abc", UrlKey.From("https://youtu.be/abc"));
        Eq("other site", "url:https://example.com/a.mp4", UrlKey.From(" https://example.com/a.mp4 "));
        Eq("other site differs by query", false, UrlKey.From("https://example.com/a.mp4") == UrlKey.From("https://example.com/a.mp4?x=1"));
        Eq("fake youtube host", "url:https://notyoutube.com/watch?v=dQw4w9WgXcQ", UrlKey.From("https://notyoutube.com/watch?v=dQw4w9WgXcQ"));
        Eq("empty", null, UrlKey.From("   "));
        Eq("null", null, UrlKey.From(null));
    }

    static void BulkParserTests()
    {
        List<InputTrack> r = BulkInputParser.Parse("https://youtu.be/dQw4w9WgXcQ\r\n\r\n  https://example.com/a.mp4\t曲A  \n\t\nhttps://youtu.be/aaaaaaaaaaa\tタイトル\tタブ入り");
        Eq("bulk count", 3, r.Count);
        Eq("bulk 1 url", "https://youtu.be/dQw4w9WgXcQ", r[0].Url);
        Eq("bulk 1 title", "", r[0].Title);
        Eq("bulk 1 line", 1, r[0].Line);
        Eq("bulk 2 url", "https://example.com/a.mp4", r[1].Url);
        Eq("bulk 2 title", "曲A", r[1].Title);
        Eq("bulk 2 line", 3, r[1].Line);
        Eq("bulk 3 title keeps later tabs", "タイトル\tタブ入り", r[2].Title);
        Eq("bulk 3 line", 5, r[2].Line);
        Eq("bulk empty", 0, BulkInputParser.Parse("").Count);
    }

    static void PlannerTests()
    {
        HistoryIndex h = new HistoryIndex(new HistoryData(), "A");
        h.Record("https://youtu.be/hhhhhhhhhhh", "履歴の曲", "PL1", HistoryIndex.SourceAdded, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Dictionary<string, string> current = new Dictionary<string, string> { { "yt:ppppppppppp", "PL2" } };

        List<InputTrack> inputs = new List<InputTrack>
        {
            new InputTrack { Url = "https://www.youtube.com/watch?v=hhhhhhhhhhh&t=1", Line = 1 }, // 履歴
            new InputTrack { Url = "https://youtu.be/ppppppppppp", Line = 2 },                    // プレイリスト
            new InputTrack { Url = "https://youtu.be/nnnnnnnnnnn", Line = 3 },                    // 追加
            new InputTrack { Url = "https://www.youtube.com/shorts/nnnnnnnnnnn", Line = 4 },      // 入力内重複
            new InputTrack { Url = "", Line = 5 },                                                // 空
            new InputTrack { Url = "https://example.com/x.mp4", Line = 6 },                       // 追加
        };
        List<PlanItem> p = AddPlanner.Plan(inputs, h, current);
        Eq("plan 1", PlanStatus.SkipInHistory, p[0].Status);
        Eq("plan 1 detail", "2026-01-02T03:04:05Z PL1", p[0].Detail);
        Eq("plan 2", PlanStatus.SkipInPlaylist, p[1].Status);
        Eq("plan 2 detail", "PL2", p[1].Detail);
        Eq("plan 3", PlanStatus.Add, p[2].Status);
        Eq("plan 4", PlanStatus.SkipDuplicateInInput, p[3].Status);
        Eq("plan 4 detail", "3", p[3].Detail);
        Eq("plan 5", PlanStatus.SkipEmpty, p[4].Status);
        Eq("plan 6", PlanStatus.Add, p[5].Status);

        // 履歴とプレイリストの両方にあれば履歴を優先して表示
        Dictionary<string, string> both = new Dictionary<string, string> { { "yt:hhhhhhhhhhh", "PL3" } };
        Eq("history first", PlanStatus.SkipInHistory, AddPlanner.Plan(new[] { new InputTrack { Url = "https://youtu.be/hhhhhhhhhhh" } }, h, both)[0].Status);
    }

    static void HistoryTests()
    {
        HistoryIndex h = new HistoryIndex(new HistoryData(), "A");
        DateTime t = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        Eq("record new", true, h.Record(" https://youtu.be/dQw4w9WgXcQ ", "T", "PL", HistoryIndex.SourceAdded, t));
        Eq("record same video other form", false, h.Record("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "T", "PL", HistoryIndex.SourceAdded, t));
        Eq("record empty", false, h.Record("  ", "T", "PL", HistoryIndex.SourceAdded, t));
        Eq("count", 1, h.Count);
        Eq("stored url trimmed", "https://youtu.be/dQw4w9WgXcQ", h.Data.entries[0].url);
        Eq("stored time", "2026-12-17T00:00:00Z", h.Data.entries[0].recordedAt);

        var other = new HistoryIndex(h.Data, "B");
        var input = new[] { new InputTrack { Url = "https://youtu.be/dQw4w9WgXcQ" } };
        Eq("other playlist allowed", PlanStatus.Add, AddPlanner.Plan(input, other, new Dictionary<string, string>())[0].Status);
        Eq("same display name", true, other.Record(input[0].Url, "T", "PL", HistoryIndex.SourceImported, t));
        Eq("reload A", HistoryIndex.SourceAdded, new HistoryIndex(h.Data, "A").Find("yt:dQw4w9WgXcQ").source);
        Eq("reload B", HistoryIndex.SourceImported, new HistoryIndex(h.Data, "B").Find("yt:dQw4w9WgXcQ").source);
        Eq("third playlist", 0, new HistoryIndex(h.Data, "C").Count);

        // 壊れた要素・重複キーを含むデータからの復元
        HistoryData d = new HistoryData();
        d.entries.Add(null);
        d.entries.Add(new HistoryEntry { key = "" });
        d.entries.Add(new HistoryEntry { key = "yt:aaaaaaaaaaa", playlist = "first" });
        d.entries.Add(new HistoryEntry { key = "yt:aaaaaaaaaaa", playlist = "second" });
        HistoryIndex h2 = new HistoryIndex(d, "A", "first");
        Eq("load count", 1, h2.Count);
        Eq("load keeps first", "first", h2.Find("yt:aaaaaaaaaaa").playlist);
        Eq("legacy second", "second", new HistoryIndex(d, "B", "second").Find("yt:aaaaaaaaaaa").playlist);
        Eq("ambiguous legacy", 0, new HistoryIndex(d, "B").Count);
        Eq("null data", 0, new HistoryIndex(null, "A").Count);
    }
}
