using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Networking;
using Yamadev.YamaStream;
using Yamadev.YamaStream.Script;
using YamaPlaylistGuard.Core;
using YouTubePlaylist = YamaPlaylistGuard.Core.YouTubePlaylist;

namespace YamaPlaylistGuard
{
    // 「プレイリスト編集」タブは YamaPlaylistGuardWindow.EditTab.cs。
    public partial class YamaPlaylistGuardWindow : EditorWindow
    {
        const double TitleFetchDelaySeconds = 0.6;

        static readonly VideoPlayerType[] ModeValues =
        {
            VideoPlayerType.AVProVideoPlayer,
            VideoPlayerType.UnityVideoPlayer,
            VideoPlayerType.ImageViewer,
        };
        static readonly string[] ModeLabels = ModeValues.Select(v => v.ToString()).ToArray();

        // 対象（再コンパイルや Play Mode の出入りでも選択を保つためシリアライズする）
        [SerializeField] YamaPlayer _player;
        // 番号ではなくオブジェクトで選択を保持する。並べ替えや削除で別のリストへ移らないようにするため。
        [SerializeField] PlayList _selected;
        // 一度でも選択したか。選んだリストが見つからなくなったとき、先頭へ黙って移さず「未選択」にするため。
        [SerializeField] bool _selectionMade;
        // 0 = 曲を追加、1 = プレイリスト編集
        [SerializeField] int _tab;
        static readonly string[] TabLabels = { "曲を追加", "プレイリスト編集" };
        int _modeIndex; // ModeValues[0] = AVProVideoPlayer（YamaPlayer 1.5.22 のエディタの既定値と同じ）

        // 履歴
        HistoryData _data;
        HistoryIndex _history;
        PlayList _target;
        string _targetId;
        string _legacyName;
        string _historyError;
        bool _targetIsTemporary;
        // 保存に失敗した記録。次の保存・再読み込みのときに最新の履歴へ統合して再試行する。
        [SerializeField] List<HistoryEntry> _unsaved = new List<HistoryEntry>();
        bool _creating;
        string _newName = "";

        // 入力行と編集タブで同じ取得処理を使う。破棄した画像は遅れて応答が届いても表示しない。
        sealed class Thumbnail
        {
            public string PendingId;
            public Texture2D Texture;
            public string Status = "取得待ち…";
            public bool Released { get; private set; }

            public void Release()
            {
                Released = true;
                if (Texture != null) UnityEngine.Object.DestroyImmediate(Texture);
                Texture = null;
            }
        }

        class Row
        {
            public readonly TrackDraft Draft = new TrackDraft();
            public string PendingId;
            public double FetchAt;
            public Thumbnail Preview;
            public string Status = "";

            public void Reset(string url)
            {
                Draft.ChangeUrl(url);
                Preview?.Release();
                Preview = null;
                Status = "";
                PendingId = UrlKey.TryGetYouTubeVideoId(url);
                FetchAt = EditorApplication.timeSinceStartup + TitleFetchDelaySeconds;
            }

            // URL とタイトルを一度に入れる（YouTube プレイリストから読み込んだ行。タイトルは取り直さない）。
            public void Load(string url, string title)
            {
                Reset(url);
                Draft.ApplyTitle(Draft.Revision, title);
            }
        }

        readonly List<Row> _rows = new List<Row> { new Row() };
        ReorderableList _bulkList;
        string _youTubePlaylistInput = "";

        // サムネイルは 1 秒ごとに、取得中が上限未満なら空いた分だけまとめて取得を始める。
        const int MaxThumbnailRequests = 10;
        const double ThumbnailBatchIntervalSeconds = 1.0;
        int _thumbnailRequests;
        double _nextThumbnailBatchAt;

        // 結果
        bool _busy;
        string _resultSummary;
        List<string> _resultLines = new List<string>();
        Vector2 _resultScroll;
        Vector2 _addScroll;
        Vector2 _editScroll;

        [MenuItem("Tools/YamaPlaylistGuard")]
        public static void Open()
        {
            GetWindow<YamaPlaylistGuardWindow>(title: "YamaPlaylistGuard").Show();
        }

        void OnEnable()
        {
            InitializeBulkList();
            minSize = new Vector2(450, 380);
            ReloadHistory();
            if (_player == null)
            {
                YamaPlayer[] found = FindObjectsOfType<YamaPlayer>(true);
                if (found.Length == 1) _player = found[0];
            }
            EditorApplication.update += OnEditorUpdate;
            PlaylistSync.Changed += OnSyncChanged;
        }

        void OnSyncChanged(PlayList updated)
        {
            if (updated != null && updated == _trackTarget) _trackList?.ClearSelection();
            Repaint();
        }

        void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            PlaylistSync.Changed -= OnSyncChanged;
            ReleaseEditPreviews();
            DisposeTrackList();
            foreach (var row in _rows) row.Reset("");
        }

        void ReloadHistory()
        {
            _data = HistoryFile.Load(out _historyError);
            if (_data != null) _data.AddMissing(_unsaved);
            _history = null;
        }

        // 保存の直前に最新のファイルを読み直し、未保存の記録を統合する（外部での変更を上書きしないため）。
        HistoryIndex LoadLatestHistory(out string error)
        {
            HistoryData latest = HistoryFile.Load(out error);
            if (latest == null) return null;
            latest.AddMissing(_unsaved);
            return new HistoryIndex(latest, _targetId, _legacyName);
        }

        // firstNew 以降の要素が今回の記録。保存に失敗したら未保存として保持し、次の保存で再試行する。
        // isCurrent が false（移動先など、表示中ではないリストの履歴）なら、表示側の履歴は次の描画で作り直す。
        bool SaveHistory(HistoryIndex index, int firstNew, out string error, bool isCurrent = true)
        {
            List<HistoryEntry> entries = index.Data.entries;
            List<HistoryEntry> added = entries.GetRange(firstNew, entries.Count - firstNew);
            bool saved = HistoryFile.Save(index, out error);
            if (saved) _unsaved.Clear();
            else
            {
                foreach (HistoryEntry e in added)
                    if (!_unsaved.Contains(e)) _unsaved.Add(e);
            }
            _data = index.Data;
            _history = isCurrent ? index : null;
            _historyError = null;
            return saved;
        }

        // Project のアセット（Prefab ファイル）を選んでいるときの説明。
        const string PersistentPlayerMessage = "Project にあるアセット（Prefab ファイル）の YamaPlayer は編集できません。シーン上の YamaPlayer を選んでください。";

        string AddBlockReason()
        {
            if (EditorApplication.isPlaying)
                return "Play Mode 中は追加と取り込みはできません。Play Mode を終了してください（終了すると追加した曲は消え、履歴だけが残るため）。";
            if (_player != null && EditorUtility.IsPersistent(_player))
                return PersistentPlayerMessage;
            if (_targetIsTemporary)
                return "未保存のシーン、または保存前のプレイリストです。シーンを保存してから追加してください（保存前の記録は保存後に照合されないため）。";
            return null;
        }

        // 履歴の照合に使うプレイリストの ID。未保存シーン・保存前のオブジェクトでは一時 ID になり、temporary が true。
        static string TargetIdOf(PlayList target, out bool temporary)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(target);
            temporary = id.targetObjectId == 0 || string.IsNullOrEmpty(target.gameObject.scene.path);
            return temporary ? SessionId(target) : id.ToString();
        }

        static string SessionId(PlayList target)
        {
            string key = "YamaPlaylistGuard." + target.GetInstanceID();
            string id = SessionState.GetString(key, "");
            if (id.Length != 0) return id;
            id = Guid.NewGuid().ToString();
            SessionState.SetString(key, id);
            return id;
        }

        void SelectHistory(List<PlayList> playlists)
        {
            _target = _creating || !playlists.Contains(_selected) ? null : _selected;
            _targetIsTemporary = false;
            if (_data == null || _target == null)
            {
                _history = null;
                return;
            }

            string targetId = TargetIdOf(_target, out _targetIsTemporary);
            string name = _target.PlayListName;
            string legacyName = playlists.Count(p => p.PlayListName == name) == 1 ? name : null;
            if (_history != null && targetId == _targetId && legacyName == _legacyName) return;
            _targetId = targetId;
            _legacyName = legacyName;
            _history = new HistoryIndex(_data, targetId, legacyName);
        }

        // ---------------------------------------------------------------- GUI

        void OnGUI()
        {
            using (new EditorGUI.DisabledScope(_busy))
            {
                _tab = GUILayout.Toolbar(_tab, TabLabels);
            }
            bool editing = _tab == 1;
            Vector2 scroll = EditorGUILayout.BeginScrollView(editing ? _editScroll : _addScroll, GUILayout.ExpandHeight(true));
            if (editing) _editScroll = scroll;
            else _addScroll = scroll;
            List<PlayList> playlists;
            using (new EditorGUI.DisabledScope(_busy))
            {
                playlists = DrawTarget();
                EditorGUILayout.Space();
                if (editing)
                {
                    DrawEditTab(playlists);
                }
                else
                {
                    DrawHistory();
                    EditorGUILayout.Space();
                    DrawBulk();
                }
            }
            EditorGUILayout.Space();
            DrawResult();
            EditorGUILayout.EndScrollView();

            // 操作欄はスクロール領域の外に確保する。
            if (editing && _target != null && _trackTarget == _target && _trackList != null)
            {
                using (new EditorGUI.DisabledScope(_busy || EditBlockReason() != null))
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    DrawTrackActions(_target, playlists);
            }
        }

        List<PlayList> DrawTarget()
        {
            EditorGUILayout.LabelField(_tab == 1 ? "編集するプレイヤー" : "追加先", EditorStyles.boldLabel);
            var player = (YamaPlayer)EditorGUILayout.ObjectField("YamaPlayer", _player, typeof(YamaPlayer), true);
            if (player != _player)
            {
                _player = player;
                _selected = null;
                _selectionMade = false;
                _creating = false;
                _newName = "";
            }

            var playlists = PlaylistAccess.GetPlaylists(_player);
            if (_player != null)
            {
                var container = _player.GetComponentInChildren<PlayListContainer>(true);
                bool valid = container != null && container.transform.childCount > 0 && !EditorUtility.IsPersistent(_player);
                if (!valid)
                    EditorGUILayout.HelpBox("シーン上の標準の PlayListContainer を持つ YamaPlayer を選んでください。", MessageType.Warning);

                bool canCreate = valid && !EditorApplication.isPlaying;
                if (!canCreate) _creating = false;
                var names = playlists.Select((p, i) =>
                    (i + 1) + ". " + p.PlayListName + " (" + (p.Tracks != null ? p.Tracks.Length : 0) + ")" +
                    (p.gameObject.activeSelf ? "" : " [非アクティブ]")).ToList();
                if (names.Count == 0) names.Add("プレイリストなし");
                if (!_selectionMade && playlists.Count > 0)
                {
                    _selected = playlists[0];
                    _selectionMade = true;
                }
                int current = playlists.IndexOf(_selected); // 見つからなければ -1（未選択として表示）
                int createIndex = names.Count;
                if (canCreate) names.Add("＋ 新規作成…");
                int choice = EditorGUILayout.Popup("プレイリスト", _creating ? createIndex : current, names.ToArray());
                _creating = canCreate && choice == createIndex;
                if (_creating)
                    DrawCreatePlaylist(container, playlists);
                else if (choice != current && choice >= 0 && choice < playlists.Count)
                {
                    _selected = playlists[choice];
                    _selectionMade = true;
                }
                if (!_creating && _selectionMade && !playlists.Contains(_selected))
                    EditorGUILayout.HelpBox("選択していたプレイリストが見つかりません。プレイリストを選び直してください。", MessageType.Warning);
            }
            SelectHistory(playlists);
            if (_tab == 0) _modeIndex = EditorGUILayout.Popup("プレイヤー種別", _modeIndex, ModeLabels);

            EditorGUILayout.HelpBox(
                "YamaPlayer本体の「Playlist Editor」を未保存のまま開いていると、そちらで保存したときに、このツールで追加した曲が上書きされます。先に本体のエディタを保存するか閉じてください。",
                MessageType.Info);
            return playlists;
        }

        void DrawCreatePlaylist(PlayListContainer container, List<PlayList> playlists)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _newName = EditorGUILayout.TextField("新規プレイリスト名", _newName);
                string name = _newName.Trim();
                bool exists = playlists.Any(p => p.PlayListName == name);
                using (new EditorGUI.DisabledScope(name.Length == 0 || exists))
                {
                    if (GUILayout.Button("作成", GUILayout.Width(56)))
                    {
                        var created = PlaylistAccess.CreatePlaylist(container, name);
                        playlists.Add(created);
                        _selected = created;
                        _selectionMade = true;
                        _resultSummary = "「" + name + "」を作成しました。シーンを保存してください。";
                        _resultLines.Clear();
                        EndCreatePlaylist();
                    }
                }
                if (GUILayout.Button("キャンセル", GUILayout.Width(84))) EndCreatePlaylist();
            }
            if (_creating && _newName.Trim().Length > 0 && playlists.Any(p => p.PlayListName == _newName.Trim()))
                EditorGUILayout.HelpBox("同名のプレイリストがあります。", MessageType.Warning);
        }

        void EndCreatePlaylist()
        {
            _creating = false;
            _newName = "";
            GUI.FocusControl(null);
        }

        void DrawHistory()
        {
            EditorGUILayout.LabelField("履歴", EditorStyles.boldLabel);
            if (_historyError != null)
            {
                EditorGUILayout.HelpBox(_historyError + "\n履歴ファイルを直すか退避してから「再読み込み」を押してください。それまで追加はできません。", MessageType.Error);
            }
            else if (_history != null)
            {
                EditorGUILayout.LabelField("このリストの記録", _history.Count + " 件（" + HistoryFile.RelativePath + "）");
            }
            if (_unsaved.Count > 0)
                EditorGUILayout.HelpBox("履歴ファイルに保存できていない記録が " + _unsaved.Count + " 件あります。次に追加・取り込み・リセットで保存するときに再試行します。", MessageType.Warning);
            string blockReason = _target != null ? AddBlockReason() : null;
            if (blockReason != null) EditorGUILayout.HelpBox(blockReason, MessageType.Warning);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("再読み込み", GUILayout.ExpandWidth(false))) ReloadHistory();
                using (new EditorGUI.DisabledScope(_history == null || blockReason != null))
                {
                    if (GUILayout.Button("既存の曲を履歴に取り込む", GUILayout.ExpandWidth(false))) ImportExistingTracks();
                }
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(_history == null || _history.Count == 0))
                {
                    Color previous = GUI.backgroundColor;
                    GUI.backgroundColor = new Color(1f, 0.65f, 0.65f);
                    bool reset = GUILayout.Button("履歴をリセット", GUILayout.ExpandWidth(false));
                    GUI.backgroundColor = previous;
                    if (reset) ResetHistory();
                }
            }
        }

        void ResetHistory()
        {
            // 他のプレイリストに対する外部の変更を上書きしないよう、最新のファイルから作る。
            // 未保存の記録も統合し、他のリストの分はこの保存で書き込む。
            HistoryIndex current = LoadLatestHistory(out string error);
            if (current == null)
            {
                EditorUtility.DisplayDialog("履歴の読み込みに失敗しました", error, "OK");
                return;
            }
            if (current.Count == 0)
            {
                ReloadHistory();
                return;
            }
            string message = "「" + _target.PlayListName + "」の履歴 " + current.Count +
                " 件を削除しますか？\nプレイリストの曲は残ります。この操作は取り消せません。";
            if (current.IncludesLegacy)
                message += "\n旧版で同名のリストと共有していた履歴も削除されます。";
            if (!EditorUtility.DisplayDialog("履歴をリセット", message, "リセットする", "キャンセル")) return;

            var remaining = current.WithoutCurrentPlaylist();
            if (!HistoryFile.Save(remaining, out error))
            {
                EditorUtility.DisplayDialog("履歴のリセットに失敗しました", error, "OK");
                return;
            }
            _unsaved.Clear();
            _data = remaining.Data;
            _history = remaining;
            _resultSummary = "「" + _target.PlayListName + "」の履歴をリセットしました。";
            _resultLines.Clear();
        }

        const float RowHeight = 94;

        void DrawRow(Rect rect, Row row)
        {
            var draft = row.Draft;
            var preview = new Rect(rect.xMax - 116, rect.y + 5, 112, 84);
            var field = new Rect(rect.x + 4, rect.y + 7, rect.width - 128, EditorGUIUtility.singleLineHeight);
            float oldWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 60;
            string url = EditorGUI.TextField(field, "URL", draft.Url);
            if (url != draft.Url) row.Reset(url);
            field.y += field.height + 4;
            string title = EditorGUI.TextField(field, "タイトル", draft.Title);
            EditorGUIUtility.labelWidth = oldWidth;
            if (title != draft.Title)
            {
                draft.EditTitle(title);
                row.Status = "";
            }
            field.y += field.height + 4;
            field.height = rect.yMax - field.y - 4;
            EditorGUI.LabelField(field, new GUIContent(row.Status, row.Status), EditorStyles.wordWrappedMiniLabel);
            if (row.Preview?.Texture != null) GUI.DrawTexture(preview, row.Preview.Texture, ScaleMode.ScaleToFit);
            else GUI.Box(preview, row.Preview?.Status ?? "");
        }

        void ClearBulkInputs()
        {
            GUI.FocusControl(null);
            foreach (Row row in _rows) row.Reset("");
            _rows.Clear();
            _rows.Add(new Row());
            _youTubePlaylistInput = "";
            InitializeBulkList();
            _addScroll = Vector2.zero;
            Repaint();
        }

        void InitializeBulkList()
        {
            _bulkList = new ReorderableList(_rows, typeof(Row), true, true, true, true)
            {
                elementHeight = RowHeight,
                index = 0,
                drawHeaderCallback = rect =>
                {
                    EditorGUI.LabelField(rect, "一括追加", EditorStyles.boldLabel);
                    var count = new Rect(rect.xMax - 48, rect.y, 48, EditorGUIUtility.singleLineHeight);
                    EditorGUI.LabelField(count, _rows.Count.ToString(), EditorStyles.numberField);
                },
                drawElementCallback = (rect, index, active, focused) =>
                {
                    if (GUI.enabled && Event.current.type == EventType.MouseDown && rect.Contains(Event.current.mousePosition))
                        _bulkList.index = index;
                    DrawRow(rect, _rows[index]);
                },
                onAddCallback = list =>
                {
                    GUI.FocusControl(null);
                    _rows.Add(new Row());
                    list.index = _rows.Count - 1;
                },
                onRemoveCallback = list =>
                {
                    GUI.FocusControl(null);
                    int index = list.index;
                    _rows[index].Reset("");
                    if (_rows.Count > 1) _rows.RemoveAt(index);
                    list.index = Mathf.Min(index, _rows.Count - 1);
                },
                onReorderCallback = list => GUI.FocusControl(null)
            };
        }

        void DrawBulk()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _youTubePlaylistInput = EditorGUILayout.TextField("YouTube プレイリスト", _youTubePlaylistInput);
                using (new EditorGUI.DisabledScope(_busy || UrlKey.Clean(_youTubePlaylistInput).Length == 0))
                {
                    if (GUILayout.Button("行に読み込む", GUILayout.ExpandWidth(false))) LoadYouTubePlaylist();
                }
            }
            var last = _rows[_rows.Count - 1];
            int revision = last.Draft.Revision;
            _bulkList.DoLayoutList();
            // 描画中はリストを変更しない。手動での削除や並べ替えも維持する。
            if (last == _rows[_rows.Count - 1] && last.Draft.NeedsNextRow(revision))
            {
                int selected = _bulkList.index;
                _rows.Add(new Row());
                InitializeBulkList();
                _bulkList.index = selected;
                Repaint();
            }
            // 1 曲だけ入力した場合は、追加する前にも重複を知らせる。
            var entered = _rows.Where(r => r.Draft.HasUrl).Take(2).ToList();
            if (entered.Count == 1 && _history != null && _target != null)
            {
                InputTrack input = entered[0].Draft.Snapshot(_rows.IndexOf(entered[0]) + 1);
                PlanItem item = AddPlanner.Plan(new[] { input }, _history, PlaylistAccess.ReadTrackKeys(_target))[0];
                if (item.Status != PlanStatus.Add) EditorGUILayout.HelpBox("追加できません：" + Describe(item), MessageType.Warning);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!CanAdd() || entered.Count == 0))
                {
                    if (GUILayout.Button("一括追加"))
                        RunAdd(TrackDraft.Collect(_rows.Select(r => r.Draft)));
                }
                bool empty = _rows.Count == 1 && _rows[0].Draft.Url.Length == 0 && _rows[0].Draft.Title.Length == 0 &&
                             _youTubePlaylistInput.Length == 0;
                using (new EditorGUI.DisabledScope(empty))
                {
                    if (GUILayout.Button("入力をクリア", GUILayout.ExpandWidth(false)) &&
                        EditorUtility.DisplayDialog("入力をクリア", "入力中の全行と YouTube プレイリスト欄を空にします。追加済みの曲と履歴は残ります。", "クリア", "キャンセル"))
                        ClearBulkInputs();
                }
            }
        }

        // 「前回の結果」をこの文字で始めると警告として表示する。
        const string WarningPrefix = "警告：";

        void DrawResult()
        {
            if (_busy) EditorGUILayout.HelpBox("処理中…", MessageType.None);
            if (_resultSummary == null) return;
            EditorGUILayout.LabelField("前回の結果", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(_resultSummary, _resultSummary.StartsWith(WarningPrefix) ? MessageType.Warning : MessageType.Info);
            _resultScroll = EditorGUILayout.BeginScrollView(_resultScroll, GUILayout.Height(160));
            foreach (string line in _resultLines) EditorGUILayout.SelectableLabel(line, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndScrollView();
        }

        bool CanAdd()
        {
            return !_busy && _history != null && _target != null && AddBlockReason() == null;
        }

        // ------------------------------------------------------ タイトル自動取得

        void OnEditorUpdate()
        {
            foreach (var row in _rows) StartPreview(row);

            double now = EditorApplication.timeSinceStartup;
            if (now < _nextThumbnailBatchAt) return;
            _nextThumbnailBatchAt = now + ThumbnailBatchIntervalSeconds;
            int slots = MaxThumbnailRequests - _thumbnailRequests;
            if (_tab == 1)
            {
                foreach (string id in _visibleVideoIds)
                {
                    if (slots <= 0) break;
                    if (StartThumbnail(_editPreviews[id])) slots--;
                }
            }
            foreach (var row in _rows)
            {
                if (slots <= 0) break;
                if (StartThumbnail(row.Preview)) slots--;
            }
        }

        void StartPreview(Row row)
        {
            if (row.PendingId == null || EditorApplication.timeSinceStartup < row.FetchAt) return;
            string videoId = row.PendingId;
            row.PendingId = null;
            row.Preview = new Thumbnail { PendingId = videoId };
            // 手入力の行だけタイトルを取得する（読み込んだ行や手作業で編集した行は取り直さない）。
            if (!row.Draft.Edited && row.Draft.Title.Length == 0) FetchTitle(row, videoId, row.Draft.Revision);
            Repaint();
        }

        bool StartThumbnail(Thumbnail preview)
        {
            if (preview?.PendingId == null || preview.Released) return false;
            string videoId = preview.PendingId;
            preview.PendingId = null;
            preview.Status = "取得中…";
            _thumbnailRequests++;
            var request = UnityWebRequestTexture.GetTexture(
                "https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg", true);
            request.timeout = 10;
            request.SendWebRequest().completed += _ =>
            {
                using (request)
                {
                    _thumbnailRequests = Math.Max(0, _thumbnailRequests - 1);
                    if (request.result == UnityWebRequest.Result.Success)
                        preview.Texture = DownloadHandlerTexture.GetContent(request);
                    if (this == null || preview.Released)
                    {
                        preview.Release();
                        return;
                    }
                    preview.Status = preview.Texture == null ? "画像取得失敗" : "";
                    Repaint();
                }
            };
            Repaint();
            return true;
        }

        // ------------------------------------------------------ YouTube プレイリストの読み込み

        async void LoadYouTubePlaylist()
        {
            if (!YouTubePlaylist.TryNormalize(_youTubePlaylistInput, out string playlistUrl, out string playlistId))
            {
                _resultSummary = "YouTube のプレイリスト URL（list= を含むもの）か、プレイリスト ID を入力してください。";
                _resultLines = new List<string>();
                return;
            }
            GUI.FocusControl(null);
            _busy = true;
            try
            {
                YtDlpRunner.Result fetched = await YtDlpRunner.FetchPlaylistAsync(playlistUrl);
                if (fetched.Error != null)
                {
                    _resultSummary = "YouTube のプレイリストを読み込めませんでした。";
                    _resultLines = fetched.Error.Split('\n').ToList();
                    return;
                }
                PlaylistSelection selection = YouTubePlaylist.Select(fetched.Entries);

                // 末尾の空行を除いてから足し、最後に空行を 1 つ残す。
                while (_rows.Count > 0 && !_rows[_rows.Count - 1].Draft.HasUrl)
                {
                    _rows[_rows.Count - 1].Reset("");
                    _rows.RemoveAt(_rows.Count - 1);
                }
                foreach (ImportedTrack t in selection.Tracks)
                {
                    var row = new Row();
                    row.Load(t.Url, t.Title);
                    _rows.Add(row);
                }
                _rows.Add(new Row());
                InitializeBulkList();

                string name = fetched.PlaylistTitle.Length > 0 ? fetched.PlaylistTitle : playlistId;
                _resultSummary = (fetched.Warning != null ? WarningPrefix + fetched.Warning.Split('\n')[0] : "") +
                                 "「" + name + "」から " + selection.Tracks.Count + " 件を一括追加の行に読み込みました。" +
                                 (selection.Excluded.Count > 0 ? selection.Excluded.Count + " 件（非公開・削除済みなど、再生時間が取れない動画）は除外しました。" : "") +
                                 "内容を確認して「一括追加」を押してください。";
                _resultLines = selection.Excluded.Select(e => "[除外] " + e).ToList();
                if (fetched.Warning != null)
                    _resultLines.InsertRange(0, fetched.Warning.Split('\n').Skip(1).Where(l => l.Length > 0).Select(l => "[yt-dlp] " + l));
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                _resultSummary = "エラーが発生しました：" + ex.Message;
                _resultLines = new List<string>();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _busy = false;
                Repaint();
            }
        }

        async void FetchTitle(Row row, string videoId, int revision)
        {
            row.Status = "タイトル取得中…";
            var result = await YouTubeTitleFetcher.FetchAsync(videoId);
            if (this == null || !row.Draft.ApplyTitle(revision, result.Title)) return;
            row.Status = result.Title == null ? result.Error + "。手入力できます。" : "";
            Repaint();
        }

        // ---------------------------------------------------------------- 追加

        async void RunAdd(List<InputTrack> inputs)
        {
            PlayList target = _target;
            HistoryIndex history = _history;
            if (target == null || history == null) return;
            VideoPlayerType mode = ModeValues[_modeIndex];

            _busy = true;
            List<string> titleNotes = new List<string>();
            try
            {
                // 1. 判定（タイトル取得の前に、追加しない曲を除く）
                List<PlanItem> plan = AddPlanner.Plan(inputs, history, PlaylistAccess.ReadTrackKeys(target));

                // 2. タイトルが空のYouTube動画はタイトルを取得
                List<PlanItem> needTitle = plan.Where(p => p.Status == PlanStatus.Add && !p.Input.TitleEdited &&
                    string.IsNullOrEmpty(p.Input.Title) && UrlKey.TryGetYouTubeVideoId(p.Input.Url) != null).ToList();
                for (int i = 0; i < needTitle.Count; i++)
                {
                    InputTrack input = needTitle[i].Input;
                    if (EditorUtility.DisplayCancelableProgressBar("YamaPlaylistGuard",
                            "タイトル取得中 " + (i + 1) + "/" + needTitle.Count + "：" + input.Url, (float)i / needTitle.Count))
                    {
                        _resultSummary = "キャンセルしました。曲は追加していません。";
                        _resultLines = new List<string>();
                        return;
                    }
                    YouTubeTitleFetcher.Result r = await YouTubeTitleFetcher.FetchAsync(UrlKey.TryGetYouTubeVideoId(input.Url));
                    if (r.Title != null) input.Title = r.Title;
                    else titleNotes.Add(LinePrefix(input) + input.Url + "：" + r.Error + "。タイトル空欄で追加しました");
                }
                EditorUtility.ClearProgressBar();

                // 3. 待っている間にシーンや履歴が変わっていても良いよう、最新の履歴ファイルを読み直してもう一度判定する
                if (target == null || history != _history || target != _target)
                {
                    _resultSummary = "追加先のプレイリストが見つからなくなりました。曲は追加していません。";
                    _resultLines = new List<string>();
                    return;
                }
                string blockReason = AddBlockReason();
                if (blockReason != null)
                {
                    _resultSummary = blockReason + "曲は追加していません。";
                    _resultLines = new List<string>();
                    return;
                }
                HistoryIndex latest = LoadLatestHistory(out string loadError);
                if (latest == null)
                {
                    _data = null;
                    _history = null;
                    _historyError = loadError;
                    _resultSummary = "履歴ファイルを読み込めませんでした。曲は追加していません。";
                    _resultLines = new List<string>();
                    return;
                }
                plan = AddPlanner.Plan(inputs, latest, PlaylistAccess.ReadTrackKeys(target));
                List<InputTrack> toAdd = plan.Where(p => p.Status == PlanStatus.Add).Select(p => p.Input).ToList();

                // 4. 追加して履歴に記録
                PlaylistAccess.AppendTracks(target, toAdd, mode);
                DateTime now = DateTime.UtcNow;
                int firstNew = latest.Data.entries.Count;
                foreach (InputTrack t in toAdd) latest.Record(t.Url, t.Title, target.PlayListName, HistoryIndex.SourceAdded, now);

                string saveError = null;
                if (toAdd.Count > 0 && !SaveHistory(latest, firstNew, out saveError))
                {
                    EditorUtility.DisplayDialog("YamaPlaylistGuard",
                        "曲はプレイリストに追加しましたが、履歴を保存できませんでした。記録は保持し、次の保存で再試行します。\n" + saveError, "OK");
                }

                // 5. 結果
                int skipped = plan.Count - toAdd.Count;
                _resultSummary = "「" + target.PlayListName + "」に " + toAdd.Count + " 件追加、" + skipped + " 件スキップ" +
                                 (saveError != null ? "（履歴の保存に失敗）" : "") +
                                 "。追加はUndo（Ctrl+Z）で取り消せますが、履歴の記録は残ります。シーンの保存を忘れないでください。";
                _resultLines = new List<string>();
                foreach (PlanItem p in plan.Where(p => p.Status != PlanStatus.Add))
                    _resultLines.Add("[スキップ] " + LinePrefix(p.Input) + p.Input.Url + "：" + Describe(p));
                _resultLines.AddRange(titleNotes.Select(n => "[注意] " + n));
                foreach (PlanItem p in plan.Where(p => p.Status == PlanStatus.Add))
                    _resultLines.Add("[追加] " + LinePrefix(p.Input) + p.Input.Url + "　" + p.Input.Title);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                _resultSummary = "エラーが発生しました：" + ex.Message;
                _resultLines = new List<string>();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _busy = false;
                Repaint();
            }
        }

        void ImportExistingTracks()
        {
            var candidates = new List<PlaylistTrack>();
            var seen = new HashSet<string>();
            if (_target.Tracks != null)
            {
                foreach (PlaylistTrack track in _target.Tracks)
                {
                    string key = track != null ? UrlKey.From(track.Url) : null;
                    if (key != null && !_history.Contains(key) && seen.Add(key)) candidates.Add(track);
                }
            }
            if (candidates.Count == 0)
            {
                EditorUtility.DisplayDialog("YamaPlaylistGuard", "履歴に取り込む新しい曲はありません。", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("YamaPlaylistGuard",
                    "選択中のプレイリストにある曲のうち、履歴にない " + candidates.Count + " 件を履歴に取り込みます。\n" +
                    "取り込んだ曲は、プレイリストから消した後も再追加できなくなります。",
                    "取り込む", "やめる"))
                return;

            // 外部での変更を上書きしないよう、最新のファイルに記録する。
            HistoryIndex latest = LoadLatestHistory(out string error);
            if (latest == null)
            {
                EditorUtility.DisplayDialog("履歴の読み込みに失敗しました", error, "OK");
                return;
            }
            DateTime now = DateTime.UtcNow;
            int firstNew = latest.Data.entries.Count;
            int imported = 0;
            foreach (PlaylistTrack c in candidates)
            {
                if (latest.Record(c.Url, c.Title, _target.PlayListName, HistoryIndex.SourceImported, now)) imported++;
            }

            if (SaveHistory(latest, firstNew, out error))
            {
                _resultSummary = imported + " 件を履歴に取り込みました。";
            }
            else
            {
                // 保存できなかった記録は保持し、次の保存で再試行する（追加時と同じ扱い）。
                EditorUtility.DisplayDialog("YamaPlaylistGuard",
                    "履歴を保存できませんでした。取り込んだ記録は保持し、次の保存で再試行します。\n" + error, "OK");
                _resultSummary = imported + " 件を取り込みましたが、履歴ファイルへの保存に失敗しました（未保存として保持しています）。";
            }
            _resultLines = new List<string>();
        }

        // ---------------------------------------------------------------- 表示用

        static string LinePrefix(InputTrack input)
        {
            return input.Line > 0 ? "行" + input.Line + " " : "";
        }

        static string Describe(PlanItem p)
        {
            switch (p.Status)
            {
                case PlanStatus.SkipEmpty: return "URLが空です";
                case PlanStatus.SkipInvalid: return "URLの途中に空白などが含まれています（1行に1つのURLだけを入力してください）";
                case PlanStatus.SkipInHistory: return "履歴にあります（" + p.Detail + "）";
                case PlanStatus.SkipInPlaylist: return "プレイリスト「" + p.Detail + "」に入っています";
                case PlanStatus.SkipDuplicateInInput: return "今回の入力内で重複しています" + (string.IsNullOrEmpty(p.Detail) ? "" : "（行" + p.Detail + "）");
                case PlanStatus.SkipClipInPlaylist: return "同じ Clip がプレイリスト「" + p.Detail + "」に入っています";
                default: return "";
            }
        }
    }
}
