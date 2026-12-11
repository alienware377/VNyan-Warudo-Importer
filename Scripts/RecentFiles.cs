using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WarudoImporter
{
    /// <summary>
    /// The short "recently loaded" list. Kept as one settings value: one entry per line,
    /// "unixSeconds TAB path". Neither a tab nor a newline can be part of a Windows path, so
    /// no escaping is needed, and an old settings file that has no such value just gives an
    /// empty list.
    /// </summary>
    internal static class RecentFiles
    {
        public const int Max = 8;
        public const string SettingsKey = "recentFiles";
        public const string LastDirKey = "lastDir";

        public class Entry
        {
            public string path;
            public long loaded;   // unix seconds, 0 when unknown (seeded from an older version)
        }

        public static List<Entry> Parse(string text)
        {
            List<Entry> list = new List<Entry>();
            if (string.IsNullOrEmpty(text)) return list;
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length && list.Count < Max; i++)
            {
                string line = lines[i].TrimEnd('\r');
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab >= line.Length - 1) continue;
                long t;
                if (!long.TryParse(line.Substring(0, tab), NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                string p = line.Substring(tab + 1).Trim();
                if (p.Length == 0 || IndexOf(list, p) >= 0) continue;
                Entry e = new Entry();
                e.path = p; e.loaded = t;
                list.Add(e);
            }
            return list;
        }

        public static string Serialize(List<Entry> list)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < Max; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(list[i].loaded.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(list[i].path);
            }
            return sb.ToString();
        }

        public static int IndexOf(List<Entry> list, string path)
        {
            for (int i = 0; i < list.Count; i++)
                if (SamePath(list[i].path, path)) return i;
            return -1;
        }

        /// <summary>Puts the file at the top with "now" as its load time, and keeps the newest 8.</summary>
        public static void Add(List<Entry> list, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            int at = IndexOf(list, path);
            if (at >= 0) list.RemoveAt(at);
            Entry e = new Entry();
            e.path = path;
            e.loaded = NowSeconds();
            list.Insert(0, e);
            while (list.Count > Max) list.RemoveAt(list.Count - 1);
        }

        public static void Remove(List<Entry> list, string path)
        {
            int at = IndexOf(list, path);
            if (at >= 0) list.RemoveAt(at);
        }

        public static long NowSeconds()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        public static string DateText(long unixSeconds)
        {
            if (unixSeconds <= 0) return "earlier session";
            try
            {
                DateTime d = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unixSeconds).ToLocalTime();
                return d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
            catch { return "earlier session"; }
        }

        /// <summary>Keeps the start and the end of a long path and drops the middle.</summary>
        public static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            int keepEnd = max / 2;
            int keepStart = max - keepEnd - 3;
            return s.Substring(0, keepStart) + "..." + s.Substring(s.Length - keepEnd);
        }

        static bool SamePath(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Existing folder to start the file picker in, or null.</summary>
        public static string ExistingDir(string dir)
        {
            try { return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : null; }
            catch { return null; }
        }
    }
}
