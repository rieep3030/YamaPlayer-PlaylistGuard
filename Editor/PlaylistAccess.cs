using System.Collections.Generic;
using UnityEditor;
using Yamadev.YamaStream;
using Yamadev.YamaStream.Script;
using YamaPlaylistGuard.Core;

namespace YamaPlaylistGuard
{
    /// <summary>
    /// YamaPlayer 1.5.22 のプレイリストを読み書きする。
    /// 構造は YamaPlayer 1.5.22 に合わせている：
    ///   PlayListContainer の子（2番目以降）に PlayList コンポーネント（Editor/Playlist/PlaylistUtils.cs:24-26）
    ///   PlayList の [SerializeField] PlaylistTrack[] tracks（Runtime/Internal/Scripts/PlayList.cs:19）
    ///   書き込みは SerializedObject 経由（Editor/Playlist/PlaylistEditor.cs:324-336 と同じ方法）
    /// </summary>
    public static class PlaylistAccess
    {
        public static List<PlayList> GetPlaylists(YamaPlayer player)
        {
            List<PlayList> results = new List<PlayList>();
            if (player == null) return results;
            PlayListContainer container = player.GetComponentInChildren<PlayListContainer>(true);
            if (container == null) return results;
            for (int i = 1; i < container.transform.childCount; i++)
            {
                PlayList li = container.transform.GetChild(i).GetComponent<PlayList>();
                if (li != null) results.Add(li);
            }
            return results;
        }

        /// <summary>全プレイリストの曲の重複判定キー → 最初に見つかったプレイリスト名。</summary>
        public static Dictionary<string, string> ReadTrackKeys(IEnumerable<PlayList> playlists)
        {
            Dictionary<string, string> results = new Dictionary<string, string>();
            foreach (PlayList li in playlists)
            {
                if (li == null || li.Tracks == null) continue;
                foreach (PlaylistTrack track in li.Tracks)
                {
                    if (track == null) continue;
                    string key = UrlKey.From(track.Url);
                    if (key != null && !results.ContainsKey(key)) results.Add(key, li.PlayListName);
                }
            }
            return results;
        }

        /// <summary>曲をプレイリストの末尾に追加する。Undo で取り消せる。</summary>
        public static void AppendTracks(PlayList target, IList<InputTrack> tracks, VideoPlayerType mode)
        {
            if (target == null || tracks.Count == 0) return;
            SerializedObject so = new SerializedObject(target);
            SerializedProperty array = so.FindProperty("tracks");
            int start = array.arraySize;
            array.arraySize = start + tracks.Count;
            for (int i = 0; i < tracks.Count; i++)
            {
                SerializedProperty element = array.GetArrayElementAtIndex(start + i);
                element.FindPropertyRelative("Mode").intValue = (int)mode;
                element.FindPropertyRelative("Title").stringValue = tracks[i].Title ?? "";
                element.FindPropertyRelative("Url").stringValue = tracks[i].Url.Trim();
                element.FindPropertyRelative("Clip").objectReferenceValue = null;
            }
            Undo.SetCurrentGroupName("YamaPlaylistGuard: 曲を追加");
            so.ApplyModifiedProperties();
        }
    }
}
