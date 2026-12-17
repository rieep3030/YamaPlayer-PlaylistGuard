using System;
using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    /// <summary>履歴ファイルの中身。JsonUtility で読み書きするため公開フィールドにしている。</summary>
    [Serializable]
    public class HistoryData
    {
        public int version = 1;
        public List<HistoryEntry> entries = new List<HistoryEntry>();
    }

    [Serializable]
    public class HistoryEntry
    {
        /// <summary>重複判定キー（UrlKey.From の戻り値）。</summary>
        public string key;
        public string url;
        public string title;
        /// <summary>追加先（または取り込み元）のプレイリスト名。</summary>
        public string playlist;
        public string playlistId;
        /// <summary>記録日時（UTC、ISO 8601）。</summary>
        public string recordedAt;
        /// <summary>"added"＝このツールで追加 / "imported"＝既存の曲を取り込み。</summary>
        public string source;
    }

    /// <summary>履歴をキーで引けるようにしたもの。</summary>
    public class HistoryIndex
    {
        public const string SourceAdded = "added";
        public const string SourceImported = "imported";

        readonly HistoryData _data;
        readonly Dictionary<string, HistoryEntry> _byKey = new Dictionary<string, HistoryEntry>();

        readonly string _playlistId;

        public HistoryIndex(HistoryData data, string playlistId, string legacyName = null)
        {
            _playlistId = playlistId;
            _data = data ?? new HistoryData();
            if (_data.entries == null) _data.entries = new List<HistoryEntry>();
            foreach (HistoryEntry e in _data.entries)
            {
                if (e == null || string.IsNullOrEmpty(e.key)) continue;
                if (string.IsNullOrEmpty(e.playlistId))
                {
                    if (legacyName == null || e.playlist != legacyName) continue;
                }
                else if (e.playlistId != playlistId) continue;
                if (!_byKey.ContainsKey(e.key)) _byKey.Add(e.key, e);
            }
        }

        public HistoryData Data { get { return _data; } }
        public int Count { get { return _byKey.Count; } }

        public bool Contains(string key)
        {
            return key != null && _byKey.ContainsKey(key);
        }

        public HistoryEntry Find(string key)
        {
            HistoryEntry e;
            return key != null && _byKey.TryGetValue(key, out e) ? e : null;
        }

        /// <summary>未登録なら記録して true を返す。登録済み・キーなしなら何もせず false。</summary>
        public bool Record(string url, string title, string playlist, string source, DateTime utcNow)
        {
            string key = UrlKey.From(url);
            if (key == null || _byKey.ContainsKey(key)) return false;
            HistoryEntry e = new HistoryEntry
            {
                key = key,
                url = url.Trim(),
                title = title ?? "",
                playlist = playlist ?? "",
                playlistId = _playlistId,
                recordedAt = utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                source = source,
            };
            _data.entries.Add(e);
            _byKey.Add(key, e);
            return true;
        }
    }
}
