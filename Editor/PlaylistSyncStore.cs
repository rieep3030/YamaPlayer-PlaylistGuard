using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yamadev.YamaStream.Script;

namespace YamaPlaylistGuard
{
    // シーン保存後に確定した ID のみをプロジェクトに保存する。
    [FilePath("ProjectSettings/YamaPlaylistGuardSync.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class PlaylistSyncStore : ScriptableSingleton<PlaylistSyncStore>
    {
        [Serializable]
        class Entry
        {
            public string scene, left, right;
        }

        [SerializeField] List<Entry> entries = new List<Entry>();

        static PlayList Resolve(string value)
        {
            return GlobalObjectId.TryParse(value, out var id)
                ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as PlayList : null;
        }

        internal void Restore(Scene scene, PlaylistSync sync)
        {
            if (string.IsNullOrEmpty(scene.path)) return;
            string guid = AssetDatabase.AssetPathToGUID(scene.path);
            foreach (var entry in entries)
            {
                if (entry.scene != guid) continue;
                var left = Resolve(entry.left);
                var right = Resolve(entry.right);
                if (left != null && right != null && left.gameObject.scene == scene && right.gameObject.scene == scene)
                    sync.Restore(left, right);
            }
        }

        internal void Persist(Scene scene, List<PlaylistSync.Pair> pairs)
        {
            string guid = AssetDatabase.AssetPathToGUID(scene.path);
            if (string.IsNullOrEmpty(guid)) return;
            var updated = new List<Entry>();
            foreach (var pair in pairs)
            {
                pair.RecoverEndpoints();
                if (!pair.Valid || pair.left.gameObject.scene != scene) continue;
                var left = GlobalObjectId.GetGlobalObjectIdSlow(pair.left);
                var right = GlobalObjectId.GetGlobalObjectIdSlow(pair.right);
                if (left.targetObjectId == 0 || right.targetObjectId == 0)
                {
                    Debug.LogError("YamaPlaylistGuard: 同期設定を保存できません。シーンをもう一度保存してください。");
                    return;
                }
                updated.Add(new Entry { scene = guid, left = left.ToString(), right = right.ToString() });
            }
            if (entries.RemoveAll(e => e.scene == guid) == 0 && updated.Count == 0) return;
            entries.AddRange(updated);
            Save(true);
        }
    }
}
