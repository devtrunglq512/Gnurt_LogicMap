using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gnurt.LogicMap
{
    /// <summary>
    /// Tìm file chạy của một công cụ dòng lệnh. Unity mở từ Unity Hub thường không có PATH đầy đủ như terminal,
    /// nên ngoài PATH còn xem các thư mục cài đặt quen thuộc (npm, ~/.local/bin, Homebrew...).
    /// </summary>
    internal static class CliLocator
    {
        /// <summary>Thư mục thường gặp. Đường dẫn của từng công cụ (extraDirs) xem trước, rồi tới PATH.</summary>
        public static List<string> Candidates(IEnumerable<string> names, string pathEnv, string home, string appData, string localAppData,
            bool windows, IEnumerable<string> extraDirs = null)
        {
            var dirs = new List<string>();
            if (extraDirs != null) dirs.AddRange(extraDirs.Select(d => Expand(d, home, appData, localAppData)));
            foreach (string dir in (pathEnv ?? "").Split(windows ? ';' : ':'))
                dirs.Add(dir.Trim().Trim('"'));

            if (!string.IsNullOrEmpty(home))
            {
                dirs.Add(Path.Combine(home, ".local", "bin")); // trình cài native (Claude Code, Cursor...)
                if (!windows) dirs.Add(Path.Combine(home, ".npm-global", "bin"));
            }
            if (windows && !string.IsNullOrEmpty(appData)) dirs.Add(Path.Combine(appData, "npm"));
            if (!windows)
            {
                dirs.Add("/usr/local/bin");
                dirs.Add("/opt/homebrew/bin");
            }

            // Windows: bản cài native là .exe, bản cài qua npm là file .cmd.
            var files = names.SelectMany(n => windows ? new[] { n + ".exe", n + ".cmd" } : new[] { n }).ToList();
            var result = new List<string>();
            var seen = new HashSet<string>(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                foreach (string file in files)
                {
                    string path = Path.Combine(dir, file);
                    if (seen.Add(path)) result.Add(path);
                }
            }
            return result;
        }

        // "~" và "%APPDATA%", "%LOCALAPPDATA%" trong đường dẫn khai sẵn của từng công cụ.
        static string Expand(string dir, string home, string appData, string localAppData)
        {
            if (string.IsNullOrEmpty(dir)) return dir;
            if (dir.StartsWith("~") && !string.IsNullOrEmpty(home)) dir = home + dir.Substring(1);
            if (!string.IsNullOrEmpty(appData)) dir = dir.Replace("%APPDATA%", appData);
            if (!string.IsNullOrEmpty(localAppData)) dir = dir.Replace("%LOCALAPPDATA%", localAppData);
            return dir;
        }

        static readonly Regex VersionRegex = new Regex(@"\d+\.\d+\.\d+(?:[-+][\w.]+)?");

        /// <summary>"2.1.3 (Claude Code)" → "2.1.3". null nếu không thấy số version.</summary>
        public static string ParseVersion(string output)
        {
            var match = VersionRegex.Match(output ?? "");
            return match.Success ? match.Value : null;
        }

        /// <summary>
        /// Đặt một tham số vào dòng lệnh Windows đúng luật tách tham số của chương trình C/C++/.NET:
        /// bọc ngoặc kép khi có khoảng trắng, thoát dấu " và dấu \ đứng trước nó.
        /// </summary>
        public static string Quote(string argument)
        {
            if (string.IsNullOrEmpty(argument)) return "\"\"";
            if (argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return argument;

            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in argument)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', backslashes);
                    sb.Append(c);
                }
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
