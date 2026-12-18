using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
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

        public static PlayList CreatePlaylist(PlayListContainer container, string name)
        {
            const string action = "YamaPlaylistGuard: プレイリスト作成";
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(action);
            try
            {
                var obj = new GameObject(name);
                Undo.RegisterCreatedObjectUndo(obj, action);
                Undo.SetTransformParent(obj.transform, container.transform, action);
                GameObjectUtility.EnsureUniqueNameForSibling(obj);
                var playlist = Undo.AddComponent<PlayList>(obj);
                using (var so = new SerializedObject(playlist))
                {
                    so.FindProperty("playListName").stringValue = name;
                    so.FindProperty("YouTubePlayListID").stringValue = "";
                    so.FindProperty("tracks").arraySize = 0;
                    so.ApplyModifiedProperties();
                }
                Undo.CollapseUndoOperations(group);
                return playlist;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        /// <summary>追加先の曲の重複判定キー → プレイリスト名。</summary>
        public static Dictionary<string, string> ReadTrackKeys(PlayList target)
        {
            var results = new Dictionary<string, string>();
            if (target.Tracks == null) return results;
            foreach (PlaylistTrack track in target.Tracks)
            {
                if (track == null) continue;
                string key = UrlKey.From(track.Url);
                if (key != null) results[key] = target.PlayListName;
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
                element.FindPropertyRelative("Url").stringValue = UrlKey.Clean(tracks[i].Url);
                element.FindPropertyRelative("Clip").objectReferenceValue = null;
            }
            Undo.SetCurrentGroupName("YamaPlaylistGuard: 曲を追加");
            so.ApplyModifiedProperties();
        }
    }
}
