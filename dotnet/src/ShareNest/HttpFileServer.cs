using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace ShareNest
{
    /// <summary>Small read-only HTTP file browser for the selected public storage root.</summary>
    internal static class HttpFileServer
    {
        public const int Port = 8080;
        private static readonly object Gate = new object();
        private static TcpListener _listener;
        private static CancellationTokenSource _stop;
        private static string _username;
        private static string _password;
        
        public static bool Running { get { lock (Gate) return _listener != null; } }

        public static void Start(string root, string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                throw new ArgumentException("HTTP sharing requires a non-empty username and password.");
            lock (Gate)
            {
                if (_listener != null) return;
                Directory.CreateDirectory(root);
                string shareRoot = Path.GetFullPath(root);
                _username = username;
                _password = password;
                var listener = new TcpListener(IPAddress.Any, Port);
                listener.Start(16);
                _stop = new CancellationTokenSource();
                _listener = listener;
                var token = _stop.Token;
                Task.Run(() => AcceptLoop(listener, token, shareRoot));
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                if (_listener == null) return;
                try { _stop.Cancel(); } catch { }
                try { _listener.Stop(); } catch { }
                try { _stop.Dispose(); } catch { }
                _listener = null;
                _stop = null;
                _username = null;
                _password = null;
            }
        }

        private static async Task AcceptLoop(TcpListener listener, CancellationToken token, string shareRoot)
        {
            while (!token.IsCancellationRequested)
            {
                TcpClient client = null;
                try
                {
                    client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                    _ = Task.Run(() => HandleClient(client, token, shareRoot), token);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch { client?.Close(); }
            }
        }

        private static async Task HandleClient(TcpClient client, CancellationToken token, string root)
        {
            string transferId = null;
            long transferred = 0;
            Stopwatch transferTimer = null;
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 10000;
                    client.SendTimeout = 30000;
                    using (NetworkStream stream = client.GetStream())
                    using (var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true))
                    {
                        string request = await reader.ReadLineAsync().ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(request)) return;
                        string[] parts = request.Split(' ');
                        if (parts.Length < 2) { await WriteError(stream, 400, "Bad Request").ConfigureAwait(false); return; }
                        string method = parts[0].ToUpperInvariant();
                        if (method != "GET" && method != "HEAD")
                        {
                            await WriteError(stream, 405, "Method Not Allowed").ConfigureAwait(false);
                            return;
                        }
                        string header;
                        string authorization = null;
                        do
                        {
                            header = await reader.ReadLineAsync().ConfigureAwait(false);
                            if (header != null && header.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                                authorization = header.Substring("Authorization:".Length).Trim();
                        }
                        while (!string.IsNullOrEmpty(header));

                        if (!IsAuthorized(authorization))
                        {
                            await WriteUnauthorized(stream).ConfigureAwait(false);
                            return;
                        }

                        string requestPath = parts[1];
                        string rawPath = requestPath.Split('?')[0];
                        string query = requestPath.Contains("?") ? requestPath.Substring(requestPath.IndexOf('?') + 1) : "";
                        string relative = QueryValue(query, "path");
                        if (rawPath != "/" && !rawPath.StartsWith("/?")) relative = Uri.UnescapeDataString(rawPath.TrimStart('/'));
                        relative = Uri.UnescapeDataString(relative ?? string.Empty).Replace('/', Path.DirectorySeparatorChar);
                        string target = Path.GetFullPath(Path.Combine(root, relative));
                        string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                            + Path.DirectorySeparatorChar;
                        StringComparison pathComparison = OperatingSystem.IsWindows()
                            ? StringComparison.OrdinalIgnoreCase
                            : StringComparison.Ordinal;
                        if (!target.Equals(root, pathComparison)
                            && !target.StartsWith(prefix, pathComparison))
                        {
                            await WriteError(stream, 403, "Forbidden").ConfigureAwait(false);
                            return;
                        }
                        if (Directory.Exists(target))
                        {
                            byte[] html = BuildDirectoryPage(target, relative);
                            await WriteResponse(stream, 200, "OK", "text/html; charset=utf-8", html.Length, method == "GET").ConfigureAwait(false);
                            if (method == "GET") await stream.WriteAsync(html, 0, html.Length, token).ConfigureAwait(false);
                            return;
                        }
                        if (!File.Exists(target)) { await WriteError(stream, 404, "Not Found").ConfigureAwait(false); return; }
                        var info = new FileInfo(target);
                        await WriteResponse(stream, 200, "OK", ContentType(target), info.Length, method == "GET").ConfigureAwait(false);
                        if (method == "GET")
                        {
#if ANDROID
                            transferId = TransferHistory.Begin("HTTP", relative, info.Length);
#endif
                            transferTimer = Stopwatch.StartNew();
                            using (var file = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                            {
                                var buffer = new byte[65536];
                                int read;
                                while ((read = await file.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                                {
                                    await stream.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                                    transferred += read;
#if ANDROID
                                    TransferHistory.UpdateProgress(transferId, transferred, info.Length);
#endif
                                }
                            }
                            transferTimer.Stop();
#if ANDROID
                            TransferHistory.Finish(transferId, "Completed", transferred, transferTimer.ElapsedMilliseconds);
                            transferId = null;
#endif
                        }
                    }
                }
                catch (OperationCanceledException ex)
                {
                    FinishFailedTransfer(transferId, transferred, transferTimer, "Interrupted", ex.Message);
                }
                catch (IOException ex)
                {
                    FinishFailedTransfer(transferId, transferred, transferTimer, "Interrupted", ex.Message);
                }
                catch (Exception ex)
                {
                    FinishFailedTransfer(transferId, transferred, transferTimer, "Failed", ex.Message);
#if ANDROID
                    Android.Util.Log.Warn("ShareNest-HTTP", ex.Message);
#else
                    Console.Error.WriteLine(ex.Message);
#endif
                }
            }
        }

        private static bool IsAuthorized(string authorization)
        {
            if (string.IsNullOrEmpty(authorization) || !authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                string supplied = Encoding.UTF8.GetString(Convert.FromBase64String(authorization.Substring(6).Trim()));
                int separator = supplied.IndexOf(':');
                if (separator < 1) return false;
                byte[] expected = Encoding.UTF8.GetBytes((_username ?? string.Empty) + ":" + (_password ?? string.Empty));
                byte[] actual = Encoding.UTF8.GetBytes(supplied);
                return CryptographicOperations.FixedTimeEquals(expected, actual);
            }
            catch { return false; }
        }

        private static async Task WriteUnauthorized(NetworkStream stream)
        {
            byte[] body = Encoding.UTF8.GetBytes("Authentication required");
            string response = "HTTP/1.1 401 Unauthorized\r\n"
                + "WWW-Authenticate: Basic realm=\"ShareNest\", charset=\"UTF-8\"\r\n"
                + "Content-Type: text/plain; charset=utf-8\r\n"
                + "Content-Length: " + body.Length + "\r\n"
                + "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] header = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(header, 0, header.Length).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        }

        private static void FinishFailedTransfer(string transferId, long transferred, Stopwatch timer, string status, string detail)
        {
#if ANDROID
            if (!string.IsNullOrEmpty(transferId))
                TransferHistory.Finish(transferId, status, transferred, timer?.ElapsedMilliseconds ?? 0, detail);
#endif
        }

        private static byte[] BuildDirectoryPage(string directory, string relative)
        {
            var html = new StringBuilder();
            html.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
            html.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            html.Append("<meta name=\"color-scheme\" content=\"dark light\"><title>ShareNest · Files</title>");
            html.Append("<style>");
            html.Append(":root{color-scheme:dark;--bg:#080d18;--panel:#101a2b;--line:#24334a;--text:#eef5ff;--muted:#92a4bf;--accent:#62e6d5;--accent2:#8aa7ff}");
            html.Append("*{box-sizing:border-box}body{margin:0;min-height:100vh;background:radial-gradient(ellipse at 10% 0%,#142746 0,transparent 42%),var(--bg);color:var(--text);font:15px/1.5 system-ui,-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif}");
            html.Append(".wrap{width:min(920px,100% - 32px);margin:0 auto;padding:36px 0 48px}.top{display:flex;align-items:center;gap:14px;margin-bottom:30px}.logo{display:grid;place-items:center;width:48px;height:48px;border-radius:15px;background:linear-gradient(135deg,var(--accent),var(--accent2));color:#07121d;font-size:25px;font-weight:900;box-shadow:0 8px 30px #62e6d522}.brand{font-size:20px;font-weight:750;letter-spacing:-.5px}.sub{color:var(--muted);font-size:13px}.hero{padding:25px;border:1px solid var(--line);border-radius:24px;background:linear-gradient(135deg,#14233aee,#0e1727ee);box-shadow:0 20px 60px #0003;margin-bottom:20px}.eyebrow{color:var(--accent);font-size:11px;font-weight:800;letter-spacing:1.7px;text-transform:uppercase}.hero h1{margin:7px 0 5px;font-size:clamp(25px,5vw,36px);letter-spacing:-1.2px;overflow-wrap:anywhere}.path{color:var(--muted);overflow-wrap:anywhere}.toolbar{display:flex;justify-content:space-between;align-items:center;gap:12px;margin:24px 2px 12px}.toolbar h2{font-size:16px;margin:0}.count{color:var(--muted);font-size:12px}.files{display:grid;gap:9px}.item{display:flex;align-items:center;gap:14px;padding:14px 16px;border:1px solid var(--line);border-radius:16px;background:#0f1929d9;text-decoration:none;color:var(--text);transition:border-color .15s,transform .15s,background .15s;min-width:0}.item:hover{border-color:#62e6d588;background:#14243a;transform:translateY(-1px)}.glyph{flex:0 0 42px;width:42px;height:42px;display:grid;place-items:center;border-radius:13px;background:#1a2b42;font-size:21px}.folder .glyph{background:#183b43;color:var(--accent)}.details{min-width:0;flex:1}.name{font-weight:650;overflow-wrap:anywhere}.meta{font-size:12px;color:var(--muted);margin-top:2px}.arrow{color:var(--muted);font-size:20px}.empty{padding:32px;text-align:center;color:var(--muted);border:1px dashed var(--line);border-radius:16px}.footer{margin-top:24px;text-align:center;color:var(--muted);font-size:12px}.back{display:inline-flex;align-items:center;gap:7px;color:var(--accent);text-decoration:none;font-size:13px;font-weight:650;margin-top:16px}.back:hover{text-decoration:underline}@media(min-width:680px){.files{grid-template-columns:repeat(2,minmax(0,1fr))}.item{align-items:flex-start}.hero{padding:32px}}.tools{display:flex;gap:10px;flex:1;flex-wrap:wrap}.search{min-width:180px;flex:1;padding:11px 13px;border:1px solid var(--line);border-radius:12px;background:#0a1220;color:var(--text);font:inherit;outline:none}.search:focus,.filter:focus{border-color:var(--accent);box-shadow:0 0 0 3px #62e6d51a}.filter{padding:11px 12px;border:1px solid var(--line);border-radius:12px;background:#0a1220;color:var(--text);font:inherit}.item[hidden]{display:none}.toolbar{flex-wrap:wrap}.result-count{width:100%;color:var(--muted);font-size:12px}.empty-search{display:none;padding:24px;text-align:center;color:var(--muted);border:1px dashed var(--line);border-radius:16px}.empty-search.show{display:block}.refresh{padding:10px 13px;border:1px solid var(--line);border-radius:12px;background:var(--panel);color:var(--text);font:inherit;cursor:pointer}.refresh:hover{border-color:var(--accent)}@media(max-width:420px){.wrap{width:calc(100% - 22px);padding-top:22px}.hero{padding:20px}.tools{width:100%}.search{min-width:0;width:100%}.filter{flex:1}}@media(prefers-reduced-motion:reduce){*,*::before,*::after{transition:none!important;scroll-behavior:auto!important}}");
            html.Append("</style></head><body><main class=\"wrap\">");
            html.Append("<header class=\"top\"><div class=\"logo\">S</div><div><div class=\"brand\">ShareNest</div><div class=\"sub\">Local network file sharing</div></div></header>");
            html.Append("<section class=\"hero\"><div class=\"eyebrow\">Your shared files</div><h1>Browse your files.</h1><div class=\"path\">");
            html.Append(string.IsNullOrEmpty(relative) ? "Home / Shared folder" : "Home / " + WebUtility.HtmlEncode(relative.Replace(Path.DirectorySeparatorChar, '/')));
            html.Append("</div>");
            if (!string.IsNullOrEmpty(relative))
            {
                string parent = Path.GetDirectoryName(relative) ?? "";
                html.Append("<a class=\"back\" href=\"/?path=").Append(Uri.EscapeDataString(parent)).Append("\">← Back to parent folder</a>");
            }
            html.Append("</section><div class=\"toolbar\"><h2>Files and folders</h2><span class=\"count\">Read-only</span><div class=\"tools\"><input id=\"fileSearch\" class=\"search\" type=\"search\" placeholder=\"Search files and folders…\" aria-label=\"Search files and folders\" autocomplete=\"off\"><select id=\"fileType\" class=\"filter\" aria-label=\"Filter file type\"><option value=\"all\">All items</option><option value=\"folder\">Folders</option><option value=\"image\">Images</option><option value=\"video\">Videos</option><option value=\"audio\">Audio</option><option value=\"document\">Documents</option><option value=\"other\">Other files</option></select><button id=\"refreshFiles\" class=\"refresh\" type=\"button\">Refresh</button></div><span id=\"resultCount\" class=\"result-count\" aria-live=\"polite\">Loading items…</span></div><section class=\"files\">");
            int count = 0;
            try
            {
                foreach (string dir in Directory.GetDirectories(directory))
                {
                    string name = Path.GetFileName(dir);
                    string child = string.IsNullOrEmpty(relative) ? name : relative + Path.DirectorySeparatorChar + name;
                    html.Append("<a class=\"item folder\" href=\"/?path=").Append(Uri.EscapeDataString(child)).Append("\"><span class=\"glyph\">📁</span><span class=\"details\"><span class=\"name\">")
                        .Append(WebUtility.HtmlEncode(name)).Append("</span><span class=\"meta\">Folder</span></span><span class=\"arrow\">›</span></a>");
                    count++;
                }
                foreach (string file in Directory.GetFiles(directory))
                {
                    string name = Path.GetFileName(file);
                    string child = string.IsNullOrEmpty(relative) ? name : relative + Path.DirectorySeparatorChar + name;
                    string size = FormatFileSize(new FileInfo(file).Length);
                    html.Append("<a class=\"item\" href=\"/?path=").Append(Uri.EscapeDataString(child)).Append("\"><span class=\"glyph\">📄</span><span class=\"details\"><span class=\"name\">")
                        .Append(WebUtility.HtmlEncode(name)).Append("</span><span class=\"meta\">File · ").Append(size).Append("</span></span><span class=\"arrow\">↓</span></a>");
                    count++;
                }
            }
            catch { }
            if (count == 0) html.Append("<div class=\"empty\">This folder is empty.</div>");
            html.Append("</section><div id=\"emptySearch\" class=\"empty-search\">No items match your search.</div><footer class=\"footer\">ShareNest · Read-only access · Keep your access link private</footer></main><script>(()=>{const q=document.getElementById(\"fileSearch\"),type=document.getElementById(\"fileType\"),list=document.querySelector(\".files\"),count=document.getElementById(\"resultCount\"),empty=document.getElementById(\"emptySearch\"),refresh=document.getElementById(\"refreshFiles\"),items=[...list.querySelectorAll(\".item\")];const ext=n=>(n.split(\".\").pop()||\"\").toLowerCase();const category=a=>{if(a.classList.contains(\"folder\"))return \"folder\";const e=ext(a.querySelector(\".name\")?.textContent||\"\");if([\"jpg\",\"jpeg\",\"png\",\"gif\",\"webp\",\"svg\",\"bmp\",\"heic\"].includes(e))return \"image\";if([\"mp4\",\"mkv\",\"mov\",\"webm\",\"avi\",\"3gp\",\"mpeg\",\"mpg\",\"m4v\"].includes(e))return \"video\";if([\"mp3\",\"m4a\",\"aac\",\"wav\",\"flac\",\"ogg\",\"opus\"].includes(e))return \"audio\";if([\"pdf\",\"txt\",\"doc\",\"docx\",\"xls\",\"xlsx\",\"ppt\",\"pptx\",\"csv\",\"rtf\"].includes(e))return \"document\";return \"other\"};function apply(){const term=q.value.trim().toLocaleLowerCase();let visible=0;for(const item of items){const name=(item.querySelector(\".name\")?.textContent||\"\").toLocaleLowerCase(),show=(!term||name.includes(term))&&(type.value===\"all\"||category(item)===type.value);item.hidden=!show;if(show)visible++}count.textContent=visible+\" of \"+items.length+\" items\";empty.classList.toggle(\"show\",visible===0&&items.length>0)}q.addEventListener(\"input\",apply);type.addEventListener(\"change\",apply);refresh.addEventListener(\"click\",()=>location.reload());apply()})();</script></body></html>");
            return Encoding.UTF8.GetBytes(html.ToString());
        }

        private static string FormatFileSize(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
            return unit == 0 ? size.ToString("0") + " " + units[unit] : size.ToString("0.##") + " " + units[unit];
        }

        private static string QueryValue(string query, string name)
        {
            foreach (string pair in query.Split('&'))
            {
                string[] item = pair.Split(new[] { '=' }, 2);
                if (item.Length == 2 && Uri.UnescapeDataString(item[0]) == name) return item[1];
            }
            return string.Empty;
        }

        private static string ContentType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".mp3": return "audio/mpeg";
                case ".m4a": return "audio/mp4";
                case ".mp4": return "video/mp4";
                case ".mkv": return "video/x-matroska";
                case ".pdf": return "application/pdf";
                case ".txt": return "text/plain; charset=utf-8";
                default: return "application/octet-stream";
            }
        }

        private static async Task WriteError(NetworkStream stream, int code, string reason)
        {
            byte[] body = Encoding.UTF8.GetBytes(reason);
            await WriteResponse(stream, code, reason, "text/plain; charset=utf-8", body.Length, true).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        }

        private static async Task WriteResponse(NetworkStream stream, int code, string reason, string type, long length, bool bodyFollows)
        {
            string response = "HTTP/1.1 " + code + " " + reason + "\r\n"
                + "Content-Type: " + type + "\r\n"
                + "Content-Length: " + length + "\r\n"
                + "X-Content-Type-Options: nosniff\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(response);
            await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }
    }
}