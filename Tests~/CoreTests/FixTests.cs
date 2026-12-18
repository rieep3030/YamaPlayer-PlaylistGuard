using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using YamaPlaylistGuard.Core;

// 0.3.3 の修正（レビュー指摘への対応）のテスト。
static class FixTests
{
    public static void Run(Action<string, object, object> eq)
    {
        const string key = "yt:dQw4w9WgXcQ";

        // Q2: 前後のゼロ幅文字・BOM は空白と同じく除く
        eq("zwsp suffix", key, UrlKey.From("https://youtu.be/dQw4w9WgXcQ\u200B"));
        eq("bom prefix", key, UrlKey.From("\uFEFFhttps://youtu.be/dQw4w9WgXcQ"));
        eq("mixed blanks", key, UrlKey.From("\u3000\u200D https://youtu.be/dQw4w9WgXcQ \u2060\u3000"));
        eq("zwsp only is empty", null, UrlKey.From("\u200B\uFEFF"));
        var zw = new TrackDraft();
        zw.ChangeUrl("\u200B");
        eq("zwsp only has no url", false, zw.HasUrl);
        eq("zwsp only does not append", false, zw.NeedsNextRow(0));
        eq("zwsp only row ignored", 0, TrackDraft.Collect(new[] { zw }).Count);
        eq("clean null", "", UrlKey.Clean(null));

        // Q3: 途中に空白などが残る入力は SkipInvalid
        eq("malformed title after url", true, UrlKey.IsMalformed("https://youtu.be/dQw4w9WgXcQ 曲名"));
        eq("malformed two urls", true, UrlKey.IsMalformed("https://youtu.be/dQw4w9WgXcQ\thttps://youtu.be/aaaaaaaaaaa"));
        eq("malformed inner zwsp", true, UrlKey.IsMalformed("https://youtu.be/dQw4\u200Bw9WgXcQ"));
        eq("not malformed outer blanks", false, UrlKey.IsMalformed("  https://youtu.be/dQw4w9WgXcQ\u200B "));
        var invalidPlan = AddPlanner.Plan(new[]
        {
            new InputTrack { Url = "https://youtu.be/dQw4w9WgXcQ 曲名", Line = 1 },
            new InputTrack { Url = "https://youtu.be/dQw4w9WgXcQ", Line = 2 },
        }, new HistoryIndex(new HistoryData(), "A"), new Dictionary<string, string>());
        eq("invalid skipped", PlanStatus.SkipInvalid, invalidPlan[0].Status);
        eq("invalid does not block valid", PlanStatus.Add, invalidPlan[1].Status);
        eq("empty before invalid", PlanStatus.SkipEmpty,
            AddPlanner.Plan(new[] { new InputTrack { Url = " " } }, null, null)[0].Status);
        eq("invalid before history", PlanStatus.SkipInvalid,
            AddPlanner.Plan(new[] { new InputTrack { Url = "https://example.com/a b" } }, null,
                new Dictionary<string, string> { { "url:https://example.com/a b", "PL" } })[0].Status);

        // Q4: 表記ゆれも動画 ID で比較する
        string[] variants =
        {
            "https://www.youtube.com/WATCH?v=dQw4w9WgXcQ",
            "https://www.youtube.com/Watch?V=dQw4w9WgXcQ",
            "https://www.youtube.com/SHORTS/dQw4w9WgXcQ",
            "https://www.youtube.com/Embed/dQw4w9WgXcQ",
            "https://www.youtu.be/dQw4w9WgXcQ",
            "https://gaming.youtube.com/watch?v=dQw4w9WgXcQ",
            "https://www.youtube.com./watch?v=dQw4w9WgXcQ",
            "youtu.be/dQw4w9WgXcQ",
        };
        foreach (string v in variants) eq("variant: " + v, key, UrlKey.From(v));
        eq("id still case sensitive", "yt:DQW4W9WGXCQ", UrlKey.From("https://youtu.be/DQW4W9WGXCQ"));
        eq("non http scheme not youtube", null, UrlKey.TryGetYouTubeVideoId("ftp://youtube.com/watch?v=dQw4w9WgXcQ"));

        // L1: 末尾の改行を含む ID を受け付けない
        eq("newline id rejected", null, UrlKey.TryGetYouTubeVideoId("https://www.youtube.com/watch?v=dQw4w9WgXcQ%0A"));
        eq("newline id not yt key", false, UrlKey.From("https://www.youtube.com/watch?v=dQw4w9WgXcQ%0A") == key);

        // Q5: スキームがなければ https:// を補う
        eq("stored adds https", "https://youtu.be/dQw4w9WgXcQ", UrlKey.ToStoredUrl(" youtu.be/dQw4w9WgXcQ "));
        eq("stored keeps http", "http://example.com/a.mp4", UrlKey.ToStoredUrl("http://example.com/a.mp4"));
        eq("stored keeps other scheme", "rtsp://example.com/live", UrlKey.ToStoredUrl("rtsp://example.com/live"));
        eq("stored empty", "", UrlKey.ToStoredUrl("\u200B"));
        eq("key same with or without scheme", UrlKey.From("https://example.com/a.mp4"), UrlKey.From("example.com/a.mp4"));
        var noScheme = new TrackDraft();
        noScheme.ChangeUrl("example.com/a.mp4\u200B");
        eq("snapshot stores https", "https://example.com/a.mp4", noScheme.Snapshot(0).Url);

        // Q9: 手作業で編集したタイトルは自動取得の対象外であることを InputTrack に渡す
        var edited = new TrackDraft();
        edited.ChangeUrl("https://youtu.be/dQw4w9WgXcQ");
        edited.ApplyTitle(edited.Revision, "Auto");
        edited.EditTitle("");
        eq("edited empty title flag", true, edited.Snapshot(0).TitleEdited);
        eq("edited empty title kept", "", edited.Snapshot(0).Title);
        var auto = new TrackDraft();
        auto.ChangeUrl("https://youtu.be/dQw4w9WgXcQ");
        eq("auto title flag", false, auto.Snapshot(0).TitleEdited);
        auto.ChangeUrl("https://youtu.be/aaaaaaaaaaa");
        eq("url change resets flag", false, auto.Snapshot(0).TitleEdited);

        // 承認2: 読み込み時に URL からキーを作り直す
        var old = new HistoryData();
        old.entries.Add(new HistoryEntry { key = "url:https://www.youtube.com/WATCH?v=dQw4w9WgXcQ", url = "https://www.youtube.com/WATCH?v=dQw4w9WgXcQ", playlistId = "A" });
        old.entries.Add(new HistoryEntry { key = "url:example.com/b.mp4", url = "example.com/b.mp4", playlistId = "A" });
        old.entries.Add(new HistoryEntry { key = "yt:bbbbbbbbbbb", url = "", playlistId = "A" });
        var reloaded = new HistoryIndex(old, "A");
        eq("rekey youtube variant", true, reloaded.Contains(key));
        eq("rekey written back", key, old.entries[0].key);
        eq("rekey scheme", true, reloaded.Contains("url:https://example.com/b.mp4"));
        eq("keep key without url", true, reloaded.Contains("yt:bbbbbbbbbbb"));
        eq("rekeyed blocks add", PlanStatus.SkipInHistory,
            AddPlanner.Plan(new[] { new InputTrack { Url = "https://youtu.be/dQw4w9WgXcQ" } }, reloaded, null)[0].Status);

        // Q6/Q8: 未保存の記録を最新の履歴へ統合する
        var latest = new HistoryData();
        latest.entries.Add(new HistoryEntry { key = "yt:ccccccccccc", url = "https://youtu.be/ccccccccccc", playlistId = "B" }); // 外部で追加された記録
        var pending = new List<HistoryEntry>
        {
            new HistoryEntry { key = key, url = "https://youtu.be/dQw4w9WgXcQ", playlistId = "A" },
            new HistoryEntry { key = "yt:ccccccccccc", url = "https://youtu.be/ccccccccccc", playlistId = "B" }, // 既にある
            new HistoryEntry { key = key, url = "https://youtu.be/dQw4w9WgXcQ", playlistId = "B" },                // 別リスト
            null,
        };
        eq("merge count", 2, latest.AddMissing(pending));
        eq("merge keeps external", "yt:ccccccccccc", latest.entries[0].key);
        eq("merge total", 3, latest.entries.Count);
        eq("merge idempotent", 0, latest.AddMissing(pending));
        eq("merged visible A", true, new HistoryIndex(latest, "A").Contains(key));
        eq("merged visible B", 2, new HistoryIndex(latest, "B").Count);
        eq("merge null list", 0, latest.AddMissing(null));
        var oldKeyLatest = new HistoryData();
        oldKeyLatest.entries.Add(new HistoryEntry { key = "url:https://www.youtube.com/WATCH?v=dQw4w9WgXcQ", url = "https://www.youtube.com/WATCH?v=dQw4w9WgXcQ", playlistId = "A" });
        eq("merge compares new keys", 0, oldKeyLatest.AddMissing(new[] { new HistoryEntry { key = key, url = "https://youtu.be/dQw4w9WgXcQ", playlistId = "A" } }));

        // Q2/Q5: 記録する URL
        var h = new HistoryIndex(new HistoryData(), "A");
        DateTime t = new DateTime(2026, 12, 17, 1, 2, 3, DateTimeKind.Utc);
        h.Record("\u200Bhttps://youtu.be/dQw4w9WgXcQ\u200B", "T", "PL", HistoryIndex.SourceAdded, t);
        eq("record cleans url", "https://youtu.be/dQw4w9WgXcQ", h.Data.entries[0].url);

        // L2: カルチャに依存しない日時
        CultureInfo saved = Thread.CurrentThread.CurrentCulture;
        try
        {
            foreach (string name in new[] { "th-TH", "fi-FI", "ar-SA", "fa-IR", "ja-JP" })
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
                var hc = new HistoryIndex(new HistoryData(), "A");
                hc.Record("https://youtu.be/dQw4w9WgXcQ", "T", "PL", HistoryIndex.SourceAdded, t);
                eq("recordedAt " + name, "2026-12-17T01:02:03Z", hc.Data.entries[0].recordedAt);
            }
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = saved;
        }
    }
}
