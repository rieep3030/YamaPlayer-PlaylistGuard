using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Yamadev.YamaStream.Script;
using YamaPlaylistGuard.Core;

namespace YamaPlaylistGuard
{
    // 「プレイリスト編集」タブ：プレイリストの並べ替え、曲の並べ替え・移動・削除。
    public partial class YamaPlaylistGuardWindow
    {
        readonly List<PlayList> _playlistOrder = new List<PlayList>();
        ReorderableList _playlistOrderList;

        PlayList _trackTarget;
        SerializedObject _trackObject;
        ReorderableList _trackList;
        // 移動先は参照で持つ（番号で持つと、プレイリストの並べ替え後に別のリストを指すため）。
        PlayList _moveDestination;

        string EditBlockReason()
        {
            if (EditorApplication.isPlaying)
                return "Play Mode 中は編集できません。Play Mode を終了してください（終了すると変更が消えるため）。";
            if (_player != null && EditorUtility.IsPersistent(_player))
                return PersistentPlayerMessage;
            return null;
        }

        void DrawEditTab()
        {
            if (_player == null) return;
            var playlists = PlaylistAccess.GetPlaylists(_player);
            string block = EditBlockReason();
            if (block != null) EditorGUILayout.HelpBox(block, MessageType.Warning);
            using (new EditorGUI.DisabledScope(block != null))
            {
                DrawPlaylistOrder(playlists);
                EditorGUILayout.Space();
                DrawTrackList(playlists);
            }
        }

        // ------------------------------------------------------ プレイリストの並べ替え

        void DrawPlaylistOrder(List<PlayList> playlists)
        {
            // Hierarchy での変更や Undo で並びが変わったら作り直す。
            if (_playlistOrderList == null || !_playlistOrder.SequenceEqual(playlists))
            {
                _playlistOrder.Clear();
                _playlistOrder.AddRange(playlists);
                _playlistOrderList = new ReorderableList(_playlistOrder, typeof(PlayList), true, true, false, false)
                {
                    drawHeaderCallback = rect => EditorGUI.LabelField(rect, "プレイリストの順番（ドラッグで並べ替え・クリックで選択）", EditorStyles.boldLabel),
                    drawElementCallback = (rect, index, active, focused) =>
                    {
                        PlayList p = _playlistOrder[index];
                        if (p == null) return;
                        string label = (index + 1) + ". " + p.PlayListName + " (" + (p.Tracks != null ? p.Tracks.Length : 0) + ")" +
                                       (p.gameObject.activeSelf ? "" : " [非アクティブ]");
                        EditorGUI.LabelField(rect, label, p == _selected ? EditorStyles.boldLabel : EditorStyles.label);
                    },
                    onSelectCallback = list =>
                    {
                        if (list.index < 0 || list.index >= _playlistOrder.Count) return;
                        _selected = _playlistOrder[list.index];
                        _selectionMade = true;
                    },
                    onReorderCallback = list => ApplyPlaylistOrder(),
                };
            }
            _playlistOrderList.index = _playlistOrder.IndexOf(_selected);
            _playlistOrderList.DoLayoutList();
        }

        void ApplyPlaylistOrder()
        {
            GUI.FocusControl(null);
            var container = _player != null ? _player.GetComponentInChildren<PlayListContainer>(true) : null;
            PlaylistAccess.ReorderPlaylists(container, _playlistOrder);
            _resultSummary = "プレイリストの順番を変更しました。Undo（Ctrl+Z）で取り消せます。シーンの保存を忘れないでください。";
            _resultLines = new List<string>();
            _playlistOrderList = null; // 実際の並びから作り直す
        }

        // ------------------------------------------------------ 曲の一覧

        void DrawTrackList(List<PlayList> playlists)
        {
            PlayList target = _target;
            if (target == null)
            {
                EditorGUILayout.HelpBox("曲を編集するプレイリストを選んでください。", MessageType.Info);
                return;
            }
            if (_trackObject == null || _trackTarget != target || _trackObject.targetObject == null)
                BuildTrackList(target);

            _trackObject.Update();
            _trackList.DoLayoutList();
            _trackObject.ApplyModifiedProperties();

            List<int> selected = SelectedTrackIndices();
            EditorGUILayout.LabelField("選択中", selected.Count + " 曲（Ctrl / Shift + クリックで複数選択）");

            var others = playlists.Where(p => p != target).ToList();
            // 見つからなくなった移動先（削除・移動元と同じになった・別のプレイヤーに切り替えた等）は未選択に戻す。
            // 候補が 0 件のときも戻すため、件数による分岐の前で行う。
            if (!others.Contains(_moveDestination)) _moveDestination = null;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (others.Count == 0)
                {
                    EditorGUILayout.LabelField("移動先", "ほかのプレイリストがありません");
                }
                else
                {
                    var names = new List<string> { "（移動先を選んでください）" };
                    names.AddRange(others.Select(p => (others.IndexOf(p) + 1) + ". " + p.PlayListName + " (" + (p.Tracks != null ? p.Tracks.Length : 0) + ")"));
                    int chosen = EditorGUILayout.Popup("移動先", others.IndexOf(_moveDestination) + 1, names.ToArray());
                    _moveDestination = chosen > 0 ? others[chosen - 1] : null;
                }
                using (new EditorGUI.DisabledScope(selected.Count == 0 || _moveDestination == null))
                {
                    if (GUILayout.Button("選択した曲を移動", GUILayout.ExpandWidth(false)))
                        MoveSelectedTracks(target, _moveDestination, selected, playlists);
                }
            }
            using (new EditorGUI.DisabledScope(selected.Count == 0))
            {
                Color previous = GUI.backgroundColor;
                GUI.backgroundColor = new Color(1f, 0.65f, 0.65f);
                bool remove = GUILayout.Button("選択した曲を削除");
                GUI.backgroundColor = previous;
                if (remove) RemoveSelectedTracks(target, selected);
            }
        }

        void BuildTrackList(PlayList target)
        {
            _trackTarget = target;
            _trackObject = new SerializedObject(target);
            SerializedProperty tracks = _trackObject.FindProperty("tracks");
            _trackList = new ReorderableList(_trackObject, tracks, true, true, false, false)
            {
                multiSelect = true,
                elementHeight = EditorGUIUtility.singleLineHeight * 2 + 6,
                drawHeaderCallback = rect =>
                    EditorGUI.LabelField(rect, "「" + _trackTarget.PlayListName + "」の曲（ドラッグで並べ替え）", EditorStyles.boldLabel),
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty element = tracks.GetArrayElementAtIndex(index);
                    string title = element.FindPropertyRelative("Title").stringValue;
                    string url = element.FindPropertyRelative("Url").stringValue;
                    var line = new Rect(rect.x, rect.y + 2, rect.width, EditorGUIUtility.singleLineHeight);
                    EditorGUI.LabelField(line, (index + 1) + ". " + (string.IsNullOrEmpty(title) ? "（タイトルなし）" : title));
                    line.y += EditorGUIUtility.singleLineHeight + 2;
                    EditorGUI.LabelField(line, url, EditorStyles.miniLabel);
                },
                onReorderCallback = list =>
                {
                    Undo.SetCurrentGroupName("YamaPlaylistGuard: 曲の並べ替え");
                    _resultSummary = "曲の順番を変更しました。Undo（Ctrl+Z）で取り消せます。シーンの保存を忘れないでください。";
                    _resultLines = new List<string>();
                },
            };
        }

        List<int> SelectedTrackIndices()
        {
            if (_trackList == null) return new List<int>();
            int count = _trackList.serializedProperty.arraySize;
            return _trackList.selectedIndices.Where(i => i >= 0 && i < count).Distinct().OrderBy(i => i).ToList();
        }

        void ResetTrackList()
        {
            if (_trackList != null) _trackList.ClearSelection();
            _trackObject = null; // 次の描画で作り直す
            GUI.FocusControl(null);
        }

        // ------------------------------------------------------ 移動・削除

        void MoveSelectedTracks(PlayList source, PlayList dest, List<int> indices, List<PlayList> playlists)
        {
            // 表示中のプレイヤーにないプレイリスト（以前のプレイヤーの移動先など）へは移動しない。
            if (EditBlockReason() != null || source == null || dest == null || source == dest || !playlists.Contains(dest)) return;
            string destId = TargetIdOf(dest, out bool temporary);
            if (temporary)
            {
                EditorUtility.DisplayDialog("YamaPlaylistGuard",
                    "移動先「" + dest.PlayListName + "」は未保存のシーン、または保存前のプレイリストです。シーンを保存してから移動してください（保存前の記録は保存後に照合されないため）。", "OK");
                return;
            }

            // 外部での変更を上書きしないよう、最新の履歴ファイルを読み直し、未保存の記録も統合する。
            HistoryData latest = HistoryFile.Load(out string loadError);
            if (latest == null)
            {
                EditorUtility.DisplayDialog("履歴の読み込みに失敗しました", loadError, "OK");
                return;
            }
            latest.AddMissing(_unsaved);
            string destName = dest.PlayListName;
            string destLegacy = playlists.Count(p => p.PlayListName == destName) == 1 ? destName : null;
            var destHistory = new HistoryIndex(latest, destId, destLegacy);

            // 描画中の未適用の変更を反映してから、現在の並びで判定する。
            if (_trackObject != null) _trackObject.ApplyModifiedProperties();
            var sourceTracks = (source.Tracks ?? new PlaylistTrack[0])
                .Select(t => new SourceTrack { Url = t != null ? t.Url : "", Title = t != null ? t.Title : "", ClipKey = t != null ? ClipKeyOf(t.Clip) : null }).ToList();
            var destClips = new HashSet<string>((dest.Tracks ?? new PlaylistTrack[0])
                .Where(t => t != null).Select(t => ClipKeyOf(t.Clip)).Where(k => k != null));
            MovePlan plan = MovePlanner.Plan(sourceTracks, indices, destHistory, PlaylistAccess.ReadTrackKeys(dest), destClips, destName);

            string saveError = null;
            if (plan.MoveIndices.Count > 0)
            {
                PlaylistAccess.MoveTracks(source, plan.MoveIndices, dest);
                DateTime now = DateTime.UtcNow;
                int firstNew = latest.entries.Count;
                int recorded = 0;
                // URL のない曲（Clip の曲）は Record が記録しない。
                foreach (int i in plan.MoveIndices)
                    if (destHistory.Record(sourceTracks[i].Url, sourceTracks[i].Title, destName, HistoryIndex.SourceMoved, now)) recorded++;
                if (recorded > 0 && !SaveHistory(destHistory, firstNew, out saveError, false))
                {
                    EditorUtility.DisplayDialog("YamaPlaylistGuard",
                        "曲は移動しましたが、移動先の履歴を保存できませんでした。記録は保持し、次の保存で再試行します。\n" + saveError, "OK");
                }
            }

            int kept = plan.Items.Count - plan.MoveIndices.Count;
            _resultSummary = "「" + source.PlayListName + "」から「" + destName + "」へ " + plan.MoveIndices.Count + " 曲移動、" + kept + " 曲は移動元に残しました" +
                             (saveError != null ? "（履歴の保存に失敗）" : "") +
                             "。移動は Undo（Ctrl+Z）で取り消せますが、移動先の履歴の記録は残ります。シーンの保存を忘れないでください。";
            _resultLines = new List<string>();
            foreach (PlanItem p in plan.Items.Where(p => p.Status != PlanStatus.Add))
                _resultLines.Add("[移動しない] " + LinePrefix(p.Input) + UrlOrClip(p.Input.Url) + "：" + Describe(p));
            foreach (PlanItem p in plan.Items.Where(p => p.Status == PlanStatus.Add))
                _resultLines.Add("[移動] " + LinePrefix(p.Input) + UrlOrClip(p.Input.Url) + "　" + p.Input.Title);
            ResetTrackList();
        }

        static string UrlOrClip(string url)
        {
            return string.IsNullOrEmpty(url) ? "（URL なし・Clip）" : url;
        }

        // Clip を識別する文字列。Clip がなければ null。履歴の照合（URL）には使わない。
        static string ClipKeyOf(UnityEngine.Object clip)
        {
            return clip != null ? GlobalObjectId.GetGlobalObjectIdSlow(clip).ToString() : null;
        }

        void RemoveSelectedTracks(PlayList target, List<int> indices)
        {
            if (EditBlockReason() != null || target == null || indices.Count == 0) return;
            if (!EditorUtility.DisplayDialog("曲を削除",
                    "「" + target.PlayListName + "」から " + indices.Count + " 曲を削除しますか？\n" +
                    "削除は Undo（Ctrl+Z）で取り消せます。履歴は残るため、削除した曲はこのプレイリストに再び追加できません。",
                    "削除する", "キャンセル"))
                return;
            if (_trackObject != null) _trackObject.ApplyModifiedProperties();
            PlaylistAccess.RemoveTracks(target, indices);
            _resultSummary = "「" + target.PlayListName + "」から " + indices.Count + " 曲を削除しました。Undo（Ctrl+Z）で取り消せます。シーンの保存を忘れないでください。";
            _resultLines = new List<string>();
            ResetTrackList();
        }
    }
}
