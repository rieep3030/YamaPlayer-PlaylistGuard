using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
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
        Texture2D _thumbnail;
        int _previewVersion;
        string _thumbnailStatus;
        string _historyError;

        // 1件ずつ追加
        string _url = "";
        string _title = "";
        bool _titleEditedByUser;
        string _pendingFetchVideoId;
        double _fetchAt;
        string _singleTitleStatus = "";

        // 一括追加
        string _bulkText = "";
        Vector2 _bulkScroll;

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
            ClearPreview();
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
            _target = playlists.Count == 0 ? null : playlists[_playlistIndex];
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
            _player = (YamaPlayer)EditorGUILayout.ObjectField("YamaPlayer", _player, typeof(YamaPlayer), true);

            List<PlayList> playlists = PlaylistAccess.GetPlaylists(_player);
            if (_player != null && playlists.Count == 0)
            {
                EditorGUILayout.HelpBox("このYamaPlayerにプレイリストがありません。YamaPlayerのPlaylist Editorで作成してください。", MessageType.Warning);
            }
            if (playlists.Count > 0)
            {
                string[] names = playlists.Select((p, i) =>
                    (i + 1) + ". " + p.PlayListName + " (" + (p.Tracks != null ? p.Tracks.Length : 0) + ")" +
                    (p.gameObject.activeSelf ? "" : " [非アクティブ]")).ToArray();
                _playlistIndex = Mathf.Clamp(_playlistIndex, 0, playlists.Count - 1);
                _playlistIndex = EditorGUILayout.Popup("プレイリスト", _playlistIndex, names);
            }
            SelectHistory(playlists);
            _modeIndex = EditorGUILayout.Popup("プレイヤー種別", _modeIndex, ModeLabels);

            EditorGUILayout.HelpBox(
                "YamaPlayer本体の「Playlist Editor」を未保存のまま開いていると、そちらで保存したときに、このツールで追加した曲が上書きされます。先に本体のエディタを保存するか閉じてください。",
                MessageType.Info);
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
            }
        }

        void DrawSingle()
        {
            EditorGUILayout.LabelField("1件ずつ追加", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            _url = EditorGUILayout.TextField("URL", _url);
            if (EditorGUI.EndChangeCheck()) OnSingleUrlChanged();

            EditorGUI.BeginChangeCheck();
            _title = EditorGUILayout.TextField("タイトル", _title);
            if (EditorGUI.EndChangeCheck())
            {
                // 取得中に手入力したタイトルを保護する。
                _titleEditedByUser = !string.IsNullOrEmpty(_title);
                _singleTitleStatus = "";
            }
            if (!string.IsNullOrEmpty(_singleTitleStatus)) EditorGUILayout.LabelField(" ", _singleTitleStatus, EditorStyles.miniLabel);

            if (_thumbnail != null)
            {
                Rect rect = GUILayoutUtility.GetRect(0, 150, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(rect, _thumbnail, ScaleMode.ScaleToFit);
            }
            if (!string.IsNullOrEmpty(_thumbnailStatus))
                EditorGUILayout.LabelField(_thumbnailStatus, EditorStyles.miniLabel);

            string check = DescribeSingleDuplicate();
            if (check != null) EditorGUILayout.HelpBox(check, MessageType.Warning);

            using (new EditorGUI.DisabledScope(!CanAdd() || string.IsNullOrWhiteSpace(_url)))
            {
                if (GUILayout.Button("追加"))
                {
                    InputTrack input = new InputTrack { Url = _url.Trim(), Title = _title.Trim(), Line = 0 };
                    RunAdd(new List<InputTrack> { input }, clearSingleOnSuccess: true);
                }
            }
        }

        void DrawBulk()
        {
            EditorGUILayout.LabelField("一括追加", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("1行に「URL」または「URL[Tab]タイトル」。タイトルが空のYouTube動画は自動で取得します。", EditorStyles.wordWrappedMiniLabel);
            _bulkScroll = EditorGUILayout.BeginScrollView(_bulkScroll, GUILayout.Height(120));
            _bulkText = EditorGUILayout.TextArea(_bulkText, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
            using (new EditorGUI.DisabledScope(!CanAdd() || string.IsNullOrWhiteSpace(_bulkText)))
            {
                if (GUILayout.Button("一括追加"))
                {
                    RunAdd(BulkInputParser.Parse(_bulkText), clearSingleOnSuccess: false);
                }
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
            if (_history == null || string.IsNullOrWhiteSpace(_url)) return null;
            List<PlanItem> plan = AddPlanner.Plan(
                new[] { new InputTrack { Url = _url } },
                _history,
                PlaylistAccess.ReadTrackKeys(_target));
            return plan[0].Status == PlanStatus.Add ? null : "追加できません：" + Describe(plan[0]);
        }

        // ------------------------------------------------------ タイトル自動取得

        void OnSingleUrlChanged()
        {
            ClearPreview();
            _titleEditedByUser = false;
            _title = "";
            _singleTitleStatus = "";
            _pendingFetchVideoId = UrlKey.TryGetYouTubeVideoId(_url);
            _fetchAt = EditorApplication.timeSinceStartup + TitleFetchDelaySeconds;
        }

        void OnEditorUpdate()
        {
            if (_pendingFetchVideoId == null || EditorApplication.timeSinceStartup < _fetchAt) return;
            string videoId = _pendingFetchVideoId;
            _pendingFetchVideoId = null;
            FetchThumbnail(videoId, _previewVersion);
            if (!_titleEditedByUser) FetchSingleTitle(videoId, _previewVersion);
        }

        void ClearPreview()
        {
            _previewVersion++;
            _pendingFetchVideoId = null;
            _thumbnailStatus = "";
            if (_thumbnail != null) DestroyImmediate(_thumbnail);
            _thumbnail = null;
        }

        void FetchThumbnail(string videoId, int version)
        {
            _thumbnailStatus = "サムネイル取得中…";
            var request = UnityWebRequestTexture.GetTexture(
                "https://i.ytimg.com/vi/" + videoId + "/hqdefault.jpg", true);
            request.timeout = 10;
            request.SendWebRequest().completed += _ =>
            {
                using (request)
                {
                    if (this == null || version != _previewVersion) return;
                    if (request.result == UnityWebRequest.Result.Success)
                        _thumbnail = DownloadHandlerTexture.GetContent(request);
                    _thumbnailStatus = _thumbnail == null ? "サムネイルを取得できませんでした。" : "";
                    Repaint();
                }
            };
        }

        async void FetchSingleTitle(string videoId, int version)
        {
            _singleTitleStatus = "タイトル取得中…";
            Repaint();
            YouTubeTitleFetcher.Result r = await YouTubeTitleFetcher.FetchAsync(videoId);
            // 取得中にURLが変わった・手入力された場合は反映しない
            if (this == null || version != _previewVersion || _titleEditedByUser) return;
            if (r.Title != null)
            {
                _title = r.Title;
                _singleTitleStatus = "YouTubeから取得しました";
            }
            else
            {
                _singleTitleStatus = r.Error + "。タイトルを手入力できます。";
            }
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
                    ClearPreview();
                    _url = "";
                    _title = "";
                    _titleEditedByUser = false;
                    _singleTitleStatus = "";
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
