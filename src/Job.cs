using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace YingCi
{
    internal sealed class Job
    {
        public Media Media;
        public int Track;
        public string Folder;
        public bool Bilingual;
        public CancellationToken Token;
        public Action<double, string, string> Report;
        public List<Cue> Cues;
        public string Output;
        private string cache;

        private string CachePath()
        {
            var file = new FileInfo(Media.Input);
            string id = String.Join("|", "v1", file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, Track);
            using (var sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-", "");
                return Path.Combine(Paths.Root, "cache", hash.Substring(0, 32));
            }
        }

        public void Run()
        {
            Token.ThrowIfCancellationRequested();
            string error = Paths.Missing(Media.IsSrt);
            if (error != null) throw new InvalidOperationException(error);
            if (!Directory.Exists(Folder)) throw new DirectoryNotFoundException("输出目录不存在，请重新选择。");
            // Detect a read-only video drive before processing a feature-length film.
            string probe = Path.Combine(Folder, ".yingci-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose)) { }
            cache = CachePath();
            Directory.CreateDirectory(cache);
            FileStream gate;
            try { gate = new FileStream(Path.Combine(cache, "lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 8, FileOptions.DeleteOnClose); }
            catch (IOException) { throw new IOException("另一个窗口正在处理同一文件，请稍后重试。"); }
            using (gate)
            {
                if (Media.IsSrt) Cues = Srt.Read(Media.Input, false);
                else Cues = Recognize();
                if (Cues.Count == 0)
                {
                    ClearProgress();
                    throw new InvalidDataException("没有检测到日语对白，请确认所选音轨有人声。");
                }
                Translate();
                Token.ThrowIfCancellationRequested();
                Report(99, "保存字幕", "正在写入 UTF-8 格式的 SRT 文件");
                Output = Srt.Save(Media.Input, Folder, Bilingual, Cues);
                ClearProgress();
            }
            try { Directory.Delete(cache); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private void ClearProgress()
        {
            try
            {
                foreach (string name in Directory.GetFiles(cache, "*.done"))
                    File.Delete(name);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Commit(string path, string data)
        {
            File.WriteAllText(path + ".new", data, Srt.Utf8);
            File.Move(path + ".new", path);
        }

        private List<Cue> Recognize()
        {
            string completed = Path.Combine(cache, "source.done");
            if (File.Exists(completed)) return Srt.Read(completed, true);
            var all = new List<Cue>();
            string work = Path.Combine(cache, "audio-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                Report(0, "提取电影音轨", "只读取声音，原视频保持不变");
                string args = "-hide_banner -loglevel error -nostdin -protocol_whitelist file,pipe -i " +
                    Child.Q(Media.Input) + " -map 0:a:" + Track + " -vn -sn -dn -ac 1 -ar 16000 " +
                    "-af aresample=async=1:first_pts=0 -c:a pcm_s16le -f segment -segment_time 600 " +
                    "-segment_list clips.csv -segment_list_type csv -progress pipe:2 -nostats clip%04d.wav";
                int status = Child.Run(Paths.Ffmpeg, args, work, Token, delegate(string line) {
                    long us;
                    if (Media.Duration > 0 && line.StartsWith("out_time_us=") && Int64.TryParse(line.Substring(12), out us))
                        Report(Math.Min(5, 0.005 * us / Media.Duration), "提取电影音轨", "正在提取第 " + (Track + 1) + " 条音轨");
                });
                if (status != 0 || !File.Exists(Path.Combine(work, "clips.csv")))
                    throw new IOException("音轨提取失败，请检查影片能否正常播放及 D 盘可用空间。");
                string[] clips = File.ReadAllLines(Path.Combine(work, "clips.csv"));
                double total = Double.Parse(clips.Last().Split(',')[2], CultureInfo.InvariantCulture);
                total = Math.Max(0.01, total);
                bool cpu = !File.Exists(Paths.Engine(false));
                for (int i = 0; i < clips.Length; i++)
                {
                    Token.ThrowIfCancellationRequested();
                    string[] fields = clips[i].Split(',');
                    if (!Regex.IsMatch(fields[0], @"^clip\d+\.wav$")) throw new InvalidDataException("音频片段索引异常。");
                    long offset = (long)Math.Round(1000 * Double.Parse(fields[1], CultureInfo.InvariantCulture));
                    long end = (long)Math.Round(1000 * Double.Parse(fields[2], CultureInfo.InvariantCulture));
                    string part = Path.Combine(cache, fields[0] + ".done");
                    if (!File.Exists(part))
                    {
                        string label = "识别日语对白  " + (i + 1) + " / " + clips.Length;
                        Action<int> progress = p => {
                            double position = (offset + (end - offset) * p / 100.0);
                            Report(5 + Math.Min(60, 0.06 * position / total), label,
                                "Whisper Turbo  ·  " + (cpu ? "CPU" : "Vulkan") + "   " +
                                Srt.Time((long)position).Split(',')[0] + " / " + Srt.Time((long)(total * 1000)).Split(',')[0]);
                        };
                        string raw = Path.Combine(work, fields[0] + ".srt");
                        for (;;)
                        {
                            progress(0);
                            string whisperArgs = "-m " + Child.Q(Paths.ASR) +
                                " -l ja -t 6 -bs 3 -bo 3 -pp -osrt -of " + fields[0] + " -f " + fields[0];
                            if (File.Exists(Paths.Vad))
                                whisperArgs += " --vad -vm " + Child.Q(Paths.Vad) + " -vsd 350 -vp 180 -vmsd 20";
                            int code = Child.Run(Paths.Engine(cpu), whisperArgs, work, Token, delegate(string line) {
                                Match m = Regex.Match(line, @"progress =\s*(\d+)%");
                                if (m.Success) progress(Math.Min(100, Int32.Parse(m.Groups[1].Value)));
                            });
                            if (code == 0 && File.Exists(raw)) break;
                            if (cpu || !File.Exists(Paths.Engine(true)))
                                throw new InvalidOperationException("语音识别失败，请检查 PotPlayer 的 Whisper 组件及可用内存。");
                            cpu = true;
                            if (File.Exists(raw)) File.Delete(raw);
                        }
                        Commit(part, Srt.Format(Srt.Read(raw, true), true, false));
                    }
                    foreach (var cue in Srt.Read(part, true))
                    {
                        cue.Start += offset;
                        cue.End = Math.Min(cue.End + offset, end);
                        if (cue.End > cue.Start) all.Add(cue);
                    }
                    File.Delete(Path.Combine(work, fields[0]));
                }
                Commit(completed, Srt.Format(all, true, false));
                return all;
            }
            finally
            {
                // The working directory is unique to this run, never the movie directory.
                try
                {
                    foreach (string path in Directory.GetFiles(work)) File.Delete(path);
                    Directory.Delete(work);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private void Translate()
        {
            int start = Media.IsSrt ? 1 : 65;
            string saved = Path.Combine(cache, "translations.done");
            int index = 0;
            if (File.Exists(saved))
            {
                foreach (string row in File.ReadLines(saved, Srt.Utf8))
                {
                    if (index >= Cues.Count || !row.EndsWith("\t") || row.Length <= 1) break;
                    Cues[index++].Chinese = row.TrimEnd('\t');
                }
            }
            if (index == Cues.Count) return;
            // Retain only complete rows if the last run ended during a write.
            using (var writer = new StreamWriter(saved, false, Srt.Utf8))
            {
                for (int n = 0; n < index; n++) writer.WriteLine(Cues[n].Chinese + "\t");
                writer.AutoFlush = true;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        Report(start + (98 - start) * (double)index / Cues.Count, "载入本地翻译模型",
                            attempt == 0 ? "腾讯混元翻译  ·  共 " + Cues.Count + " 条对白" : "正在切换至 CPU 模式");
                        using (var translator = new Translator(Token))
                        {
                            translator.Start(attempt == 1);
                            while (index < Cues.Count)
                            {
                                Token.ThrowIfCancellationRequested();
                                Cue cue = Cues[index];
                                cue.Chinese = translator.Translate(cue, index == 0 ? null : Cues[index - 1]);
                                writer.WriteLine(cue.Chinese + "\t");
                                index++;
                                Report(start + (98 - start) * (double)index / Cues.Count,
                                    "翻译中文字幕  " + index + " / " + Cues.Count, cue.Chinese);
                            }
                        }
                        break;
                    }
                    catch (Exception ex)
                    {
                        Token.ThrowIfCancellationRequested();
                        if (ex is IOException || ex is InvalidDataException || attempt > 0) throw;
                    }
                }
            }
        }
    }
}
