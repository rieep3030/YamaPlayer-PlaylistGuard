using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    /// <summary>移動元の曲（表示・判定に必要な情報だけ）。</summary>
    public class SourceTrack
    {
        public string Url;
        public string Title;
        /// <summary>Clip（ローカルの動画アセットなど）を識別する文字列。Clip がなければ null か空文字。</summary>
        public string ClipKey;
    }

    /// <summary>移動の判定結果。</summary>
    public class MovePlan
    {
        /// <summary>移動する曲の、移動元での位置（昇順）。</summary>
        public List<int> MoveIndices = new List<int>();
        /// <summary>選んだ全曲の判定。Input.Line は移動元での位置 + 1。</summary>
        public List<PlanItem> Items = new List<PlanItem>();
    }

    /// <summary>
    /// 選んだ曲を別のプレイリストへ移すかどうかを決める。
    /// 判定は追加と同じ（AddPlanner）で、移動先の履歴と移動先に入っている曲を使う。
    /// 移動できない曲は移動元に残す。
    /// URL がなく Clip を持つ曲（LocalFile など）は Clip で判定する：移動先に同じ Clip があれば残し、なければ移動する。
    /// Clip の曲は履歴を使わない（履歴は URL で照合するため）。
    /// </summary>
    public static class MovePlanner
    {
        /// <param name="sourceTracks">移動元の全曲（位置どおり）。</param>
        /// <param name="selected">選んだ曲の位置。順不同・重複・範囲外を含んでもよい。</param>
        /// <param name="destinationHistory">移動先の履歴。</param>
        /// <param name="destinationTracks">移動先に入っている曲。キー → プレイリスト名。</param>
        /// <param name="destinationClips">移動先に入っている曲の ClipKey。null なら空とみなす。</param>
        /// <param name="destinationName">移動先のプレイリスト名（Clip が重複したときの補足に使う）。</param>
        public static MovePlan Plan(
            IList<SourceTrack> sourceTracks,
            IEnumerable<int> selected,
            HistoryIndex destinationHistory,
            IDictionary<string, string> destinationTracks,
            ICollection<string> destinationClips = null,
            string destinationName = "")
        {
            var plan = new MovePlan();
            if (sourceTracks == null || selected == null) return plan;

            var indices = new SortedSet<int>();
            foreach (int i in selected)
            {
                if (i >= 0 && i < sourceTracks.Count) indices.Add(i);
            }

            var inputs = new List<InputTrack>();
            foreach (int i in indices)
            {
                SourceTrack t = sourceTracks[i] ?? new SourceTrack();
                // URL は移動元のまま保持する（移動では書き換えない）。
                inputs.Add(new InputTrack { Url = t.Url ?? "", Title = t.Title ?? "", Line = i + 1, TitleEdited = true });
            }

            plan.Items = AddPlanner.Plan(inputs, destinationHistory, destinationTracks);

            // URL のない曲は Clip で判定し直す。
            var acceptedClips = new Dictionary<string, int>();
            foreach (PlanItem item in plan.Items)
            {
                if (item.Status != PlanStatus.SkipEmpty) continue;
                string clip = (sourceTracks[item.Input.Line - 1] ?? new SourceTrack()).ClipKey;
                if (string.IsNullOrEmpty(clip)) continue;
                int earlierLine;
                if (destinationClips != null && destinationClips.Contains(clip))
                {
                    item.Status = PlanStatus.SkipClipInPlaylist;
                    item.Detail = destinationName ?? "";
                }
                else if (acceptedClips.TryGetValue(clip, out earlierLine))
                {
                    item.Status = PlanStatus.SkipDuplicateInInput;
                    item.Detail = earlierLine.ToString();
                }
                else
                {
                    item.Status = PlanStatus.Add;
                    acceptedClips.Add(clip, item.Input.Line);
                }
            }

            foreach (PlanItem item in plan.Items)
            {
                if (item.Status == PlanStatus.Add) plan.MoveIndices.Add(item.Input.Line - 1);
            }
            return plan;
        }
    }

    /// <summary>親オブジェクトの子の並び順を決める。</summary>
    public static class ChildOrder
    {
        /// <summary>
        /// children のうち reordered に含まれる要素が占めていた位置に、reordered の順で要素を入れ直した全体の並びを返す。
        /// reordered に含まれない子（テンプレートなど）の位置は変えない。
        /// 返した並びの先頭から順に SetSiblingIndex(0, 1, 2, …) すると、その並びになる。
        /// </summary>
        public static List<T> Arrange<T>(IList<T> children, IList<T> reordered) where T : class
        {
            var result = new List<T>(children);
            var slots = new List<int>();
            for (int i = 0; i < children.Count; i++)
            {
                if (reordered.Contains(children[i])) slots.Add(i);
            }
            if (slots.Count != reordered.Count) return result; // 一致しなければ変更しない
            for (int k = 0; k < slots.Count; k++) result[slots[k]] = reordered[k];
            return result;
        }
    }
}
