using System;
using System.IO;
using System.Text;
using UnityEngine;
using YamaPlaylistGuard.Core;

namespace YamaPlaylistGuard
{
    /// <summary>ProjectSettings/YamaPlaylistGuardHistory.json の読み書き。</summary>
    public static class HistoryFile
    {
        public const string RelativePath = "ProjectSettings/YamaPlaylistGuardHistory.json";

        static string FullPath
        {
            // Unity エディタではカレントディレクトリがプロジェクトのルート
            get { return Path.GetFullPath(RelativePath); }
        }

        /// <summary>
        /// 履歴を読み込む。ファイルがなければ空の履歴を返す。
        /// 読み込みに失敗したら null を返し、error に理由を入れる（壊れたファイルを上書きしないため）。
        /// </summary>
        public static HistoryIndex Load(out string error)
        {
            error = null;
            string path = FullPath;
            if (!File.Exists(path)) return new HistoryIndex(new HistoryData());
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                HistoryData data = JsonUtility.FromJson<HistoryData>(json);
                if (data == null)
                {
                    error = "履歴ファイルの内容が空か、JSONとして読めません: " + RelativePath;
                    return null;
                }
                return new HistoryIndex(data);
            }
            catch (Exception ex)
            {
                error = "履歴ファイルを読み込めませんでした: " + RelativePath + "\n" + ex.Message;
                return null;
            }
        }

        /// <summary>履歴を保存する。一時ファイルに書いてから置き換える。</summary>
        public static bool Save(HistoryIndex history, out string error)
        {
            error = null;
            string path = FullPath;
            string tmp = path + ".tmp";
            try
            {
                string json = JsonUtility.ToJson(history.Data, true);
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception ex)
            {
                error = "履歴ファイルを保存できませんでした: " + RelativePath + "\n" + ex.Message;
                return false;
            }
        }
    }
}
