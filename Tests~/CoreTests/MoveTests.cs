using System;
using System.Collections.Generic;
using System.Linq;
using YamaPlaylistGuard.Core;

// 0.4.0 プレイリスト編集タブ（曲の移動・プレイリストの並べ替え）のテスト。
static class MoveTests
{
    public static void Run(Action<string, object, object> eq)
    {
        var source = new List<SourceTrack>
        {
            new SourceTrack { Url = "https://youtu.be/aaaaaaaaaaa", Title = "A" },  // 0: 移動先の履歴にある
            new SourceTrack { Url = "https://youtu.be/bbbbbbbbbbb", Title = "B" },  // 1: 移動先に入っている
            new SourceTrack { Url = "https://youtu.be/ccccccccccc", Title = "C" },  // 2: 移動できる
            new SourceTrack { Url = "https://www.youtube.com/watch?v=ccccccccccc", Title = "C2" }, // 3: 2 と同じ曲
            new SourceTrack { Url = "", Title = "空" },                              // 4: URL なし
            new SourceTrack { Url = "https://example.com/x y", Title = "不正" },     // 5: 途中に空白
            new SourceTrack { Url = "example.com/d.mp4", Title = "D" },              // 6: スキームなし、移動できる
        };
        var data = new HistoryData();
        data.entries.Add(new HistoryEntry { key = "yt:aaaaaaaaaaa", url = "https://youtu.be/aaaaaaaaaaa", playlist = "Dest", playlistId = "DEST", recordedAt = "2026-01-01T00:00:00Z" });
        data.entries.Add(new HistoryEntry { key = "yt:ccccccccccc", url = "https://youtu.be/ccccccccccc", playlist = "Src", playlistId = "SRC" }); // 移動元の履歴は無関係
        var destHistory = new HistoryIndex(data, "DEST");
        var destTracks = new Dictionary<string, string> { { "yt:bbbbbbbbbbb", "Dest" } };

        MovePlan plan = MovePlanner.Plan(source, new[] { 6, 5, 4, 3, 2, 1, 0, 2, 99, -1 }, destHistory, destTracks);
        eq("move items (dedup, range)", 7, plan.Items.Count);
        eq("move order ascending", "1,2,3,4,5,6,7", string.Join(",", plan.Items.Select(i => i.Input.Line)));
        eq("move indices", "2,6", string.Join(",", plan.MoveIndices));
        eq("skip history", PlanStatus.SkipInHistory, plan.Items[0].Status);
        eq("skip in dest", PlanStatus.SkipInPlaylist, plan.Items[1].Status);
        eq("skip same song in selection", PlanStatus.SkipDuplicateInInput, plan.Items[3].Status);
        eq("skip same song detail", "3", plan.Items[3].Detail);
        eq("skip empty", PlanStatus.SkipEmpty, plan.Items[4].Status);
        eq("skip invalid", PlanStatus.SkipInvalid, plan.Items[5].Status);
        eq("url kept as is", "example.com/d.mp4", plan.Items[6].Input.Url);
        eq("title kept", "D", plan.Items[6].Input.Title);
        eq("source history ignored", PlanStatus.Add, plan.Items[2].Status);

        // 移動先への記録（Q17: 移動先に記録し、移動元は残す）
        int before = data.entries.Count;
        DateTime t = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
        foreach (int i in plan.MoveIndices) destHistory.Record(source[i].Url, source[i].Title, "Dest", HistoryIndex.SourceMoved, t);
        eq("recorded to dest", 2, data.entries.Count - before);
        eq("recorded source moved", HistoryIndex.SourceMoved, data.entries[before].source);
        eq("recorded dest id", "DEST", data.entries[before].playlistId);
        eq("source history kept", true, new HistoryIndex(data, "SRC").Contains("yt:ccccccccccc"));
        eq("moved back blocked", PlanStatus.SkipInHistory,
            MovePlanner.Plan(source, new[] { 2 }, new HistoryIndex(data, "DEST"), null).Items[0].Status);

        // 境界
        eq("null source", 0, MovePlanner.Plan(null, new[] { 0 }, destHistory, null).Items.Count);
        eq("null selection", 0, MovePlanner.Plan(source, null, destHistory, null).Items.Count);
        eq("null track entry", PlanStatus.SkipEmpty,
            MovePlanner.Plan(new List<SourceTrack> { null }, new[] { 0 }, null, null).Items[0].Status);

        // プレイリストの並べ替え（先頭のテンプレート T と、PlayList でない子 X は位置を変えない）
        var children = new List<string> { "T", "P1", "X", "P2", "P3" };
        eq("arrange", "T,P3,X,P1,P2", string.Join(",", ChildOrder.Arrange(children, new List<string> { "P3", "P1", "P2" })));
        eq("arrange same", "T,P1,X,P2,P3", string.Join(",", ChildOrder.Arrange(children, new List<string> { "P1", "P2", "P3" })));
        eq("arrange mismatch unchanged", "T,P1,X,P2,P3", string.Join(",", ChildOrder.Arrange(children, new List<string> { "P1", "P9" })));
        eq("arrange does not modify input", "T,P1,X,P2,P3", string.Join(",", children));

        // SetSiblingIndex(0..n-1) を順に適用したとき、Arrange の結果になることを模擬する
        var arranged = ChildOrder.Arrange(children, new List<string> { "P2", "P3", "P1" });
        var sim = new List<string>(children);
        for (int i = 0; i < arranged.Count; i++)
        {
            sim.Remove(arranged[i]);
            sim.Insert(i, arranged[i]);
        }
        eq("sibling simulation", string.Join(",", arranged), string.Join(",", sim));
    }
}
