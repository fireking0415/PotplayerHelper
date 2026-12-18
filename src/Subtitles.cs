using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace YingCi
{
    internal sealed class Cue
    {
        public long Start, End;
        public string Japanese, Chinese;

        public Cue(long start, long end, string japanese)
        {
            Start = start;
            End = end;
            Japanese = japanese;
        }
    }

    internal static class Srt
    {
        internal static readonly Encoding Utf8 = new UTF8Encoding(false);
        private static readonly Regex Timing = new Regex(
            @"^(\d+:[0-5]?\d:[0-5]?\d[,.]\d{1,3})\s*-->\s*(\d+:[0-5]?\d:[0-5]?\d[,.]\d{1,3})(?:\s+.*)?$");

        public static string Time(long ms)
        {
            return String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}",
                ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000);
        }

        internal static long Milliseconds(string value)
        {
            string[] n = value.Split(':', '.', ',');
            return checked(((Int64.Parse(n[0]) * 60 + Int32.Parse(n[1])) * 60 + Int32.Parse(n[2])) * 1000 +
                Int32.Parse(n[3].PadRight(3, '0').Substring(0, 3)));
        }

        public static List<Cue> Read(string path, bool recognition)
        {
            var result = new List<Cue>();
            if (new FileInfo(path).Length > 32 * 1024 * 1024)
                throw new InvalidDataException("字幕文件过大，请检查是否为日文 SRT。");
            string text;
            try { text = File.ReadAllText(path, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { text = File.ReadAllText(path, Encoding.GetEncoding(932)); }
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (text.Length == 0 && recognition) return result;
            foreach (string block in Regex.Split(text, @"\n[ \t]*\n+"))
            {
                string[] lines = block.Trim().Split('\n');
                int index = Regex.IsMatch(lines[0].Trim(), @"^\d+$") ? 1 : 0;
                Match m = index < lines.Length ? Timing.Match(lines[index].Trim()) : Match.Empty;
                if (!m.Success || lines.Skip(index + 1).Any(x => Timing.IsMatch(x.Trim())))
                    throw new InvalidDataException("第 " + (result.Count + 1) + " 条附近的时间轴格式错误，请检查 SRT 文件。");
                long from = Milliseconds(m.Groups[1].Value), to = Milliseconds(m.Groups[2].Value);
                string line = String.Join(" ", lines.Skip(index + 1));
                line = Regex.Replace(line, @"</?(?:i|b|u|font)(?:\s[^>]*)?>|\{\\[^}]*\}", "", RegexOptions.IgnoreCase);
                line = SingleLine(line);
                if (line.Length == 0 || to <= from) continue;
                if (line.Length > 750) throw new InvalidDataException("单条字幕过长，请先拆分为短句。");
                result.Add(new Cue(from, to, line));
            }
            if (!recognition && result.Count == 0) throw new InvalidDataException("没有读到有效的日文字幕。");
            return result;
        }

        public static string SingleLine(string line)
        {
            return Regex.Replace(line, @"\s+", " ").Trim();
        }

        public static string Format(IEnumerable<Cue> cues, bool sourceOnly, bool bilingual)
        {
            var sb = new StringBuilder();
            int index = 0;
            foreach (Cue cue in cues)
            {
                sb.AppendLine((++index).ToString(CultureInfo.InvariantCulture));
                sb.AppendLine(Time(cue.Start) + " --> " + Time(cue.End));
                if (!sourceOnly)
                {
                    if (String.IsNullOrWhiteSpace(cue.Chinese))
                        throw new InvalidDataException("第 " + index + " 句还未译完，已保留进度。");
                    sb.AppendLine(cue.Chinese);
                }
                if (sourceOnly || bilingual) sb.AppendLine(cue.Japanese);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        // Stage in the destination directory. File.Move refuses an existing target even
        // if another process created it after the preview was shown.
        public static string Save(string input, string folder, bool bilingual, List<Cue> cues)
        {
            string name = Path.Combine(folder, Path.GetFileNameWithoutExtension(input));
            string tmp = Path.Combine(folder, ".yingci-" + Guid.NewGuid().ToString("N") + ".tmp");
            string suffix = bilingual ? ".zh-ja" : ".zh-CN";
            try
            {
                File.WriteAllText(tmp, Format(cues, false, bilingual), new UTF8Encoding(true));
                for (int i = 0; i < 1000; i++)
                {
                    string output = name + (i == 0 ? "" : suffix + (i == 1 ? "" : "." + i)) + ".srt";
                    if (File.Exists(output)) continue;
                    try { File.Move(tmp, output); return output; }
                    catch (IOException) { if (!File.Exists(output)) throw; }
                }
                throw new IOException("同名字幕太多，请另选输出目录。");
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
