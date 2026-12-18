namespace YamaPlaylistGuard.Core
{
    public enum SyncAction { Equal, CopyLeft, CopyRight, Conflict }

    public static class SyncPlanner
    {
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
