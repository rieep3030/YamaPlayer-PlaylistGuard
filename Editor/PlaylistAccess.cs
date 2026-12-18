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
            var results = new List<PlayList>();
            if (player != null) CollectPlaylists(player.GetComponentInChildren<PlayListContainer>(true), results);
            return results;
        }

        internal static void CollectPlaylists(PlayListContainer container, List<PlayList> results)
        {
            results.Clear();
            if (container == null) return;
            for (int i = 1; i < container.transform.childCount; i++)
            {
                PlayList li = container.transform.GetChild(i).GetComponent<PlayList>();
                if (li != null) results.Add(li);
            }
        }

        public static PlayList CreatePlaylist(PlayListContainer container, string name)
        {
            return CreatePlaylist(container, name, null);
        }

        internal static void CopyContents(SerializedObject src, SerializedObject dst)
        {
            dst.CopyFromSerializedProperty(src.FindProperty("YouTubePlayListID"));
            dst.CopyFromSerializedProperty(src.FindProperty("tracks"));
        }

        internal static PlayList CreatePlaylist(PlayListContainer container, string name, PlayList source, bool sync = false)
        {
            string action = source == null ? "YamaPlaylistGuard: プレイリスト作成" : "YamaPlaylistGuard: プレイリストをコピー";
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(action);
            try
            {
                var obj = new GameObject(name);
                Undo.RegisterCreatedObjectUndo(obj, action);
                if (obj.scene != container.gameObject.scene)
                    Undo.MoveGameObjectToScene(obj, container.gameObject.scene, action);
                Undo.SetTransformParent(obj.transform, container.transform, action);
                GameObjectUtility.EnsureUniqueNameForSibling(obj);
                var playlist = Undo.AddComponent<PlayList>(obj);
                using (var so = new SerializedObject(playlist))
                {
                    so.FindProperty("playListName").stringValue = name;
                    if (source == null)
                    {
                        so.FindProperty("YouTubePlayListID").stringValue = "";
                        so.FindProperty("tracks").arraySize = 0;
                    }
                    else
                    {
                        // 曲配列は Clip 参照も含めて複製し、プレイヤー固有の参照は持ち込まない。
                        using (var src = new SerializedObject(source))
                            CopyContents(src, so);
                        Undo.RecordObject(obj, action);
                        obj.SetActive(source.gameObject.activeSelf);
                    }
                    so.ApplyModifiedProperties();
                }
                if (sync) PlaylistSync.instance.Connect(source, playlist);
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

        /// <summary>
        /// プレイリストを newOrder の順に並べ替える。PlayList を持たない子（先頭のテンプレートなど）の位置は変えない。
        /// 子の順番を変えるだけなので、プレイリストのオブジェクト ID（履歴の照合先）は変わらない。Undo で取り消せる。
        /// </summary>
        public static void ReorderPlaylists(PlayListContainer container, IList<PlayList> newOrder)
        {
            if (container == null || newOrder == null) return;
            Transform parent = container.transform;
            var children = new List<Transform>();
            for (int i = 0; i < parent.childCount; i++) children.Add(parent.GetChild(i));
            var reordered = new List<Transform>();
            foreach (PlayList p in newOrder)
            {
                if (p == null || p.transform.parent != parent) return; // 状態が変わっていたら何もしない
                reordered.Add(p.transform);
            }
            List<Transform> arranged = ChildOrder.Arrange(children, reordered);
            Undo.RegisterChildrenOrderUndo(parent, "YamaPlaylistGuard: プレイリストの並べ替え");
            for (int i = 0; i < arranged.Count; i++) arranged[i].SetSiblingIndex(i);
        }

        /// <summary>
        /// source の曲（indices の位置）を dest の末尾へ移し、source から消す。
        /// プレイヤー種別・タイトル・URL・Clip はそのまま写す。1 回の Undo でまとめて取り消せる。
        /// </summary>
        public static void MoveTracks(PlayList source, IList<int> indices, PlayList dest)
        {
            if (source == null || dest == null || source == dest || indices == null || indices.Count == 0) return;
            const string action = "YamaPlaylistGuard: 曲を移動";
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(action);
            using (var src = new SerializedObject(source))
            using (var dst = new SerializedObject(dest))
            {
                SerializedProperty from = src.FindProperty("tracks");
                SerializedProperty to = dst.FindProperty("tracks");
                var sorted = new List<int>(new SortedSet<int>(indices)); // 昇順・重複なし
                int start = to.arraySize;
                to.arraySize = start + sorted.Count;
                for (int k = 0; k < sorted.Count; k++)
                {
                    SerializedProperty a = from.GetArrayElementAtIndex(sorted[k]);
                    SerializedProperty b = to.GetArrayElementAtIndex(start + k);
                    b.FindPropertyRelative("Mode").intValue = a.FindPropertyRelative("Mode").intValue;
                    b.FindPropertyRelative("Title").stringValue = a.FindPropertyRelative("Title").stringValue;
                    b.FindPropertyRelative("Url").stringValue = a.FindPropertyRelative("Url").stringValue;
                    b.FindPropertyRelative("Clip").objectReferenceValue = a.FindPropertyRelative("Clip").objectReferenceValue;
                }
                for (int k = sorted.Count - 1; k >= 0; k--) from.DeleteArrayElementAtIndex(sorted[k]);
                dst.ApplyModifiedProperties();
                src.ApplyModifiedProperties();
            }
            Undo.CollapseUndoOperations(group);
        }

        /// <summary>target の曲（indices の位置）を削除する。Undo で取り消せる。履歴には触れない。</summary>
        public static void RemoveTracks(PlayList target, IList<int> indices)
        {
            if (target == null || indices == null || indices.Count == 0) return;
            using (var so = new SerializedObject(target))
            {
                SerializedProperty array = so.FindProperty("tracks");
                var sorted = new List<int>(new SortedSet<int>(indices)); // 昇順・重複なし
                for (int k = sorted.Count - 1; k >= 0; k--)
                {
                    if (sorted[k] >= 0 && sorted[k] < array.arraySize) array.DeleteArrayElementAtIndex(sorted[k]);
                }
                Undo.SetCurrentGroupName("YamaPlaylistGuard: 曲を削除");
                so.ApplyModifiedProperties();
            }
        }
    }
}
