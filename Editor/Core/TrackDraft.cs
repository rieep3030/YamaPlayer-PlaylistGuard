using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    // 入力内容と非同期取得の世代を行ごとに保持する。
    public class TrackDraft
    {
        public string Url { get; private set; } = "";
        public string Title { get; private set; } = "";
        public int Revision { get; private set; }
        public bool Edited { get; private set; }

        /// <summary>空白・ゼロ幅文字以外の入力があれば true。</summary>
        public bool HasUrl => UrlKey.Clean(Url).Length != 0;

        public bool NeedsNextRow(int previousRevision)
        {
            return Revision != previousRevision && HasUrl;
        }

        public void ChangeUrl(string url)
        {
            Revision++;
            Url = url;
            Title = "";
            Edited = false;
        }

        public void EditTitle(string title)
        {
            Title = title;
            Edited = true;
        }

        public bool ApplyTitle(int revision, string title)
        {
            if (revision != Revision || Edited) return false;
            Title = title ?? "";
            return true;
        }

        public InputTrack Snapshot(int line)
        {
            return new InputTrack { Url = UrlKey.ToStoredUrl(Url), Title = Title.Trim(), Line = line, TitleEdited = Edited };
        }

        public static List<InputTrack> Collect(IEnumerable<TrackDraft> rows)
        {
            var inputs = new List<InputTrack>();
            int line = 0;
            foreach (var row in rows)
            {
                line++;
                if (row.HasUrl) inputs.Add(row.Snapshot(line));
            }
            return inputs;
        }
    }
}
