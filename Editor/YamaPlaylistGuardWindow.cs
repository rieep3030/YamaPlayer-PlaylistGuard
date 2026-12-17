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

namespace YamaPlaylistGuard
{
    public class YamaPlaylistGuardWindow : EditorWindow
    {
        const double TitleFetchDelaySeconds = 0.6;

        static readonly VideoPlayerType[] ModeValues =
        {
            VideoPlayerType.AVProVideoPlayer,
            VideoPlayerType.UnityVideoPlayer,
            VideoPlayerType.ImageViewer,
        };
        static readonly string[] ModeLabels = ModeValues.Select(v => v.ToString()).ToArray();

        // 対象
        YamaPlayer _player;
        int _playlistIndex;
        int _modeIndex; // ModeValues[0] = AVProVideoPlayer（YamaPlayer 1.5.22 のエディタの既定値と同じ）

        // 履歴
        HistoryData _data;
        HistoryIndex _history;
        PlayList _target;
        string _targetId;
        string _legacyName;
        string _historyError;
        bool _creating;
        string _newName = "";

        class Row
        {
            public readonly TrackDraft Draft = new TrackDraft();
            public string PendingId;
            public double FetchAt;
            public Texture2D Thumbnail;
            public string Status = "";
            public string ImageStatus = "";

            public void Reset(string url)
            {
                Draft.ChangeUrl(url);
                if (Thumbnail != null) UnityEngine.Object.DestroyImmediate(Thumbnail);
                Thumbnail = null;
                Status = ImageStatus = "";
                PendingId = UrlKey.TryGetYouTubeVideoId(url);
                FetchAt = EditorApplication.timeSinceStartup + TitleFetchDelaySeconds;
            }
        }

        readonly Row _single = new Row();
        readonly List<Row> _rows = new List<Row> { new Row() };
        ReorderableList _bulkList;

        // 結果
        bool _busy;
        string _resultSummary;
        List<string> _resultLines = new List<string>();
        Vector2 _resultScroll;
        Vector2 _mainScroll;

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
        }

        void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            _single.Reset("");
            foreach (var row in _rows) row.Reset("");
        }

        void ReloadHistory()
        {
            _data = HistoryFile.Load(out _historyError);
            _history = null;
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
            _target = _creating || playlists.Count == 0 ? null : playlists[_playlistIndex];
            if (_data == null || _target == null)
            {
                _history = null;
                return;
            }

            var id = GlobalObjectId.GetGlobalObjectIdSlow(_target);
            string targetId = id.targetObjectId == 0 || string.IsNullOrEmpty(_target.gameObject.scene.path)
                ? SessionId(_target) : id.ToString();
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
            _mainScroll = EditorGUILayout.BeginScrollView(_mainScroll);
            using (new EditorGUI.DisabledScope(_busy))
            {
                DrawTarget();
                EditorGUILayout.Space();
                DrawHistory();
                EditorGUILayout.Space();
                DrawSingle();
                EditorGUILayout.Space();
                DrawBulk();
            }
            EditorGUILayout.Space();
            DrawResult();
            EditorGUILayout.EndScrollView();
        }

        void DrawTarget()
        {
            EditorGUILayout.LabelField("追加先", EditorStyles.boldLabel);
            var player = (YamaPlayer)EditorGUILayout.ObjectField("YamaPlayer", _player, typeof(YamaPlayer), true);
            if (player != _player)
            {
                _player = player;
                _playlistIndex = 0;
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
                _playlistIndex = Mathf.Clamp(_playlistIndex, 0, names.Count - 1);
                int createIndex = names.Count;
                if (canCreate) names.Add("＋ 新規作成…");
                int choice = EditorGUILayout.Popup("プレイリスト", _creating ? createIndex : _playlistIndex, names.ToArray());
                _creating = canCreate && choice == createIndex;
                if (_creating)
                    DrawCreatePlaylist(container, playlists);
                else
                    _playlistIndex = choice;
            }
            SelectHistory(playlists);
            _modeIndex = EditorGUILayout.Popup("プレイヤー種別", _modeIndex, ModeLabels);

            EditorGUILayout.HelpBox(
                "YamaPlayer本体の「Playlist Editor」を未保存のまま開いていると、そちらで保存したときに、このツールで追加した曲が上書きされます。先に本体のエディタを保存するか閉じてください。",
                MessageType.Info);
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
                        _playlistIndex = playlists.Count - 1;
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
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("再読み込み", GUILayout.ExpandWidth(false))) ReloadHistory();
                using (new EditorGUI.DisabledScope(_history == null))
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
            HistoryData latest = HistoryFile.Load(out string error);
            if (error != null)
            {
                EditorUtility.DisplayDialog("履歴の読み込みに失敗しました", error, "OK");
                return;
            }
            var current = new HistoryIndex(latest, _targetId, _legacyName);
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
            if (row.Thumbnail != null) GUI.DrawTexture(preview, row.Thumbnail, ScaleMode.ScaleToFit);
            else GUI.Box(preview, row.ImageStatus);
        }

        void DrawSingle()
        {
            EditorGUILayout.LabelField("1件ずつ追加", EditorStyles.boldLabel);
            Rect rect = EditorGUILayout.GetControlRect(false, RowHeight);
            GUI.Box(rect, GUIContent.none, EditorStyles.helpBox);
            DrawRow(rect, _single);
            string check = DescribeSingleDuplicate();
            if (check != null) EditorGUILayout.HelpBox(check, MessageType.Warning);
            using (new EditorGUI.DisabledScope(!CanAdd() || string.IsNullOrWhiteSpace(_single.Draft.Url)))
            {
                if (GUILayout.Button("追加"))
                    RunAdd(new List<InputTrack> { _single.Draft.Snapshot(0) }, true);
            }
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
            using (new EditorGUI.DisabledScope(!CanAdd() || !_rows.Any(r => !string.IsNullOrWhiteSpace(r.Draft.Url))))
            {
                if (GUILayout.Button("一括追加"))
                    RunAdd(TrackDraft.Collect(_rows.Select(r => r.Draft)), false);
            }
        }

        void DrawResult()
        {
            if (_busy) EditorGUILayout.HelpBox("処理中…", MessageType.None);
            if (_resultSummary == null) return;
            EditorGUILayout.LabelField("前回の結果", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(_resultSummary, MessageType.Info);
            _resultScroll = EditorGUILayout.BeginScrollView(_resultScroll, GUILayout.Height(160));
            foreach (string line in _resultLines) EditorGUILayout.SelectableLabel(line, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndScrollView();
        }

        bool CanAdd()
        {
            return !_busy && _history != null && _target != null;
        }

        string DescribeSingleDuplicate()
        {
            if (_history == null || string.IsNullOrWhiteSpace(_single.Draft.Url)) return null;
            List<PlanItem> plan = AddPlanner.Plan(
                new[] { _single.Draft.Snapshot(0) },
                _history,
                PlaylistAccess.ReadTrackKeys(_target));
            return plan[0].Status == PlanStatus.Add ? null : "追加できません：" + Describe(plan[0]);
        }

        // ------------------------------------------------------ タイトル自動取得

        void OnEditorUpdate()
        {
            StartPreview(_single);
            foreach (var row in _rows) StartPreview(row);
        }

        void StartPreview(Row row)
        {
            if (row.PendingId == null || EditorApplication.timeSinceStartup < row.FetchAt) return;
            string videoId = row.PendingId;
            row.PendingId = null;
            int revision = row.Draft.Revision;
            row.ImageStatus = "取得中…";
            var request = UnityWebRequestTexture.GetTexture(
                "https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg", true);
            request.timeout = 10;
            request.SendWebRequest().completed += _ =>
            {
                using (request)
                {
                    if (this == null || revision != row.Draft.Revision) return;
                    if (request.result == UnityWebRequest.Result.Success)
                        row.Thumbnail = DownloadHandlerTexture.GetContent(request);
                    row.ImageStatus = row.Thumbnail == null ? "画像取得失敗" : "";
                    Repaint();
                }
            };
            if (!row.Draft.Edited) FetchTitle(row, videoId, revision);
            Repaint();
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

        async void RunAdd(List<InputTrack> inputs, bool clearSingleOnSuccess)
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
                List<PlanItem> needTitle = plan.Where(p => p.Status == PlanStatus.Add &&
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

                // 3. 待っている間にシーンや履歴が変わっていても良いよう、もう一度判定する
                if (target == null || history != _history || target != _target)
                {
                    _resultSummary = "追加先のプレイリストが見つからなくなりました。曲は追加していません。";
                    _resultLines = new List<string>();
                    return;
                }
                plan = AddPlanner.Plan(inputs, history, PlaylistAccess.ReadTrackKeys(target));
                List<InputTrack> toAdd = plan.Where(p => p.Status == PlanStatus.Add).Select(p => p.Input).ToList();

                // 4. 追加して履歴に記録
                PlaylistAccess.AppendTracks(target, toAdd, mode);
                DateTime now = DateTime.UtcNow;
                foreach (InputTrack t in toAdd) history.Record(t.Url, t.Title, target.PlayListName, HistoryIndex.SourceAdded, now);

                string saveError = null;
                if (toAdd.Count > 0 && !HistoryFile.Save(history, out saveError))
                {
                    EditorUtility.DisplayDialog("YamaPlaylistGuard",
                        "曲はプレイリストに追加しましたが、履歴を保存できませんでした。\n" + saveError, "OK");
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

                if (clearSingleOnSuccess && toAdd.Count > 0)
                {
                    _single.Reset("");
                    GUI.FocusControl(null);
                }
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

            DateTime now = DateTime.UtcNow;
            foreach (PlaylistTrack c in candidates)
                _history.Record(c.Url, c.Title, _target.PlayListName, HistoryIndex.SourceImported, now);

            string error;
            if (HistoryFile.Save(_history, out error))
            {
                _resultSummary = candidates.Count + " 件を履歴に取り込みました。";
                _resultLines = new List<string>();
            }
            else
            {
                EditorUtility.DisplayDialog("YamaPlaylistGuard", error, "OK");
                ReloadHistory(); // 保存できなかった分をメモリ上からも戻す
            }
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
                case PlanStatus.SkipInHistory: return "履歴にあります（" + p.Detail + "）";
                case PlanStatus.SkipInPlaylist: return "プレイリスト「" + p.Detail + "」に入っています";
                case PlanStatus.SkipDuplicateInInput: return "今回の入力内で重複しています" + (string.IsNullOrEmpty(p.Detail) ? "" : "（行" + p.Detail + "）");
                default: return "";
            }
        }
    }
}
