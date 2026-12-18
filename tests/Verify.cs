using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

namespace YingCi
{
    internal static class Verify
    {
        private static void Require(bool v, string error) { if (!v) throw new Exception(error); }
        private static void Log(double p, string title, string subtitle)
        {
            Console.WriteLine("{0:0.0}% {1}  {2}", p, title, subtitle);
        }

        public static int Main(string[] args)
        {
            try
            {
                string dir = Path.Combine(Paths.Root, "build", "test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                string source = Path.Combine(dir, "对话 test.srt");
                const string srt = "1\r\n00:00:01,001 --> 00:00:02,900\r\n<i>おはようございます。</i>\r\n\r\n" +
                    "2\r\n00:00:03,500 --> 00:00:06,020\r\n昨日、映画館に行きましたか？\r\n\r\n" +
                    "3\r\n00:00:06,230 --> 00:00:07,000\r\nううん、行かなかった。\r\n";
                File.WriteAllText(source, srt, Srt.Utf8);
                var cues = Srt.Read(source, false);
                Require(cues.Count == 3 && cues[2].Start == 6230 && cues[0].Japanese == "おはようございます。", "SRT input");
                Require(Srt.Time(90001999) == "25:00:01,999", "long timestamps");
                foreach (Cue c in cues) c.Chinese = "测试";
                string out1 = Srt.Save(source, dir, true, cues);
                string out2 = Srt.Save(source, dir, true, cues);
                Require(out1 != out2 && File.ReadAllText(source) == srt && File.ReadAllText(out2).Contains("测试\r\nおはよう"), "overwrite guard");
                Console.WriteLine("SRT checks passed");
                if (args.Length == 0) return 0;
                var token = new CancellationTokenSource();
                var job = new Job { Media = Media.Inspect(source, token.Token), Folder = dir, Token = token.Token,
                    Report = (p,t,h) => { Log(p,t,h); if (p > 10) token.Cancel(); } };
                try { job.Run(); throw new Exception("cancellation failed"); } catch (OperationCanceledException) { }
                job.Token = CancellationToken.None;
                bool resumed = false;
                job.Report = (p,t,h) => { Log(p,t,h); if (p > 10 && t.Contains("载入")) resumed = true; };
                job.Run();
                Require(resumed && job.Cues.Count == 3 && File.ReadAllText(job.Output).Contains("电影") &&
                     !File.ReadAllText(job.Output).Contains("です") && File.ReadAllText(source) == srt, "resume/Chinese only");
                Console.WriteLine("Translation and resume passed");
                var film = Media.Inspect(args[0], CancellationToken.None);
                Require(film.DefaultTrack.Japanese && film.DefaultTrack.Index == 1 && film.Duration > 9000, "audio track");
                job = new Job { Media = film, Folder = dir, Track = film.DefaultTrack.Index, Bilingual = true, Report = Log };
                job.Run();
                string result = File.ReadAllText(job.Output);
                Console.WriteLine(result);
                Require(result.Contains("商人") && result.Contains("たち") && job.Cues[0].Start > 500 && job.Cues[0].End < film.Duration, "recognition");
                Console.WriteLine("Video pipeline passed");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
