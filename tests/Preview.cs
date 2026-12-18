using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;

namespace YingCi
{
    internal static class Preview
    {
        private static byte[] Render(FrameworkElement el, int pixels)
        {
            double scale = pixels / el.ActualWidth;
            var image = new RenderTargetBitmap(pixels, (int)Math.Round(el.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            image.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                var application = new Application();
                var app = new App();
                var content = (Viewbox)app.Win.Content;
                var frame = (Border)content.Child;
                content.Measure(new Size(716,636));
                content.Arrange(new Rect(0,0,716,636));
                content.UpdateLayout();
                File.WriteAllBytes("build/window.png", Render(frame,716));
                if (args.Length != 0)
                {
                    string target = Path.GetFullPath(args[0]);
                    string folder = Path.Combine(Paths.Root, "build", "window-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    string film = Path.Combine(folder, "测试 电影.mkv");
                    File.Copy(target, film);
                    var run = (Button)app.Win.FindName("Start");
                    var stage = (TextBlock)app.Win.FindName("Stage");
                    var subtitle = (TextBlock)app.Win.FindName("Detail");
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                    var start = DateTime.Now;
                    int step = 0;
                    Action<string> capture = name => {
                        content.Measure(new Size(716,636));
                        content.Arrange(new Rect(0,0,716,636));
                        content.UpdateLayout();
                        File.WriteAllBytes("build/" + name + ".png", Render(frame,716));
                    };
                    timer.Tick += delegate {
                        if ((DateTime.Now - start).TotalSeconds > 160 || stage.Text == "未能完成" || stage.Text == "请重新选择文件")
                        {
                            Console.Error.WriteLine(stage.Text + " " + subtitle.Text);
                            application.Shutdown(1);
                            return;
                        }
                        if (step == 0 && run.IsEnabled)
                        {
                            capture("selected");
                            Console.WriteLine("Audio: " + ((TextBlock)app.Win.FindName("TrackText")).Text);
                            run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            step = 1;
                        }
                        else if (step == 1 && stage.Text.Contains("识别日语"))
                        {
                            capture("progress");
                            step = 2;
                        }
                        else if (step > 0 && stage.Text == "字幕已生成")
                        {
                            capture("result");
                            ((Button)app.Win.FindName("Extra")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Console.WriteLine("Output: " + subtitle.Text);
                            application.Shutdown(Directory.GetFiles(folder,"*.srt").Length == 2 ? 0 : 1);
                        }
                    };
                    timer.Start();
                    application.Startup += delegate { app.Load(film); };
                    return application.Run();
                }
                byte[] icon = Render((Border)app.Win.FindName("Logo"), 256);
                using (var b = new BinaryWriter(File.Create("build/app.ico")))
                {
                    b.Write(new byte[] {0,0,1,0,1,0,0,0,0,0,1,0,32,0});
                    b.Write(icon.Length); b.Write(22); b.Write(icon);
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
