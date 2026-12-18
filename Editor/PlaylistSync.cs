using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yamadev.YamaStream.Script;
using YamaPlaylistGuard.Core;

namespace YamaPlaylistGuard
{
    // シーンを保存するまでは新規リストに永続 ID がないため、参照を Undo 対象にする。
    internal sealed class PlaylistSync : ScriptableSingleton<PlaylistSync>
    {
        // PlayList コンポーネントが破棄された後も、元のコンテナと保存前の名前を参照できるようにする。
        [Serializable]
        sealed class Anchor
        {
            [SerializeField] PlayListContainer container;
            [SerializeField] string uniqueName;
            [SerializeField] List<PlayList> previous = new List<PlayList>();

            public void Remember(PlayList item)
            {
                container = item.transform.parent.GetComponent<PlayListContainer>();
                PlaylistAccess.CollectPlaylists(container, previous);
                string name = item.PlayListName;
                uniqueName = SyncPlanner.UniqueByName(previous, name, p => p.PlayListName) == item ? name : null;
            }

            public void Recover(ref PlayList item)
            {
                if (item != null || container == null) return;
                var current = new List<PlayList>();
                PlaylistAccess.CollectPlaylists(container, current);
                var replacement = SyncPlanner.Replacement(uniqueName, previous, current,
                    p => p != null, p => p.PlayListName, p => instance.Find(p) != null);
                if (replacement == null)
                {
                    // 後から作成された無関係な同名リストに接続しない。
                    Debug.LogWarning("YamaPlaylistGuard: 元のリストを特定できず、同期を停止しました。リストを選び直して同期を設定してください。", container);
                    container = null;
                    return;
                }
                item = replacement;
                Remember(item);
                Notify(null);
            }
        }

        [Serializable]
        internal class Pair
        {
            public PlayList left, right;
            [SerializeField] Anchor leftAnchor = new Anchor();
            [SerializeField] Anchor rightAnchor = new Anchor();

            public void RecoverEndpoints()
            {
                leftAnchor.Recover(ref left);
                rightAnchor.Recover(ref right);
            }

            [SerializeField] string baseline;
            public bool conflict;

            public PlayList Other(PlayList p) => left == p ? right : left;

            static bool IsPlaylist(PlayList p) =>
                p != null && p.transform.parent != null && p.transform.GetSiblingIndex() > 0 &&
                p.transform.parent.GetComponent<PlayListContainer>() != null;

            public bool Valid => IsPlaylist(left) && IsPlaylist(right)
                && left.transform.parent != right.transform.parent
                && left.gameObject.scene == right.gameObject.scene
                && left.gameObject.scene.isLoaded && !EditorSceneManager.IsPreviewSceneObject(left.gameObject);

            static string Signature(SerializedObject so) =>
                so.FindProperty("tracks").contentHash + ":" + so.FindProperty("YouTubePlayListID").stringValue;

            public void Refresh(PlayList winner = null)
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                RecoverEndpoints();
                if (!Valid) return;
                leftAnchor.Remember(left);
                rightAnchor.Remember(right);
                using (var a = new SerializedObject(left))
                using (var b = new SerializedObject(right))
                {
                    string x = Signature(a), y = Signature(b);
                    var action = SyncPlanner.Decide(conflict ? null : baseline, x, y);
                    if (winner != null && action != SyncAction.Equal) action = winner == left ? SyncAction.CopyLeft : SyncAction.CopyRight;
                    if (action == SyncAction.Conflict)
                    {
                        if (conflict) return;
                        conflict = true;
                        Notify(null);
                        Debug.LogWarning("YamaPlaylistGuard: 両方の内容が異なるため同期を停止しました。プレイリスト編集で使う内容を選択してください。", left);
                        return;
                    }
                    if (action != SyncAction.Equal)
                    {
                        bool fromLeft = action == SyncAction.CopyLeft;
                        var target = fromLeft ? b : a;
                        PlaylistAccess.CopyContents(fromLeft ? a : b, target);
                        // 自動反映を別の Undo 操作にすると元の編集を取り消せなくなる。
                        if (winner == null) target.ApplyModifiedPropertiesWithoutUndo();
                        else target.ApplyModifiedProperties();
                        EditorSceneManager.MarkSceneDirty(left.gameObject.scene);
                        Notify(fromLeft ? right : left);
                    }
                    if (conflict) Notify(null);
                    baseline = action == SyncAction.CopyRight ? y : x;
                    conflict = false;
                }
            }
        }

        [SerializeField] List<Pair> pairs = new List<Pair>();
        [SerializeField] List<int> loaded = new List<int>();
        static double nextCheck;
        internal static event Action<PlayList> Changed;
        static void Notify(PlayList updated) => Changed?.Invoke(updated);

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            EditorApplication.update += UpdatePairs;
            Undo.undoRedoPerformed += () =>
            {
                nextCheck = 0;
                Notify(null);
            };
            EditorSceneManager.sceneOpened += (scene, mode) => instance.Load(scene);
            EditorSceneManager.sceneClosed += scene =>
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                    foreach (var pair in instance.pairs) pair.RecoverEndpoints();
                instance.loaded.Remove(scene.handle);
                instance.pairs.RemoveAll(p => p.left == null || p.right == null || p.left.gameObject.scene == scene);
            };
            EditorSceneManager.sceneSaving += (scene, path) =>
            {
                instance.Load(scene);
                instance.RefreshAll();
            };
            EditorSceneManager.sceneSaved += scene =>
            {
                if (instance.loaded.Contains(scene.handle) && !EditorApplication.isPlayingOrWillChangePlaymode)
                    PlaylistSyncStore.instance.Persist(scene, instance.pairs);
            };
            EditorApplication.delayCall += LoadScenes;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode) LoadScenes();
            };
        }

        static void LoadScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++) instance.Load(SceneManager.GetSceneAt(i));
            instance.RefreshAll();
        }

        void Load(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(scene) || loaded.Contains(scene.handle)) return;
            loaded.Add(scene.handle);
            PlaylistSyncStore.instance.Restore(scene, this);
        }

        static void UpdatePairs()
        {
            if (EditorApplication.timeSinceStartup < nextCheck || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            nextCheck = EditorApplication.timeSinceStartup + 0.4;
            instance.RefreshAll();
        }

        void RefreshAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var pair in pairs) pair.Refresh();
        }

        internal Pair Find(PlayList p) => p == null ? null : pairs.Find(pair => pair.left == p || pair.right == p);

        internal void Restore(PlayList left, PlayList right)
        {
            if (Find(left) != null || Find(right) != null) return;
            var pair = new Pair { left = left, right = right };
            pairs.Add(pair);
            pair.Refresh();
        }

        internal void Connect(PlayList left, PlayList right)
        {
            Load(left.gameObject.scene);
            foreach (var existing in pairs) existing.RecoverEndpoints();
            var pair = new Pair { left = left, right = right };
            if (!pair.Valid || Find(left) != null || Find(right) != null)
                throw new InvalidOperationException("同期先を選び直してください。");
            Undo.RegisterCompleteObjectUndo(this, "YamaPlaylistGuard: 双方向同期を開始");
            pair.Refresh(left);
            pairs.Add(pair);
            EditorSceneManager.MarkSceneDirty(left.gameObject.scene);
        }

        internal void Disconnect(PlayList source)
        {
            Undo.RegisterCompleteObjectUndo(this, "YamaPlaylistGuard: 同期解除");
            pairs.Remove(Find(source));
            EditorSceneManager.MarkSceneDirty(source.gameObject.scene);
        }
    }
}
