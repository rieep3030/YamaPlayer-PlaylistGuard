using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    public class InputTrack
    {
        public string Url;
        /// <summary>入力でタイトルが指定されていなければ空文字。</summary>
        public string Title;
        /// <summary>一括入力での行番号（1始まり）。単体入力では 0。</summary>
        public int Line;
        /// <summary>タイトルを手作業で編集した（空欄にした場合も含む）。true なら自動取得しない。</summary>
        public bool TitleEdited;
    }

    public enum PlanStatus
    {
        /// <summary>追加する。</summary>
        Add,
        /// <summary>URL が空。</summary>
        SkipEmpty,
        /// <summary>URL の途中に空白などが含まれている。</summary>
        SkipInvalid,
        /// <summary>履歴にある（一度入れた曲）。</summary>
        SkipInHistory,
        /// <summary>現在いずれかのプレイリストに入っている。</summary>
        SkipInPlaylist,
        /// <summary>今回の入力の中で重複している。</summary>
        SkipDuplicateInInput,
        /// <summary>URL のない曲（LocalFile など）で、同じ Clip が移動先に入っている。曲の移動でのみ使う。</summary>
        SkipClipInPlaylist,
    }

    public class PlanItem
    {
        public InputTrack Input;
        public string Key;
        public PlanStatus Status;
        /// <summary>スキップ理由の補足（どのプレイリスト・どの行と重複したか等）。</summary>
        public string Detail;
    }

    /// <summary>
    /// 追加しようとしている曲ごとに、追加するか・どの理由で飛ばすかを決める。
    /// 判定順：空 → 不正（途中に空白など） → 履歴 → 現在のプレイリスト → 今回の入力内の重複。
    /// </summary>
    public static class AddPlanner
    {
        /// <param name="inputs">追加しようとしている曲。</param>
        /// <param name="history">履歴。</param>
        /// <param name="currentTracks">現在のプレイリストに入っている曲。キー → プレイリスト名。</param>
        public static List<PlanItem> Plan(
            IEnumerable<InputTrack> inputs,
            HistoryIndex history,
            IDictionary<string, string> currentTracks)
        {
            List<PlanItem> results = new List<PlanItem>();
            Dictionary<string, InputTrack> acceptedInThisRun = new Dictionary<string, InputTrack>();

            foreach (InputTrack input in inputs)
            {
                PlanItem item = new PlanItem { Input = input, Key = UrlKey.From(input.Url) };
                string playlistName;
                InputTrack earlier;

                if (item.Key == null)
                {
                    item.Status = PlanStatus.SkipEmpty;
                }
                else if (UrlKey.IsMalformed(input.Url))
                {
                    item.Status = PlanStatus.SkipInvalid;
                }
                else if (history != null && history.Contains(item.Key))
                {
                    HistoryEntry e = history.Find(item.Key);
                    item.Status = PlanStatus.SkipInHistory;
                    item.Detail = e.recordedAt + " " + e.playlist;
                }
                else if (currentTracks != null && currentTracks.TryGetValue(item.Key, out playlistName))
                {
                    item.Status = PlanStatus.SkipInPlaylist;
                    item.Detail = playlistName;
                }
                else if (acceptedInThisRun.TryGetValue(item.Key, out earlier))
                {
                    item.Status = PlanStatus.SkipDuplicateInInput;
                    item.Detail = earlier.Line > 0 ? earlier.Line.ToString() : "";
                }
                else
                {
                    item.Status = PlanStatus.Add;
                    acceptedInThisRun.Add(item.Key, input);
                }
                results.Add(item);
            }
            return results;
        }
    }
}
