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
        TrackDraftTests();
        PlannerTests();
        HistoryTests();
        SyncTests();
        FixTests.Run((name, expected, actual) => Eq(name, expected, actual));
        MoveTests.Run((name, expected, actual) => Eq(name, expected, actual));
        YouTubePlaylistTests.Run((name, expected, actual) => Eq(name, expected, actual));
        FollowupTests.Run((name, expected, actual) => Eq(name, expected, actual));
        Console.WriteLine("passed " + _passed + ", failed " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    static void SyncTests()
    {
        // null は本体の保存で破棄された旧リスト。並べ替え後も同名の新しいリストだけを選ぶ。
        string[] destroyed = { null, null };
        string[] rebuilt = { "B", "A" };
        string Recover(string name, string[] old, string[] current, string linked = null) =>
            SyncPlanner.Replacement(name, old, current, p => p != null, p => p, p => p == linked);
        Eq("全件再生成後に名前で復旧", "A", Recover("A", destroyed, rebuilt));
        Eq("逆側も独立して復旧", "B", Recover("B", destroyed, rebuilt));
        Eq("再生成前の重複を拒否", null, SyncPlanner.UniqueByName(new[] { "A", "A" }, "A", p => p));
        Eq("旧名が不明なら復旧しない", null, Recover(null, destroyed, rebuilt));
        Eq("再生成後の重複を拒否", null, Recover("A", destroyed, new[] { "A", "A" }));
        Eq("名前変更や削除で位置に頼らない", null, Recover("A", destroyed, new[] { "C", "B" }));
        Eq("別の同期ペアを奪わない", null, Recover("A", destroyed, rebuilt, "A"));
        Eq("一部削除では復旧しない", null, Recover("A", new[] { null, "B" }, rebuilt));
        Eq("保存前の情報がない場合", null, Recover("A", Array.Empty<string>(), rebuilt));
        Eq("空白名を拒否", null, Recover(" ", destroyed, new[] { " " }));

        Eq("同期 初回一致", SyncAction.Equal, SyncPlanner.Decide(null, "A", "A"));
        Eq("同期 初回不一致", SyncAction.Conflict, SyncPlanner.Decide(null, "A", "B"));
        Eq("同期 左で追加", SyncAction.CopyLeft, SyncPlanner.Decide("A", "AB", "A"));
        Eq("同期 反映後は再コピーしない", SyncAction.Equal, SyncPlanner.Decide("AB", "AB", "AB"));
        Eq("同期 右で並べ替え", SyncAction.CopyRight, SyncPlanner.Decide("AB", "AB", "BA"));
        Eq("同期 全削除", SyncAction.CopyRight, SyncPlanner.Decide("BA", "BA", ""));
        Eq("同期 同時に同じ変更", SyncAction.Equal, SyncPlanner.Decide("A", "B", "B"));
        Eq("同期 同時に異なる変更", SyncAction.Conflict, SyncPlanner.Decide("A", "AB", "AC"));
        Eq("同期 片側の Undo", SyncAction.CopyLeft, SyncPlanner.Decide("AB", "A", "AB"));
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

    static void TrackDraftTests()
    {
        var last = new TrackDraft();
        last.ChangeUrl("  ");
        Eq("whitespace does not append", false, last.NeedsNextRow(0));
        int before = last.Revision;
        last.ChangeUrl("https://example.com/v");
        Eq("paste appends", true, last.NeedsNextRow(before));
        Eq("repaint does not append", false, last.NeedsNextRow(last.Revision));
        var a = new TrackDraft();
        var b = new TrackDraft();
        a.ChangeUrl(" https://youtu.be/dQw4w9WgXcQ ");
        b.ChangeUrl("https://example.com/a.mp4");
        int first = a.Revision;
        Eq("automatic title", true, a.ApplyTitle(first, "曲A"));
        Eq("independent titles", "", b.Title);
        b.EditTitle(" 曲B ");
        a.EditTitle("編集後");
        Eq("manual title protected", false, a.ApplyTitle(first, "遅い応答"));
        var rows = new List<TrackDraft> { a, new TrackDraft(), b };
        var inputs = TrackDraft.Collect(rows);
        Eq("ignore empty row", 2, inputs.Count);
        Eq("trim URL", "https://youtu.be/dQw4w9WgXcQ", inputs[0].Url);
        Eq("edited title", "編集後", inputs[0].Title);
        Eq("trim title", "曲B", inputs[1].Title);
        Eq("keep visible line", 3, inputs[1].Line);
        rows.Reverse();
        var reordered = TrackDraft.Collect(rows);
        Eq("reordered first title", "曲B", reordered[0].Title);
        Eq("reordered first line", 1, reordered[0].Line);
        Eq("reordered last URL", inputs[0].Url, reordered[1].Url);
        Eq("reordered last line", 3, reordered[1].Line);
        rows.Reverse();
        a.ChangeUrl("https://youtu.be/aaaaaaaaaaa");
        Eq("clear previous title", "", a.Title);
        Eq("ignore previous response", false, a.ApplyTitle(first, "古い動画"));
        Eq("new response", true, a.ApplyTitle(a.Revision, "新しい動画"));
        Eq("immutable snapshot", "編集後", inputs[0].Title);
        int second = a.Revision;
        a.ChangeUrl("");
        rows.RemoveAt(0);
        Eq("removed row response", false, a.ApplyTitle(second, "削除した動画"));
        Eq("renumber", 2, TrackDraft.Collect(rows)[0].Line);
        Eq("other row intact", "曲B", TrackDraft.Collect(rows)[0].Title);
        Eq("single line", 0, b.Snapshot(0).Line);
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

        var reset = h.WithoutCurrentPlaylist();
        Eq("reset current", 0, reset.Count);
        Eq("reset keeps same name other ID", 1, new HistoryIndex(reset.Data, "B").Count);
        Eq("reset original intact", 1, new HistoryIndex(h.Data, "A").Count);
        Eq("reset allows re-add", PlanStatus.Add, AddPlanner.Plan(input, reset, new Dictionary<string, string>())[0].Status);
        Eq("reset keeps live check", PlanStatus.SkipInPlaylist, AddPlanner.Plan(input, reset,
            new Dictionary<string, string> { { "yt:dQw4w9WgXcQ", "PL" } })[0].Status);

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
        Eq("legacy warning", true, h2.IncludesLegacy);
        var cleared = h2.WithoutCurrentPlaylist();
        Eq("legacy reset", 0, cleared.Count);
        Eq("legacy other kept", 1, new HistoryIndex(cleared.Data, "B", "second").Count);
        Eq("null data", 0, new HistoryIndex(null, "A").Count);
    }
}
