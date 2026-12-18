using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace YingCi
{
    internal static class Paths
    {
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Player = FindPlayer();
        public static readonly string Whisper = Path.Combine(Path.GetDirectoryName(Player), @"Module\Whisper");
        public static readonly string Ffmpeg = Path.Combine(Root, @"runtime\ffmpeg.exe");
        public static readonly string Llama = Path.Combine(Root, @"runtime\llama\llama-server.exe");
        public static readonly string ASR = Path.Combine(Root, @"models\ggml-large-v3-turbo-q5_0.bin");
        public static readonly string MT = Path.Combine(Root, @"models\HY-MT1.5-1.8B-Q4_K_M.gguf");
        public static readonly string Vad = Path.Combine(Whisper, "whisper.bin");

        private static string FindPlayer()
        {
            var folders = new List<string> { @"D:\software\PotPlayer" };
            foreach (string sub in new[] { "PotPlayer", "PotPlayer-64", "PotPlayer64" })
            {
                string key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + sub;
                try
                {
                    string exe = Registry.GetValue(key, "DisplayIcon", "") as string;
                    if (!String.IsNullOrEmpty(exe)) folders.Add(Path.GetDirectoryName(exe.Split(',')[0].Trim('"')));
                }
                catch (Exception) { }
            }
            foreach (string env in new[] { "ProgramFiles", "ProgramFiles(x86)" })
                folders.Add(Path.Combine(Environment.GetEnvironmentVariable(env) ?? "", @"DAUM\PotPlayer"));
            foreach (string folder in folders)
                foreach (string file in new[] { "PotPlayerMini64.exe", "PotPlayerMini.exe" })
                    if (!String.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, file)))
                        return Path.Combine(folder, file);
            return Path.Combine(folders[0], "PotPlayerMini.exe");
        }

        public static string Engine(bool cpu)
        {
            return Path.Combine(Whisper, cpu ? "CPU" : "Vulkan", "main64.exe");
        }

        public static string Missing(bool srt)
        {
            if (!File.Exists(Llama) || !File.Exists(MT))
                return "缺少本地翻译组件。请将程序与 runtime、models 文件夹放在一起。";
            if (!srt && (!File.Exists(ASR) || !File.Exists(Ffmpeg)))
                return "找不到 Whisper 模型或 FFmpeg，请检查 models 和 runtime 文件夹。";
            if (!srt && !File.Exists(Engine(false)) && !File.Exists(Engine(true)))
                return "缺少 PotPlayer 的 Whisper 引擎，请检查播放器安装目录下的 Module\\Whisper。";
            return null;
        }
    }

    internal sealed class Track
    {
        public int Index;
        public string Language, Codec;
        public bool Japanese { get { return Language == "jpn" || Language == "ja" || Language == "jap"; } }
        public override string ToString()
        {
            string lang = Japanese ? "日语" : (String.IsNullOrEmpty(Language) || Language == "und" ? "未标注" : Language);
            return "音轨 " + (Index + 1) + "  ·  " + lang + "  " + Codec.ToUpperInvariant();
        }
    }

    internal class Media
    {
        public string Input;
        public bool IsSrt { get { return Path.GetExtension(Input).Equals(".srt", StringComparison.OrdinalIgnoreCase); } }
        public long Duration;
        public List<Track> Tracks = new List<Track>();
        public Track DefaultTrack { get { return Tracks.FirstOrDefault(t => t.Japanese) ?? Tracks.FirstOrDefault(); } }

        public static Media Inspect(string path, CancellationToken token)
        {
            var media = new Media { Input = Path.GetFullPath(path) };
            if (!File.Exists(media.Input)) throw new FileNotFoundException("找不到所选文件，请重新选择。");
            if (media.IsSrt) return media;
            if (!File.Exists(Paths.Ffmpeg)) throw new FileNotFoundException("未找到 runtime\\ffmpeg.exe。");
            // FFmpeg intentionally exits with no output file. Only stream metadata is needed.
            Child.Run(Paths.Ffmpeg, "-hide_banner -nostdin -protocol_whitelist file,pipe -i " + Child.Q(media.Input),
                Paths.Root, token, delegate(string line)
                {
                    Match d = Regex.Match(line, @"Duration:\s*(\d+:\d\d:\d\d\.\d+)");
                    if (d.Success) media.Duration = Srt.Milliseconds(d.Groups[1].Value);
                    Match t = Regex.Match(line, @"Stream #0:\d+(?:\[[^\]]+\])?(?:\(([^)]+)\))?: Audio:\s*([^\s,]+)");
                    if (t.Success) media.Tracks.Add(new Track { Index = media.Tracks.Count,
                        Language = t.Groups[1].Value.ToLowerInvariant(), Codec = t.Groups[2].Value });
                });
            if (media.Tracks.Count == 0) throw new InvalidDataException("未找到可以读取的音轨，请换一个带声音的本地视频或日文 SRT。");
            return media;
        }
    }

    internal static class Child
    {
        public static string Q(string value)
        {
            if (value.IndexOf('"') >= 0) throw new ArgumentException("文件路径不能含有双引号。");
            return "\"" + value + "\"";
        }

        public static ProcessStartInfo StartInfo(string filename, string args, string folder)
        {
            return new ProcessStartInfo(filename, args) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                RedirectStandardError = true, RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8
            };
        }

        public static void Stop(Process p)
        {
            try { if (p != null && !p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public static int Run(string filename, string args, string folder, CancellationToken token, Action<string> onError)
        {
            token.ThrowIfCancellationRequested();
            using (var p = new Process { StartInfo = StartInfo(filename, args, folder) })
            {
                Exception callbackError = null;
                p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                    if (e.Data == null || onError == null) return;
                    try { onError(e.Data); }
                    catch (Exception ex) { callbackError = ex; Stop(p); }
                };
                p.Start();
                try
                {
                    p.BeginErrorReadLine();
                    p.BeginOutputReadLine();
                    using (token.Register(() => Stop(p))) p.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (callbackError != null) throw callbackError;
                    return p.ExitCode;
                }
                finally { Stop(p); }
            }
        }
    }
}
