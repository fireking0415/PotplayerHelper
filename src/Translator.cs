using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace YingCi
{
    // A private, short-lived llama.cpp process. No incoming LAN connections, no
    // system proxy, no persistent API key, and no downloads at inference time.
    internal sealed class Translator : IDisposable
    {
        private readonly string key = Guid.NewGuid().ToString("N");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly CancellationToken token;
        private Process server;
        private string endpoint;
        private CancellationTokenRegistration registration;
        private readonly StringBuilder diagnostic = new StringBuilder();

        public Translator(CancellationToken token) { this.token = token; }

        public void Start(bool cpu)
        {
            token.ThrowIfCancellationRequested();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            endpoint = "http://127.0.0.1:" + port;
            string args = "--host 127.0.0.1 --port " + port + " --offline --no-webui --no-warmup" +
                " -np 1 -c 3072 -t 6 -ngl " + (cpu ? "0" : "99") + " -m " + Child.Q(Paths.MT) +
                " --api-key " + key;
            var info = Child.StartInfo(Paths.Llama, args, Path.GetDirectoryName(Paths.Llama));
            server = new Process { StartInfo = info };
            server.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                lock (diagnostic)
                {
                    diagnostic.AppendLine(e.Data.Replace(key, "***"));
                    if (diagnostic.Length > 2600) diagnostic.Remove(0, diagnostic.Length - 2600);
                }
            };
            server.Start();
            registration = token.Register(() => Child.Stop(server));
            server.BeginErrorReadLine();
            server.BeginOutputReadLine();
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < 100)
            {
                token.ThrowIfCancellationRequested();
                if (server.HasExited)
                {
                    server.WaitForExit();
                    throw new InvalidOperationException("本地翻译引擎未能启动，请检查 runtime\\llama 文件夹。", new Exception(diagnostic.ToString()));
                }
                try
                {
                    if (Request("/health", null, 1000).Contains("ok")) return;
                }
                catch (WebException) { }
                token.WaitHandle.WaitOne(180);
            }
            throw new TimeoutException("载入翻译模型超时，请关闭其他占用显存或内存的程序再试。");
        }

        private string Request(string route, string data, int timeout)
        {
            token.ThrowIfCancellationRequested();
            var req = (HttpWebRequest)WebRequest.Create(endpoint + route);
            req.Proxy = null;
            req.AllowAutoRedirect = false;
            req.Timeout = req.ReadWriteTimeout = timeout;
            req.ServicePoint.Expect100Continue = false;
            req.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
            using (token.Register(req.Abort))
            {
                if (data != null)
                {
                    req.Method = "POST";
                    byte[] bytes = Encoding.UTF8.GetBytes(data);
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bytes.Length;
                    using (var output = req.GetRequestStream()) output.Write(bytes, 0, bytes.Length);
                }
                try
                {
                    using (var response = req.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                        return reader.ReadToEnd();
                }
                catch (WebException e)
                {
                    if (e.Response != null) e.Response.Dispose();
                    token.ThrowIfCancellationRequested();
                    throw;
                }
            }
        }

        public string Translate(Cue current, Cue previous)
        {
            string source = current.Japanese;
            if (!Regex.IsMatch(source, @"[\p{L}]")) return source;
            string context = previous == null || current.Start - previous.End > 8000 ?
                "" : previous.Japanese;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string prompt = context.Length > 0 && attempt == 0 ?
                    context + "\n参考上面的信息，把下面的文本翻译成简体中文，注意不需要翻译上文，也不要额外解释：\n" :
                    "将以下文本翻译为简体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n";
                var query = new {
                    messages = new[] { new { role = "user", content = prompt + source } },
                    max_tokens = Math.Min(1200, Math.Max(64, source.Length * 3 + 24)),
                    temperature = attempt == 0 ? 0.2 : 0.0, top_k = 20, top_p = 0.6,
                    repeat_penalty = 1.05, seed = 42, stream = false
                };
                string reply = Request("/v1/chat/completions", json.Serialize(query), 120000);
                var root = (Dictionary<string, object>)json.DeserializeObject(reply);
                var choice = (Dictionary<string, object>)((object[])root["choices"])[0];
                var message = (Dictionary<string, object>)choice["message"];
                string translated = Srt.SingleLine(Convert.ToString(message["content"]));
                if (translated.Length == 0 || (string)choice["finish_reason"] == "length") continue;
                if (attempt == 0 && (Regex.IsMatch(translated, @"[ぁ-んァ-ヺ]") ||
                    translated.Length > source.Length * 2 + 12)) continue;
                return translated;
            }
            throw new InvalidDataException("翻译未能生成完整的一句，已保留进度。请重试。");
        }

        public void Dispose()
        {
            registration.Dispose();
            if (server == null) return;
            Child.Stop(server);
            try { server.WaitForExit(3000); } catch (InvalidOperationException) { }
            server.Dispose();
            server = null;
        }
    }
}
