using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("映词 · 中文字幕助手")]
[assembly: AssemblyProduct("映词")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace YingCi
{
    internal sealed class App
    {
        internal readonly Window Win;
        private Media media;
        private Track selected;
        private string custom;
        private bool busy, closing;
        private CancellationTokenSource cancel, inspecting;
        private Job done;
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private T Find<T>(string name) where T : class { return (T)Win.FindName(name); }
        private Button Btn(string name) { return Find<Button>(name); }
        private TextBlock Txt(string name) { return Find<TextBlock>(name); }
        private string Folder { get { return custom ?? (media == null ? "" : Path.GetDirectoryName(media.Input)); } }
        private void Show(string name, bool value)
        {
            Find<UIElement>(name).Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }
        private static Brush ColorOf(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }

        [STAThread]
        public static void Main(string[] args)
        {
            try
            {
                var application = new Application();
                var app = new App();
                if (args.Length > 0) app.Win.ContentRendered += delegate { app.Load(args[0]); };
                application.Run(app.Win);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.GetBaseException().Message, "映词 · 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal App()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("YingCi.Main.xaml"))
                Win = (Window)XamlReader.Load(stream);
            double scale = Math.Min(1, Math.Min((SystemParameters.WorkArea.Width - 16) / Win.Width,
                                                (SystemParameters.WorkArea.Height - 16) / Win.Height));
            Win.Width *= scale;
            Win.Height *= scale;
            var wave = new StringBuilder();
            int[] heights = { 3, 8, 5, 15, 26, 12, 17, 41, 26, 11, 30, 21 };
            for (int i = 0; i < heights.Length; i++)
                foreach (int x in new[] { 2 + i * 6, 240 - i * 6 })
                    wave.AppendFormat(CultureInfo.InvariantCulture, "M{0},{1} v{2} ", x, 38 - heights[i] / 2, heights[i]);
            Find<System.Windows.Shapes.Path>("Wave").Data = Geometry.Parse(wave.ToString());
            string missing = Paths.Missing(false);
            if (missing != null)
            {
                Txt("ReadyText").Text = "检查组件";
                Txt("ReadyText").ToolTip = missing;
                Find<Ellipse>("ReadyDot").Fill = Brushes.Orange;
            }
            Find<Grid>("TitleBar").MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                if (e.LeftButton == MouseButtonState.Pressed) Win.DragMove();
            };
            Btn("Close").Click += delegate { Win.Close(); };
            Btn("Minimize").Click += delegate { Win.WindowState = WindowState.Minimized; };
            Btn("Help").Click += delegate {
                Safe(() => Process.Start("notepad.exe", Child.Q(Path.Combine(Paths.Root, "使用说明.txt"))));
            };
            Btn("Pick").Click += delegate { Pick(); };
            Btn("Change").Click += delegate { Pick(); };
            Find<Grid>("Drop").MouseLeftButtonDown += delegate { Pick(); };
            Win.PreviewDragOver += delegate(object s, DragEventArgs e) {
                bool ok = !busy && e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
                if (ok) Find<Rectangle>("Outline").Stroke = ColorOf("#AAF9DC");
                e.Handled = true;
            };
            Win.DragLeave += delegate { ResetOutline(); };
            Win.Drop += delegate(object s, DragEventArgs e) {
                ResetOutline();
                if (busy || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files.Length != 1) { Alert("请一次拖入一个视频或日文 SRT。"); return; }
                Load(files[0]);
            };
            Btn("Tracks").Click += delegate { Tracks(); };
            Btn("Browse").Click += delegate { Browse(); };
            Btn("Start").Click += delegate { Start(); };
            Btn("Extra").Click += delegate { Safe(SaveOther); };
            Btn("Locate").Click += delegate { Safe(() => Process.Start("explorer.exe", "/select," + Child.Q(done.Output))); };
            Win.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                if (inspecting != null) inspecting.Cancel();
                if (!busy) return;
                e.Cancel = true;
                if (MessageBox.Show(Win, "要停止当前任务并退出吗？已完成的片段会保存在本机，重新选择同一文件和音轨可继续。",
                    "映词", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                { closing = true; cancel.Cancel(); }
            };
            Win.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control && !busy) { e.Handled = true; Pick(); }
            };
            timer.Tick += delegate { Txt("FootMain").Text = "已用时  " + Srt.Time(elapsed.ElapsedMilliseconds).Split(',')[0]; };
            UpdateTrack();
        }

        private void Alert(string text) { MessageBox.Show(Win, text, "映词", MessageBoxButton.OK, MessageBoxImage.Information); }
        private void Safe(Action action) { try { action(); } catch (Exception e) { Alert(e.Message); } }
        private void ResetOutline() { Find<Rectangle>("Outline").Stroke = ColorOf("#62578E"); }
        private void Pick()
        {
            if (busy) return;
            var dial = new OpenFileDialog { Title = "选择日语电影或日文字幕", CheckFileExists = true,
                Filter = "视频、音频或日文字幕|*.mp4;*.mkv;*.avi;*.mov;*.m4v;*.webm;*.flv;*.wmv;*.ts;*.m2ts;*.mpg;*.mpeg;*.vob;*.rmvb;*.mp3;*.flac;*.wav;*.m4a;*.srt|日文字幕|*.srt|所有文件|*.*" };
            if (dial.ShowDialog(Win) == true) Load(dial.FileName);
        }

        private void UpdateTrack()
        {
            bool multiple = media != null && media.Tracks.Count > 1;
            Show("Chevron", multiple);
            Btn("Tracks").IsHitTestVisible = Btn("Tracks").Focusable = multiple;
            Txt("TrackText").Text = media == null ? "自动选择日语音轨" :
                (media.IsSrt ? "日文字幕，无需识别" : selected.ToString());
        }
        private void Tracks()
        {
            if (media == null || media.Tracks.Count < 2) return;
            var menu = new ContextMenu { PlacementTarget = Btn("Tracks"),
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (Track item in media.Tracks)
            {
                var option = new MenuItem { Header = item.ToString(), IsChecked = item == selected };
                option.Click += delegate { selected = item; UpdateTrack(); Ready(); };
                menu.Items.Add(option);
            }
            menu.IsOpen = true;
        }
        private void Browse()
        {
            using (var dialog = new Forms.FolderBrowserDialog {
                Description = "选择字幕保存目录", SelectedPath = Folder, ShowNewFolderButton = true })
            {
                if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
                custom = dialog.SelectedPath;
                UpdateFolder();
            }
        }
        private void UpdateFolder()
        {
            Txt("FolderName").Text = custom ?? "与原文件相同";
            Txt("FolderName").ToolTip = Folder;
        }
        private void Info(string stage, string detail)
        {
            Txt("Stage").Text = stage;
            Txt("Detail").Text = detail;
            Txt("Detail").ToolTip = detail;
        }
        private void Ready()
        {
            Show("Progress", false);
            Txt("Pct").Text = "";
            Info("准备就绪", media.IsSrt ? "沿用原字幕时间轴，直接翻译日文对白。" :
                "识别日语原声，再逐句翻译成简体中文。生成期间可以最小化窗口。");
            string problem = Paths.Missing(media.IsSrt);
            if (problem != null) Info("组件缺失", problem);
            Btn("Start").IsEnabled = problem == null;
        }

        internal async void Load(string path)
        {
            if (busy) return;
            if (inspecting != null) inspecting.Cancel();
            var local = new CancellationTokenSource();
            inspecting = local;
            done = null;
            media = null;
            selected = null;
            UpdateTrack();
            Show("TaskPanel", true);
            Show("Drop", false);
            Show("Progress", false);
            Show("Locate", false);
            Show("Extra", false);
            Show("Change", true);
            Find<Border>("Options").IsEnabled = true;
            Find<Border>("Options").Opacity = 1;
            Btn("Start").IsEnabled = false;
            Txt("GoText").Text = "开始生成";
            Txt("GoIcon").Text = "\uE945";
            Txt("FileName").Text = Path.GetFileName(path);
            Txt("FileName").ToolTip = path;
            Txt("Meta").Text = "检查文件中…";
            Txt("Pct").Text = "";
            Txt("FootMain").Text = "SRT 字幕  ·  UTF-8";
            Txt("FootSub").Text = "仅在本机处理，保留原视频和已有字幕";
            Info("正在读取文件", "");
            try
            {
                var input = await Task.Run(() => Media.Inspect(path, local.Token));
                if (local.IsCancellationRequested) return;
                media = input;
                selected = media.DefaultTrack;
                UpdateTrack();
                UpdateFolder();
                Txt("FileIcon").Text = media.IsSrt ? "\uE8A5" : "\uE714";
                Txt("Meta").Text = media.IsSrt ? "SRT  ·  日文原稿" :
                    String.Format("{0}  ·  {1} 条音轨  ·  {2}", Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),
                        media.Tracks.Count, media.Duration > 0 ? Srt.Time(media.Duration).Split(',')[0] : "本地文件");
                Ready();
            }
            catch (Exception e)
            {
                if (!local.IsCancellationRequested)
                {
                    Txt("Meta").Text = "无法读取";
                    Info("请重新选择文件", e.Message);
                }
            }
            finally
            {
                if (local == inspecting) inspecting = null;
                local.Dispose();
            }
        }

        private void SaveOther()
        {
            string target = Srt.Save(media.Input, done.Folder, !done.Bilingual, done.Cues);
            Btn("Extra").IsEnabled = false;
            Txt("Detail").Text = "已另存为 " + Path.GetFileName(target);
            Txt("Detail").ToolTip = target;
        }
        private void Result(Job run)
        {
            done = run;
            Info("字幕已生成", Path.GetFileName(run.Output));
            Txt("Detail").ToolTip = run.Output;
            Txt("Pct").Text = "100%";
            Find<Border>("Fill").Width = Find<Grid>("Progress").ActualWidth;
            Txt("FootMain").Text = "共 " + run.Cues.Count + " 条字幕";
            Txt("FootSub").Text = "用时 " + Srt.Time(elapsed.ElapsedMilliseconds).Split(',')[0];
            Show("Locate", true);
            Show("Extra", true);
            Btn("Extra").IsEnabled = true;
            Btn("Extra").Content = run.Bilingual ? "另存纯中文" : "另存双语";
            bool play = !media.IsSrt && File.Exists(Paths.Player);
            Txt("GoText").Text = play ? "用 PotPlayer 播放" : "查看字幕";
            Txt("GoIcon").Text = play ? "\uE768" : "\uE8A5";
        }

        private async void Start()
        {
            if (busy)
            {
                Btn("Start").IsEnabled = false;
                Txt("GoText").Text = "正在停止";
                cancel.Cancel();
                return;
            }
            if (done != null)
            {
                Safe(() => {
                    if (!File.Exists(done.Output)) throw new IOException("找不到字幕文件，请检查是否已移动。");
                    if (!media.IsSrt && File.Exists(Paths.Player))
                        Process.Start(Paths.Player, Child.Q(media.Input) + " /sub=" + Child.Q(done.Output));
                    else Process.Start("notepad.exe", Child.Q(done.Output));
                });
                return;
            }
            if (media == null || inspecting != null) return;
            busy = true;
            cancel = new CancellationTokenSource();
            var job = new Job { Media = media, Folder = Folder, Track = selected == null ? 0 : selected.Index,
                Bilingual = Find<RadioButton>("Both").IsChecked == true, Token = cancel.Token };
            job.Report = (percent, stage, detail) => Win.Dispatcher.BeginInvoke(new Action(() => {
                if (!busy || job.Token.IsCancellationRequested) return;
                Info(stage, detail);
                Txt("Pct").Text = Math.Floor(percent) + "%";
                Find<Border>("Fill").Width = Find<Grid>("Progress").ActualWidth * percent / 100;
            }));
            Find<Border>("Options").IsEnabled = false;
            Find<Border>("Options").Opacity = 0.65;
            Show("Progress", true);
            Show("Change", false);
            Txt("GoText").Text = "取消任务";
            Txt("GoIcon").Text = "\uE71A";
            Txt("FootMain").Text = "已用时  00:00:00";
            Txt("FootSub").Text = "取消后可从已完成的片段继续";
            elapsed.Restart();
            timer.Start();
            try
            {
                await Task.Run(() => job.Run());
                Result(job);
            }
            catch (Exception ex)
            {
                bool stopped = cancel.IsCancellationRequested;
                string message = ex is UnauthorizedAccessException ? "没有写入权限，请更改字幕保存位置，或检查助手目录是否可写。" :
                    ex is System.Net.WebException ? "本地翻译引擎未响应，请关闭占用显存的程序后重试。" : ex.Message;
                Info(stopped ? "任务已取消" : "未能完成", stopped ? "再次开始时将复用已完成的片段。" : message);
                Show("Progress", false);
                Txt("Pct").Text = "";
                Txt("GoText").Text = stopped ? "继续生成" : "重试";
                Txt("GoIcon").Text = "\uE72C";
                Txt("FootSub").Text = "原文件保持不变";
                Find<Border>("Options").IsEnabled = true;
                Find<Border>("Options").Opacity = 1;
            }
            finally
            {
                timer.Stop();
                elapsed.Stop();
                busy = false;
                cancel.Dispose();
                Show("Change", true);
                Btn("Start").IsEnabled = true;
                if (closing) Win.Close();
            }
        }
    }
}
