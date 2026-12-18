using System;
using System.Collections.Generic;
using System.Globalization;

namespace YamaPlaylistGuard.Core
{
    /// <summary>履歴ファイルの中身。JsonUtility で読み書きするため公開フィールドにしている。</summary>
    [Serializable]
    public class HistoryData
    {
        public int version = 1;
        public List<HistoryEntry> entries = new List<HistoryEntry>();

        /// <summary>
        /// 同じプレイリスト ID・同じキーの要素がまだなければ追加する。追加した件数を返す。
        /// 保存に失敗した記録を、読み直した最新の履歴に戻すために使う。
        /// </summary>
        public int AddMissing(IEnumerable<HistoryEntry> pending)
        {
            if (entries == null) entries = new List<HistoryEntry>();
            if (pending == null) return 0;
            var existing = new HashSet<string>();
            foreach (HistoryEntry e in entries)
            {
                if (e != null) existing.Add(e.playlistId + "\n" + HistoryIndex.KeyOf(e));
            }
            int added = 0;
            foreach (HistoryEntry p in pending)
            {
                if (p == null || HistoryIndex.KeyOf(p) == null) continue;
                if (!existing.Add(p.playlistId + "\n" + HistoryIndex.KeyOf(p))) continue;
                entries.Add(p);
                added++;
            }
            return added;
        }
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
        /// <summary>別のプレイリストから移動してきた曲。</summary>
        public const string SourceMoved = "moved";

        readonly HistoryData _data;
        readonly Dictionary<string, HistoryEntry> _byKey = new Dictionary<string, HistoryEntry>();

        readonly string _playlistId;
        readonly string _legacyName;

        public HistoryIndex(HistoryData data, string playlistId, string legacyName = null)
        {
            _playlistId = playlistId;
            _legacyName = legacyName;
            _data = data ?? new HistoryData();
            if (_data.entries == null) _data.entries = new List<HistoryEntry>();
            foreach (HistoryEntry e in _data.entries)
            {
                // 判定規則が変わっても古い履歴が一致するよう、URL があればキーを作り直す（次の保存で書き戻される）。
                if (e != null) e.key = KeyOf(e);
                if (!Matches(e)) continue;
                if (!_byKey.ContainsKey(e.key)) _byKey.Add(e.key, e);
            }
        }

        /// <summary>要素の重複判定キー。URL があれば現在の規則で作り、なければ保存済みのキーを使う。</summary>
        public static string KeyOf(HistoryEntry entry)
        {
            if (entry == null) return null;
            string fromUrl = UrlKey.From(entry.url);
            return fromUrl ?? (string.IsNullOrEmpty(entry.key) ? null : entry.key);
        }

        bool Matches(HistoryEntry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.key)) return false;
            return string.IsNullOrEmpty(entry.playlistId)
                ? _legacyName != null && entry.playlist == _legacyName
                : entry.playlistId == _playlistId;
        }

        public bool IncludesLegacy => _data.entries.Exists(e => Matches(e) && string.IsNullOrEmpty(e.playlistId));

        // 保存が成功するまで元の履歴は変更しない。
        public HistoryIndex WithoutCurrentPlaylist()
        {
            var remaining = new HistoryData
            {
                version = _data.version,
                entries = _data.entries.FindAll(e => !Matches(e))
            };
            return new HistoryIndex(remaining, _playlistId, _legacyName);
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
                url = UrlKey.Clean(url),
                title = title ?? "",
                playlist = playlist ?? "",
                playlistId = _playlistId,
                recordedAt = utcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                source = source,
            };
            _data.entries.Add(e);
            _byKey.Add(key, e);
            return true;
        }
    }
}
