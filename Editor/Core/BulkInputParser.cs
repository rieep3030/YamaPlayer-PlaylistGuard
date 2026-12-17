using System.Collections.Generic;

namespace YamaPlaylistGuard.Core
{
    /// <summary>
    /// 一括入力のテキストを曲の一覧にする。
    /// 1 行に「URL」または「URL[Tab]タイトル」。空行は無視する。
    /// </summary>
    public static class BulkInputParser
    {
        public static List<InputTrack> Parse(string text)
        {
            List<InputTrack> results = new List<InputTrack>();
            if (string.IsNullOrEmpty(text)) return results;

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Trim().Length == 0) continue;

                string url = line;
                string title = "";
                int tab = line.IndexOf('\t');
                if (tab >= 0)
                {
                    url = line.Substring(0, tab);
                    title = line.Substring(tab + 1).Trim();
                }
                results.Add(new InputTrack { Url = url.Trim(), Title = title, Line = i + 1 });
            }
            return results;
        }
    }
}
