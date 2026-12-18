using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using Yamadev.YamaStream;
using UnityEngine;
using Yamadev.YamaStream.Script;
using VideoPlayerType = Yamadev.YamaStream.VideoPlayerType;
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
        int[] _selectionBeforeClick;
        const int MaxEditPreviews = 48;
        readonly Dictionary<string, Thumbnail> _editPreviews = new Dictionary<string, Thumbnail>();
        readonly HashSet<string> _visibleVideoIds = new HashSet<string>();
        // 移動先は参照で持つ（番号で持つと、プレイリストの並べ替え後に別のリストを指すため）。
        PlayList _moveDestination;
        YamaPlayer _copyPlayer;
        PlayList _copySource;
        string _copyName;
        bool _showCopy;
        bool _syncCopy;
        PlayList _syncExisting;

        string EditBlockReason()
        {
            if (EditorApplication.isPlaying)
                return "Play Mode 中は編集できません。Play Mode を終了してください（終了すると変更が消えるため）。";
            if (_player != null && EditorUtility.IsPersistent(_player))
                return PersistentPlayerMessage;
            return null;
        }

        void DrawEditTab(List<PlayList> playlists)
        {
            if (Event.current.type == EventType.Repaint) _visibleVideoIds.Clear();
            if (_player == null) return;
            string block = EditBlockReason();
            if (block != null) EditorGUILayout.HelpBox(block, MessageType.Warning);
            using (new EditorGUI.DisabledScope(block != null))
            {
                DrawPlaylistOrder(playlists);
                if (_target != null && _target == _selected) DrawPlaylistCopy(_target);
                EditorGUILayout.Space();
                DrawTrackList();
            }
        }

        static bool IsScenePlayer(YamaPlayer player)
        {
            return player != null && !EditorUtility.IsPersistent(player) && player.gameObject.scene.isLoaded
                && !EditorSceneManager.IsPreviewSceneObject(player.gameObject)
                && PrefabStageUtility.GetPrefabStage(player.gameObject) == null;
        }

        void DrawPlaylistCopy(PlayList source)
        {
            var sync = PlaylistSync.instance;
            var pair = sync.Find(source);
            if (pair != null)
            {
                var other = pair.Other(source);
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.ObjectField("同期相手", other, typeof(PlayList), true);
                if (!pair.Valid)
                    EditorGUILayout.HelpBox("同期相手が見つからないか、配置が変わったため同期を停止しています。", MessageType.Warning);
                else if (pair.conflict)
                {
                    EditorGUILayout.HelpBox("両側の内容が異なるため同期を停止しています。残す方を選び、もう一方を上書きしてください。", MessageType.Warning);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("このリストを残す")) ResolveConflict(pair, source);
                        if (GUILayout.Button("相手のリストを残す")) ResolveConflict(pair, other);
                    }
                }
                if (GUILayout.Button("同期を解除（両方のリストを残す）"))
                {
                    sync.Disconnect(source);
                    ShowNotification(new GUIContent("同期を解除しました。シーンを保存してください。"));
                    return;
                }
            }

            _showCopy = EditorGUILayout.Foldout(_showCopy, "別の YamaPlayer にコピー・双方向同期", true);
            if (!_showCopy) return;
            if (_copySource != source)
            {
                _copySource = source;
                _copyName = source.PlayListName;
                _syncExisting = null;
            }
            _copyPlayer = (YamaPlayer)EditorGUILayout.ObjectField("コピー先", _copyPlayer, typeof(YamaPlayer), true);
            if (pair == null) _syncCopy = EditorGUILayout.Toggle("双方向同期", _syncCopy);
            bool link = pair == null && _syncCopy;
            var lists = PlaylistAccess.GetPlaylists(_copyPlayer);
            if (link)
            {
                EditorGUILayout.HelpBox("同じシーン内の 2 リストで曲の追加・削除・曲順と YouTube ID を同期します。名前と履歴は個別です。", MessageType.Info);
                var labels = new List<string> { "新規コピーを作成" };
                labels.AddRange(lists.Select((p, i) => (i + 1) + ". " + p.PlayListName + " (" + (p.Tracks?.Length ?? 0) + " 曲)"));
                int index = EditorGUILayout.Popup("同期先", lists.IndexOf(_syncExisting) + 1, labels.ToArray());
                _syncExisting = index > 0 ? lists[index - 1] : null;
            }
            bool existing = link && _syncExisting != null;
            if (!existing) _copyName = EditorGUILayout.TextField("コピー先のリスト名", _copyName);
            string name = existing ? _syncExisting.PlayListName : (_copyName ?? "").Trim();
            var container = _copyPlayer != null ? _copyPlayer.GetComponentInChildren<PlayListContainer>(true) : null;
            string reason = null;
            if (_copyPlayer == null)
                reason = "Hierarchy からコピー先の YamaPlayer を指定してください。";
            else if (!IsScenePlayer(_player) || !IsScenePlayer(_copyPlayer))
                reason = "コピー元とコピー先にはシーン上の YamaPlayer を指定してください。";
            else if (_copyPlayer == _player || (container != null && container.transform == source.transform.parent))
                reason = "別の YamaPlayer を指定してください。";
            else if (container == null || container.transform.childCount == 0)
                reason = "コピー先に標準の PlayListContainer がありません。";
            else if (link && source.gameObject.scene != _copyPlayer.gameObject.scene)
                reason = "双方向同期には同じシーンの YamaPlayer を指定してください。";
            else if (existing && sync.Find(_syncExisting) != null)
                reason = "選択したリストはすでに同期中です。先に同期を解除してください。";
            else if (!existing && name.Length == 0)
                reason = "コピー先のリスト名を入力してください。";
            else if (!existing && lists.Any(p => p.PlayListName == name))
                reason = "コピー先に同名のリストがあります。別の名前を入力してください。";

            if (reason != null)
                EditorGUILayout.HelpBox(reason, _copyPlayer == null ? MessageType.Info : MessageType.Warning);
            using (new EditorGUI.DisabledScope(reason != null || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                string label = existing ? "既存リストと双方向同期を開始" : link ? "全曲コピーして双方向同期を開始" : "「" + source.PlayListName + "」を全曲コピー";
                if (!GUILayout.Button(label)) return;
                if (existing)
                {
                    int choice = EditorUtility.DisplayDialogComplex("最初に使うリストを選択",
                        "選んだ側の全曲と YouTube ID で、もう一方を上書きします。以降はどちらの編集も反映されます。",
                        "コピー元を使う（" + (source.Tracks?.Length ?? 0) + " 曲）", "キャンセル",
                        "コピー先を使う（" + (_syncExisting.Tracks?.Length ?? 0) + " 曲）");
                    if (choice == 1) return;
                    if (choice == 0) sync.Connect(source, _syncExisting);
                    else sync.Connect(_syncExisting, source);
                }
                else PlaylistAccess.CreatePlaylist(container, name, source, link);
                if (link) _showCopy = _syncCopy = false;
                _resultSummary = link ? "双方向同期を開始しました。シーンを保存してください。"
                    : _copyPlayer.name + " に「" + name + "」をコピーしました。コピー先のシーンを保存してください。";
                _resultLines.Clear();
                ShowNotification(new GUIContent(_resultSummary));
            }
        }

        static void ResolveConflict(PlaylistSync.Pair pair, PlayList winner)
        {
            if (EditorUtility.DisplayDialog("同期を再開",
                "「" + winner.PlayListName + "」の全曲と YouTube ID で、もう一方を上書きしますか？", "上書き", "キャンセル"))
            {
                Undo.RegisterCompleteObjectUndo(PlaylistSync.instance, "YamaPlaylistGuard: 同期を再開");
                pair.Refresh(winner);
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

        void DrawTrackList()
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
            // Unity は MouseDown で選択を置き換えるため、押す前の状態を保存し、
            // ドラッグせずに離したときだけ再クリックした 1 行を解除する。
            Event evt = Event.current;
            if (evt.type == EventType.MouseDown)
                _selectionBeforeClick = GUI.enabled && evt.button == 0 && !evt.control && !evt.command && !evt.shift && !evt.alt
                    ? _trackList.selectedIndices.ToArray() : null;
            _trackList.DoLayoutList();
            _trackObject.ApplyModifiedProperties();

            // 画面外の画像を無制限に保持しない。取得中の応答も Release で無効にする。
            if (evt.type == EventType.Repaint && _editPreviews.Count > MaxEditPreviews && _editPreviews.Count > _visibleVideoIds.Count)
            {
                foreach (string id in _editPreviews.Keys.Where(id => !_visibleVideoIds.Contains(id)).ToArray())
                {
                    _editPreviews[id].Release();
                    _editPreviews.Remove(id);
                }
            }
        }

        void ToggleClickedTrack(ReorderableList list)
        {
            int[] before = _selectionBeforeClick;
            _selectionBeforeClick = null;
            int clicked = list.index;
            if (before == null || !before.Contains(clicked)) return;
            list.ClearSelection();
            foreach (int i in before)
                if (i != clicked && i >= 0 && i < list.count) list.Select(i, true);
            Repaint();
        }

        void DrawTrackActions(PlayList target, List<PlayList> playlists)
        {
            List<int> selected = SelectedTrackIndices();
            EditorGUILayout.LabelField(selected.Count + " 曲選択中　再クリックで解除・Ctrl（⌘）/ Shift で複数選択", EditorStyles.miniLabel);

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
                    names.AddRange(others.Select((p, i) => (i + 1) + ". " + p.PlayListName + " (" + (p.Tracks != null ? p.Tracks.Length : 0) + ")"));
                    int chosen = EditorGUILayout.Popup("移動先", others.IndexOf(_moveDestination) + 1, names.ToArray());
                    _moveDestination = chosen > 0 && chosen <= others.Count ? others[chosen - 1] : null;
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
            DisposeTrackList();
            _trackTarget = target;
            _trackObject = new SerializedObject(target);
            SerializedProperty tracks = _trackObject.FindProperty("tracks");
            _trackList = new ReorderableList(_trackObject, tracks, true, true, false, false)
            {
                multiSelect = true,
                elementHeight = 66,
                onMouseDragCallback = list => _selectionBeforeClick = null,
                onMouseUpCallback = ToggleClickedTrack,
                drawHeaderCallback = rect =>
                    EditorGUI.LabelField(rect, "「" + _trackTarget.PlayListName + "」の曲（ドラッグで並べ替え）", EditorStyles.boldLabel),
                drawElementCallback = (rect, index, active, focused) =>
                {
                    // DoLayoutList は画面外の行にもコールバックを呼ぶ。
                    if (Event.current.type != EventType.Repaint || rect.yMax < _editScroll.y ||
                        rect.yMin > _editScroll.y + position.height) return;
                    SerializedProperty element = tracks.GetArrayElementAtIndex(index);
                    string title = element.FindPropertyRelative("Title").stringValue;
                    string url = element.FindPropertyRelative("Url").stringValue;
                    bool local = element.FindPropertyRelative("Mode").intValue == (int)VideoPlayerType.LocalFile;
                    var clip = local ? element.FindPropertyRelative("Clip").objectReferenceValue : null;
                    var preview = new Rect(rect.xMax - 84, rect.y + 3, 80, 60);
                    DrawTrackPreview(preview, local ? null : UrlKey.TryGetYouTubeVideoId(url), clip);
                    var line = new Rect(rect.x, rect.y + 10, Mathf.Max(0, rect.width - 92), EditorGUIUtility.singleLineHeight);
                    EditorGUI.LabelField(line, (index + 1) + ". " + (string.IsNullOrEmpty(title) ? "（タイトルなし）" : title));
                    line.y += line.height + 3;
                    EditorGUI.LabelField(line, local ? (clip != null ? clip.name : "Clip なし") : url, EditorStyles.miniLabel);
                },
                onReorderCallback = list =>
                {
                    Undo.SetCurrentGroupName("YamaPlaylistGuard: 曲の並べ替え");
                    _resultSummary = "曲の順番を変更しました。Undo（Ctrl+Z）で取り消せます。シーンの保存を忘れないでください。";
                    _resultLines = new List<string>();
                },
            };
        }

        void DrawTrackPreview(Rect rect, string videoId, UnityEngine.Object clip)
        {
            Texture2D texture = null;
            string status = "画像なし";
            if (clip != null)
            {
                // Unity が所有するプレビューは破棄しない。
                texture = AssetPreview.GetAssetPreview(clip);
                if (texture == null)
                {
                    texture = AssetPreview.GetMiniThumbnail(clip);
                    if (AssetPreview.IsLoadingAssetPreview(clip.GetInstanceID())) Repaint();
                }
            }
            else if (videoId != null)
            {
                _visibleVideoIds.Add(videoId);
                if (!_editPreviews.TryGetValue(videoId, out Thumbnail preview))
                {
                    preview = new Thumbnail { PendingId = videoId };
                    _editPreviews.Add(videoId, preview);
                }
                texture = preview.Texture;
                status = preview.Status;
            }
            if (texture != null) GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            else EditorGUI.LabelField(rect, status, EditorStyles.centeredGreyMiniLabel);
        }

        void ReleaseEditPreviews()
        {
            foreach (Thumbnail preview in _editPreviews.Values) preview.Release();
            _editPreviews.Clear();
            _visibleVideoIds.Clear();
        }

        List<int> SelectedTrackIndices()
        {
            if (_trackList == null) return new List<int>();
            int count = _trackList.serializedProperty.arraySize;
            return _trackList.selectedIndices.Where(i => i >= 0 && i < count).Distinct().OrderBy(i => i).ToList();
        }

        void DisposeTrackList()
        {
            _selectionBeforeClick = null;
            _trackList = null;
            _trackTarget = null;
            _trackObject?.Dispose();
            _trackObject = null;
        }

        void ResetTrackList()
        {
            DisposeTrackList();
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
