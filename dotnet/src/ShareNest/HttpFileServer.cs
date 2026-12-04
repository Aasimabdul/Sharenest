using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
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
        
        public static bool Running { get { lock (Gate) return _listener != null; } }

        public static void Start(string root)
        {
            lock (Gate)
            {
                if (_listener != null) return;
                Directory.CreateDirectory(root);
                string shareRoot = Path.GetFullPath(root);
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
                        do { header = await reader.ReadLineAsync().ConfigureAwait(false); }
                        while (!string.IsNullOrEmpty(header));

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

        private static void FinishFailedTransfer(string transferId, long transferred, Stopwatch timer, string status, string detail)
        {
#if ANDROID
            if (!string.IsNullOrEmpty(transferId))
                TransferHistory.Finish(transferId, status, transferred, timer?.ElapsedMilliseconds ?? 0, detail);
#endif
        }

        private static byte[] BuildDirectoryPage(string directory, string relative)
        {
            var html = new StringBuilder("<!doctype html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>ShareNest</title><h2>ShareNest</h2><ul>");
            if (!string.IsNullOrEmpty(relative))
            {
                string parent = Path.GetDirectoryName(relative) ?? "";
                html.Append("<li><a href=\"/?path=").Append(Uri.EscapeDataString(parent)).Append("\">..</a></li>");
            }
            try
            {
                foreach (string dir in Directory.GetDirectories(directory))
                {
                    string name = Path.GetFileName(dir);
                    string child = string.IsNullOrEmpty(relative) ? name : relative + Path.DirectorySeparatorChar + name;
                    html.Append("<li>📁 <a href=\"/?path=").Append(Uri.EscapeDataString(child)).Append("\">")
                        .Append(WebUtility.HtmlEncode(name)).Append("/</a></li>");
                }
                foreach (string file in Directory.GetFiles(directory))
                {
                    string name = Path.GetFileName(file);
                    string child = string.IsNullOrEmpty(relative) ? name : relative + Path.DirectorySeparatorChar + name;
                    html.Append("<li>📄 <a href=\"/?path=").Append(Uri.EscapeDataString(child)).Append("\">")
                        .Append(WebUtility.HtmlEncode(name)).Append("</a></li>");
                }
            }
            catch { }
            html.Append("</ul><small>Read-only local network access</small>");
            return Encoding.UTF8.GetBytes(html.ToString());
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