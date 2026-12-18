using System;
using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    public enum SyncAction { Equal, CopyLeft, CopyRight, Conflict }

    public static class SyncPlanner
    {
        // 本体の保存ではリストが全件作り直される。一部だけの削除や同名の別リストには追従しない。
        public static T Replacement<T>(string uniqueName, IList<T> previous, IList<T> current,
            Func<T, bool> alive, Func<T, string> nameOf, Func<T, bool> linked) where T : class
        {
            if (string.IsNullOrWhiteSpace(uniqueName) || previous.Count == 0) return null;
            for (int i = 0; i < previous.Count; i++)
                if (alive(previous[i])) return null;

            T match = UniqueByName(current, uniqueName, nameOf);
            return match != null && !linked(match) ? match : null;
        }

        public static T UniqueByName<T>(IList<T> items, string name, Func<T, string> nameOf) where T : class
        {
            T match = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (nameOf(items[i]) != name) continue;
                if (match != null) return null;
                match = items[i];
            }
            return match;
        }

        // 最後に一致した時点と比較する。再読み込み直後など、基準がない場合は推測しない。
        public static SyncAction Decide(string baseline, string left, string right)
        {
            if (left == right) return SyncAction.Equal;
            if (baseline == null) return SyncAction.Conflict;
            if (right == baseline) return SyncAction.CopyLeft;
            if (left == baseline) return SyncAction.CopyRight;
            return SyncAction.Conflict;
        }
    }
}
