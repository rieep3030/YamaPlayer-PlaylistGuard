using System;
using System.Collections.Generic;
using System.Linq;
using YamaPlaylistGuard.Core;

// PR #1 フォローアップ（LocalFile 曲の移動、yt-dlp の部分取得）のテスト。
static class FollowupTests
{
    public static void Run(Action<string, object, object> eq)
    {
        // --- URL のない曲（Clip）の移動判定（Q32: Clip で判定して移動）
        var source = new List<SourceTrack>
        {
            new SourceTrack { Url = "", Title = "L1", ClipKey = "clipA" },          // 0: 移動先に同じ Clip がある
            new SourceTrack { Url = "", Title = "L2", ClipKey = "clipB" },          // 1: 移動できる
            new SourceTrack { Url = "", Title = "L3", ClipKey = "clipB" },          // 2: 1 と同じ Clip
            new SourceTrack { Url = "", Title = "空", ClipKey = null },             // 3: URL も Clip もない
            new SourceTrack { Url = "https://youtu.be/ccccccccccc", Title = "C", ClipKey = "clipA" }, // 4: URL があれば URL で判定
            new SourceTrack { Url = "   ", Title = "空白", ClipKey = "clipC" },     // 5: 空白だけの URL + Clip
        };
        var destClips = new HashSet<string> { "clipA" };
        MovePlan plan = MovePlanner.Plan(source, new[] { 0, 1, 2, 3, 4, 5 }, new HistoryIndex(new HistoryData(), "DEST"),
            new Dictionary<string, string>(), destClips, "Dest");
        eq("clip in dest", PlanStatus.SkipClipInPlaylist, plan.Items[0].Status);
        eq("clip in dest detail", "Dest", plan.Items[0].Detail);
        eq("clip movable", PlanStatus.Add, plan.Items[1].Status);
        eq("clip duplicate in selection", PlanStatus.SkipDuplicateInInput, plan.Items[2].Status);
        eq("clip duplicate detail", "2", plan.Items[2].Detail);
        eq("no url no clip", PlanStatus.SkipEmpty, plan.Items[3].Status);
        eq("url wins over clip", PlanStatus.Add, plan.Items[4].Status);
        eq("blank url with clip", PlanStatus.Add, plan.Items[5].Status);
        eq("clip move indices", "1,4,5", string.Join(",", plan.MoveIndices));

        // 移動先の Clip 一覧を渡さなければ、Clip の重複は移動先では判定しない
        eq("null dest clips", PlanStatus.Add,
            MovePlanner.Plan(source, new[] { 0 }, null, null).Items[0].Status);

        // Clip の曲は履歴に記録されない（履歴は URL で照合するため）
        var data = new HistoryData();
        var index = new HistoryIndex(data, "DEST");
        eq("clip not recorded", false, index.Record("", "L2", "Dest", HistoryIndex.SourceMoved, DateTime.UtcNow));
        eq("clip not recorded count", 0, data.entries.Count);

        // 既存の呼び出し方（引数 4 つ）は従来どおり
        eq("legacy call empty", PlanStatus.SkipEmpty,
            MovePlanner.Plan(new List<SourceTrack> { new SourceTrack { Url = "", Title = "x" } }, new[] { 0 }, null, null).Items[0].Status);

        // --- yt-dlp の部分取得（Q31: 読み込んで警告を表示）
        eq("complete", null, YouTubePlaylist.DescribeIncomplete(0, 0));
        eq("exit code", "プレイリストの一部しか取得できていない可能性があります（yt-dlp の終了コードが 1 でした）。",
            YouTubePlaylist.DescribeIncomplete(1, 0));
        eq("unparsed", "プレイリストの一部しか取得できていない可能性があります（読み取れなかった出力が 2 行ありました）。",
            YouTubePlaylist.DescribeIncomplete(0, 2));
        eq("both", "プレイリストの一部しか取得できていない可能性があります（yt-dlp の終了コードが -1 でした、読み取れなかった出力が 3 行ありました）。",
            YouTubePlaylist.DescribeIncomplete(-1, 3));
        eq("negative unparsed", null, YouTubePlaylist.DescribeIncomplete(0, -1));
    }
}
