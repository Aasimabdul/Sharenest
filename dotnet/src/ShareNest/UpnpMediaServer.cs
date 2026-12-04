using System;
using System.Collections.Generic;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
#if ANDROID
using Android.Content;
using Android.Net.Wifi;
#endif

namespace ShareNest
{
    // A small UPnP AV MediaServer: SSDP discovery, device/service descriptions,
    // ContentDirectory Browse, ConnectionManager discovery and HTTP media streaming.
    internal sealed class UpnpMediaServer : IDisposable
    {
        public const int HttpPort = 8200;
        public const int SsdpPort = 1900;
        private const string Group = "239.255.255.250";
        private static readonly HashSet<string> MediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".m4a", ".aac", ".wav", ".flac", ".ogg", ".opus",
            ".mp4", ".m4v", ".mov", ".mkv", ".avi", ".webm",
            ".jpg", ".jpeg", ".png", ".gif", ".bmp"
        };
        private readonly string _root;
        private readonly string _uuid = "uuid:" + Guid.NewGuid().ToString("D");
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly TcpListener _http;
        private UdpClient _ssdp;
        private readonly Func<string> _lanAddressProvider;
#if ANDROID
        private WifiManager.MulticastLock _multicastLock;
#endif
        private Task _httpLoop;
        private Task _ssdpLoop;
        private volatile bool _started;

        public bool IsRunning { get { return _started && _httpLoop != null && !_httpLoop.IsCompleted && _ssdpLoop != null && !_ssdpLoop.IsCompleted; } }
        public event Action<Exception> Failed;

        private void ReportFailure(Exception error)
        {
            _started = false;
            try { Failed?.Invoke(error); } catch { }
        }

        public UpnpMediaServer(string root, Func<string> lanAddressProvider = null)
        {
            _root = Path.GetFullPath(root);
            Directory.CreateDirectory(_root);
            _http = new TcpListener(IPAddress.Any, HttpPort);
            _lanAddressProvider = lanAddressProvider ?? ShareAddress.DiscoverLanIpv4;
        }

#if ANDROID
        public UpnpMediaServer(Context context, string root)
            : this(root, ShareAddress.DiscoverLanIpv4)
        {
            var wifi = context.GetSystemService(Context.WifiService) as WifiManager;
            if (wifi != null)
            {
                _multicastLock = wifi.CreateMulticastLock("ShareNest-UPnP");
                _multicastLock.SetReferenceCounted(false);
                _multicastLock.Acquire();
            }
        }
#endif

        public void Start()
        {
            _http.Start(16);
            try
            {
                var ssdp = new UdpClient(AddressFamily.InterNetwork);
                ssdp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                ssdp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
                ssdp.Client.Bind(new IPEndPoint(IPAddress.Any, SsdpPort));
                ssdp.JoinMulticastGroup(IPAddress.Parse(Group));
                _ssdp = ssdp;
                _started = true;
                _httpLoop = Task.Run(HttpLoop);
                _ssdpLoop = Task.Run(SsdpLoop);
                Task.Run(AnnounceAlive);
            }
            catch
            {
                _started = false;
                try { _http.Stop(); } catch { }
                try { _ssdp?.Close(); } catch { }
                _ssdp = null;
                throw;
            }
        }

        public void Dispose()
        {
            _started = false;
            _stop.Cancel();
            try { _http.Stop(); } catch { }
            try { _ssdp?.Close(); } catch { }
#if ANDROID
            try { if (_multicastLock?.IsHeld == true) _multicastLock.Release(); } catch { }
            _multicastLock = null;
#endif
        }

        private async Task HttpLoop()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client = null;
                try
                {
                    client = await _http.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                    _ = HandleClient(client);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex)
                {
                    client?.Close();
                    if (!_stop.IsCancellationRequested)
                    {
                        ReportFailure(ex);
                        break;
                    }
                }
            }
        }

        private async Task HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 15000;
                    var stream = client.GetStream();
                    string request = await ReadLine(stream, _stop.Token).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(request)) return;
                    var parts = request.Split(' ');
                    if (parts.Length != 3) { await Reply(stream, 400, "Bad Request", "text/plain", ""); return; }
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int headerBytes = 0;
                    while (true)
                    {
                        string line = await ReadLine(stream, _stop.Token).ConfigureAwait(false);
                        if (line == null || line.Length == 0) break;
                        headerBytes += line.Length;
                        if (headerBytes > 16384) { await Reply(stream, 431, "Too Large", "text/plain", ""); return; }
                        int colon = line.IndexOf(':');
                        if (colon > 0) headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
                    }
                    string path = parts[1].Split('?')[0];
                    if (parts[0] == "GET" || parts[0] == "HEAD")
                    {
                        string body = path switch
                        {
                            "/device.xml" => DeviceDescription(),
                            "/ContentDirectory.xml" => ServiceDescription(true),
                            "/ConnectionManager.xml" => ServiceDescription(false),
                            _ => null
                        };
                        if (body != null)
                        {
                            await Reply(stream, 200, "OK", "text/xml; charset=utf-8", parts[0] == "HEAD" ? "" : body);
                            return;
                        }
                        if (path == "/media") { await ServeMedia(stream, parts[1], headers, parts[0] == "HEAD").ConfigureAwait(false); return; }
                        await Reply(stream, 404, "Not Found", "text/plain", "");
                        return;
                    }
                    if (parts[0] == "POST")
                    {
                        int length = 0;
                        if (headers.TryGetValue("Content-Length", out var cl)) int.TryParse(cl, out length);
                        if (length < 0 || length > 65536) { await Reply(stream, 413, "Too Large", "text/plain", ""); return; }
                        byte[] bodyBytes = await ReadExact(stream, length, _stop.Token).ConfigureAwait(false);
                        string xml = Encoding.UTF8.GetString(bodyBytes);
                        if (path == "/ContentDirectory/control")
                        {
                            await Reply(stream, 200, "OK", "text/xml; charset=utf-8", BrowseSoap(xml, headers));
                            return;
                        }
                        if (path == "/ConnectionManager/control")
                        {
                            await Reply(stream, 200, "OK", "text/xml; charset=utf-8", ConnectionSoap(xml));
                            return;
                        }
                    }
                    await Reply(stream, 405, "Method Not Allowed", "text/plain", "");
                }
                catch { }
            }
        }

        private string DeviceDescription()
        {
            string host = LanAddress();
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
                + "<root xmlns=\"urn:schemas-upnp-org:device-1-0\"><specVersion><major>1</major><minor>0</minor></specVersion>"
                + "<device><deviceType>urn:schemas-upnp-org:device:MediaServer:1</deviceType><friendlyName>ShareNest</friendlyName>"
                + "<manufacturer>ShareNest</manufacturer><modelName>ShareNest Local Media Server</modelName><UDN>" + _uuid + "</UDN>"
                + "<serviceList><service><serviceType>urn:schemas-upnp-org:service:ContentDirectory:1</serviceType>"
                + "<serviceId>urn:upnp-org:serviceId:ContentDirectory</serviceId><SCPDURL>/ContentDirectory.xml</SCPDURL>"
                + "<controlURL>/ContentDirectory/control</controlURL><eventSubURL>/ContentDirectory/event</eventSubURL></service>"
                + "<service><serviceType>urn:schemas-upnp-org:service:ConnectionManager:1</serviceType>"
                + "<serviceId>urn:upnp-org:serviceId:ConnectionManager</serviceId><SCPDURL>/ConnectionManager.xml</SCPDURL>"
                + "<controlURL>/ConnectionManager/control</controlURL><eventSubURL>/ConnectionManager/event</eventSubURL></service>"
                + "</serviceList></device></root>";
        }

        private static string ServiceDescription(bool content)
        {
            if (content)
                return "<?xml version=\"1.0\"?><scpd xmlns=\"urn:schemas-upnp-org:service-1-0\"><specVersion><major>1</major><minor>0</minor></specVersion>"
                    + "<actionList><action><name>Browse</name></action><action><name>GetSearchCapabilities</name></action><action><name>GetSortCapabilities</name></action><action><name>GetSystemUpdateID</name></action></actionList>"
                    + "<serviceStateTable><stateVariable sendEvents=\"no\"><name>SystemUpdateID</name><dataType>ui4</dataType></stateVariable></serviceStateTable></scpd>";
            return "<?xml version=\"1.0\"?><scpd xmlns=\"urn:schemas-upnp-org:service-1-0\"><specVersion><major>1</major><minor>0</minor></specVersion>"
                + "<actionList><action><name>GetProtocolInfo</name></action><action><name>GetCurrentConnectionIDs</name></action><action><name>GetCurrentConnectionInfo</name></action></actionList></scpd>";
        }

        private string BrowseSoap(string xml, IDictionary<string, string> headers)
        {
            string action = headers.TryGetValue("SOAPACTION", out var a) ? a : "";
            if (action.EndsWith("#GetSystemUpdateID\"", StringComparison.OrdinalIgnoreCase))
                return SoapEnvelope("<u:GetSystemUpdateIDResponse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"><Id>1</Id></u:GetSystemUpdateIDResponse>");
            if (action.EndsWith("#GetSearchCapabilities\"", StringComparison.OrdinalIgnoreCase))
                return SoapEnvelope("<u:GetSearchCapabilitiesResponse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"><SearchCaps></SearchCaps></u:GetSearchCapabilitiesResponse>");
            if (action.EndsWith("#GetSortCapabilities\"", StringComparison.OrdinalIgnoreCase))
                return SoapEnvelope("<u:GetSortCapabilitiesResponse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"><SortCaps>dc:title</SortCaps></u:GetSortCapabilitiesResponse>");
            var doc = XDocument.Parse(xml);
            string browseFlag = Value(doc, "BrowseFlag");
            string objectId = Value(doc, "ObjectID") ?? "0";
            string didl;
            int total;
            if (browseFlag == "BrowseMetadata")
            {
                didl = Metadata(objectId);
                total = 1;
            }
            else
            {
                var entries = BrowseChildren(objectId);
                int start = ParseInt(Value(doc, "StartingIndex"));
                int count = ParseInt(Value(doc, "RequestedCount"));
                var page = entries.Skip(start).Take(count <= 0 ? 200 : Math.Min(count, 500)).ToArray();
                didl = "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">"
                    + string.Join("", page.Select(ToDidl)) + "</DIDL-Lite>";
                total = entries.Count;
            }
            string response = "<u:BrowseResponse xmlns:u=\"urn:schemas-upnp-org:service:ContentDirectory:1\"><Result>"
                + SecurityElementEscape(didl) + "</Result><NumberReturned>" + (browseFlag == "BrowseMetadata" ? 1 : Math.Max(0, Math.Min(total - ParseInt(Value(doc, "StartingIndex")), ParseInt(Value(doc, "RequestedCount")) <= 0 ? 200 : ParseInt(Value(doc, "RequestedCount")))))
                + "</NumberReturned><TotalMatches>" + total + "</TotalMatches><UpdateID>1</UpdateID></u:BrowseResponse>";
            return SoapEnvelope(response);
        }

        private string ConnectionSoap(string xml)
        {
            string action = XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == "GetProtocolInfo")?.Name.LocalName;
            string response = action == "GetCurrentConnectionIDs"
                ? "<u:GetCurrentConnectionIDsResponse xmlns:u=\"urn:schemas-upnp-org:service:ConnectionManager:1\"><ConnectionIDs>0</ConnectionIDs></u:GetCurrentConnectionIDsResponse>"
                : "<u:GetProtocolInfoResponse xmlns:u=\"urn:schemas-upnp-org:service:ConnectionManager:1\"><Source>http-get:*:*:*</Source><Sink></Sink></u:GetProtocolInfoResponse>";
            return SoapEnvelope(response);
        }

        private List<Entry> BrowseChildren(string objectId)
        {
            string relative = DecodeId(objectId);
            string dir = SafePath(relative);
            var result = new List<Entry>();
            foreach (string d in Directory.GetDirectories(dir))
                result.Add(new Entry { Name = Path.GetFileName(d), Relative = Relative(d), Directory = true });
            foreach (string f in Directory.GetFiles(dir))
                if (MediaExtensions.Contains(Path.GetExtension(f)))
                    result.Add(new Entry { Name = Path.GetFileName(f), Relative = Relative(f), Directory = false });
            return result.OrderBy(e => e.Directory ? 0 : 1).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private string Metadata(string id)
        {
            if (id == "0")
                return "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\"><container id=\"0\" parentID=\"-1\" restricted=\"1\"><dc:title>ShareNest</dc:title><upnp:class>object.container</upnp:class></container></DIDL-Lite>";
            string rel = DecodeId(id);
            string path = SafePath(rel);
            var info = new FileInfo(path);
            var entry = new Entry { Name = info.Name, Relative = rel, Directory = Directory.Exists(path) };
            return "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">"
                + ToDidl(entry) + "</DIDL-Lite>";
        }

        private string ToDidl(Entry entry)
        {
            string id = (entry.Directory ? "dir:" : "item:") + EncodeId(entry.Relative);
            string parent = ParentId(entry.Relative);
            string title = System.Security.SecurityElement.Escape(entry.Name);
            if (entry.Directory)
                return "<container id=\"" + id + "\" parentID=\"" + parent + "\" restricted=\"1\" searchable=\"0\"><dc:title>" + title + "</dc:title><upnp:class>object.container.storageFolder</upnp:class></container>";
            string mime = Mime(entry.Name);
            string url = "http://" + LanAddress() + ":" + HttpPort + "/media?path=" + Uri.EscapeDataString(entry.Relative);
            string cls = mime.StartsWith("video/") ? "object.item.videoItem" : mime.StartsWith("audio/") ? "object.item.audioItem.musicTrack" : "object.item.imageItem.photo";
            long length = 0; try { length = new FileInfo(SafePath(entry.Relative)).Length; } catch { }
            return "<item id=\"" + id + "\" parentID=\"" + parent + "\" restricted=\"1\"><dc:title>" + title + "</dc:title><upnp:class>" + cls + "</upnp:class><res protocolInfo=\"http-get:*:" + mime + ":*\">" + SecurityElementEscape(url) + "</res></item>";
        }

        private async Task ServeMedia(NetworkStream stream, string requestTarget, IDictionary<string, string> headers, bool head)
        {
            string query = requestTarget.Contains("?") ? requestTarget.Substring(requestTarget.IndexOf('?') + 1) : "";
            string encoded = query.Split('&').FirstOrDefault(p => p.StartsWith("path=", StringComparison.OrdinalIgnoreCase))?.Substring(5);
            if (encoded == null) { await Reply(stream, 400, "Bad Request", "text/plain", ""); return; }
            string relative = Uri.UnescapeDataString(encoded.Replace("+", "%2B"));
            string path = SafePath(relative);
            if (!File.Exists(path)) { await Reply(stream, 404, "Not Found", "text/plain", ""); return; }
            var fi = new FileInfo(path);
            long start = 0, end = fi.Length - 1;
            bool partial = headers.TryGetValue("Range", out string range) && ParseRange(range, fi.Length, out start, out end);
            long length = Math.Max(0, end - start + 1);
            string status = partial ? "206 Partial Content" : "200 OK";
            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status).Append("\r\n");
            sb.Append("Content-Type: ").Append(Mime(path)).Append("\r\n");
            sb.Append("Accept-Ranges: bytes\r\nContent-Length: ").Append(length).Append("\r\n");
            if (partial) sb.Append("Content-Range: bytes ").Append(start).Append("-").Append(end).Append("/").Append(fi.Length).Append("\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] headBytes = Encoding.ASCII.GetBytes(sb.ToString());
            await stream.WriteAsync(headBytes, 0, headBytes.Length, _stop.Token).ConfigureAwait(false);
            if (head || length == 0) return;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
            {
                file.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[65536];
                long remaining = length;
                while (remaining > 0)
                {
                    int n = await file.ReadAsync(buffer, 0, (int)Math.Min(buffer.Length, remaining), _stop.Token).ConfigureAwait(false);
                    if (n <= 0) break;
                    await stream.WriteAsync(buffer, 0, n, _stop.Token).ConfigureAwait(false);
                    remaining -= n;
                }
            }
        }

        private async Task SsdpLoop()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var packet = await _ssdp.ReceiveAsync(_stop.Token).ConfigureAwait(false);
                    string request = Encoding.ASCII.GetString(packet.Buffer);
                    if (!request.StartsWith("M-SEARCH", StringComparison.OrdinalIgnoreCase)) continue;
                    await SendSearchReply(packet.RemoteEndPoint, request).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                if (!_stop.IsCancellationRequested)
                {
                    Trace.TraceWarning("ShareNest-DLNA SSDP stopped: " + ex.Message);
                    ReportFailure(ex);
                }
            }
        }

        private async Task SendSearchReply(IPEndPoint target, string request)
        {
            string st = "upnp:rootdevice";
            foreach (string line in request.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
                if (line.StartsWith("ST:", StringComparison.OrdinalIgnoreCase)) st = line.Substring(3).Trim();
            string usn = st == "upnp:rootdevice" ? _uuid + "::upnp:rootdevice" : _uuid + "::" + st;
            string message = "HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nEXT:\r\nLOCATION: http://" + LanAddress()
                + ":" + HttpPort + "/device.xml\r\nSERVER: ShareNest/1.0 UPnP/1.0\r\nST: " + st + "\r\nUSN: " + usn + "\r\n\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(message);
            await _ssdp.SendAsync(bytes, bytes.Length, target).ConfigureAwait(false);
        }

        private async Task AnnounceAlive()
        {
            try
            {
                using (var udp = new UdpClient())
                {
                    string[] nts = { "upnp:rootdevice", _uuid, "urn:schemas-upnp-org:device:MediaServer:1",
                        "urn:schemas-upnp-org:service:ContentDirectory:1", "urn:schemas-upnp-org:service:ConnectionManager:1" };
                    while (!_stop.IsCancellationRequested)
                    {
                        foreach (string nt in nts)
                        {
                            string usn = nt == _uuid ? _uuid : _uuid + "::" + nt;
                            string data = "NOTIFY * HTTP/1.1\r\nHOST: " + Group + ":" + SsdpPort + "\r\nCACHE-CONTROL: max-age=1800\r\n"
                                + "LOCATION: http://" + LanAddress() + ":" + HttpPort + "/device.xml\r\nNT: " + nt
                                + "\r\nNTS: ssdp:alive\r\nSERVER: ShareNest/1.0 UPnP/1.0\r\nUSN: " + usn + "\r\n\r\n";
                            byte[] bytes = Encoding.ASCII.GetBytes(data);
                            await udp.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Parse(Group), SsdpPort)).ConfigureAwait(false);
                        }
                        await Task.Delay(TimeSpan.FromMinutes(15), _stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch { }
        }

        private string LanAddress()
        {
            return ShareAddress.Resolve(_lanAddressProvider?.Invoke()) ?? "127.0.0.1";
        }

        private string SafePath(string relative)
        {
            string normalized = (relative ?? "").Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            string path = Path.GetFullPath(Path.Combine(_root, normalized));
            string root = Path.TrimEndingDirectorySeparator(_root);
            string prefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            StringComparison comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!path.StartsWith(prefix, comparison) && !string.Equals(path, root, comparison))
                throw new UnauthorizedAccessException("Path is outside the shared root.");
            return path;
        }

        private string Relative(string fullPath) => Path.GetRelativePath(_root, fullPath).Replace(Path.DirectorySeparatorChar, '/');
        private static string EncodeId(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? "")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        private static string DecodeId(string id)
        {
            if (id == "0") return "";
            int colon = id.IndexOf(':');
            string text = colon >= 0 ? id.Substring(colon + 1) : id;
            text = text.Replace('-', '+').Replace('_', '/');
            text += new string('=', (4 - text.Length % 4) % 4);
            return Encoding.UTF8.GetString(Convert.FromBase64String(text));
        }
        private static string ParentId(string relative)
        {
            string parent = Path.GetDirectoryName((relative ?? "").Replace('/', Path.DirectorySeparatorChar))?.Replace(Path.DirectorySeparatorChar, '/') ?? "";
            return parent.Length == 0 ? "0" : "dir:" + EncodeId(parent);
        }
        private static string Value(XDocument d, string name) => d.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;
        private static int ParseInt(string value) => int.TryParse(value, out int n) ? Math.Max(0, n) : 0;
        private static string SecurityElementEscape(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        private static string SoapEnvelope(string body) => "<?xml version=\"1.0\" encoding=\"utf-8\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>" + body + "</s:Body></s:Envelope>";

        private static bool ParseRange(string header, long total, out long start, out long end)
        {
            start = 0; end = Math.Max(0, total - 1);
            if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
            string[] pair = header.Substring(6).Split('-');
            if (pair.Length != 2 || !long.TryParse(pair[0], out start)) return false;
            if (pair[1].Length > 0 && !long.TryParse(pair[1], out end)) return false;
            if (start < 0 || end < start || start >= total) return false;
            end = Math.Min(end, total - 1); return true;
        }

        private static string Mime(string name)
        {
            switch (Path.GetExtension(name).ToLowerInvariant())
            {
                case ".mp3": return "audio/mpeg"; case ".m4a": return "audio/mp4"; case ".aac": return "audio/aac";
                case ".wav": return "audio/wav"; case ".flac": return "audio/flac"; case ".ogg": return "audio/ogg";
                case ".opus": return "audio/ogg"; case ".mp4": case ".m4v": return "video/mp4"; case ".mov": return "video/quicktime";
                case ".mkv": return "video/x-matroska"; case ".avi": return "video/x-msvideo"; case ".webm": return "video/webm";
                case ".jpg": case ".jpeg": return "image/jpeg"; case ".png": return "image/png"; case ".gif": return "image/gif";
                case ".bmp": return "image/bmp"; default: return "application/octet-stream";
            }
        }

        private static async Task<string> ReadLine(NetworkStream stream, CancellationToken token)
        {
            var bytes = new List<byte>();
            var one = new byte[1];
            while (bytes.Count < 8192)
            {
                int n = await stream.ReadAsync(one, 0, 1, token).ConfigureAwait(false);
                if (n == 0) return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
                if (one[0] == 10) break;
                bytes.Add(one[0]);
            }
            return Encoding.ASCII.GetString(bytes.ToArray()).TrimEnd('\r');
        }

        private static async Task<byte[]> ReadExact(NetworkStream stream, int length, CancellationToken token)
        {
            var data = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int n = await stream.ReadAsync(data, offset, length - offset, token).ConfigureAwait(false);
                if (n <= 0) throw new EndOfStreamException();
                offset += n;
            }
            return data;
        }

        private static async Task Reply(NetworkStream stream, int code, string reason, string type, string body)
        {
            byte[] data = Encoding.UTF8.GetBytes(body ?? "");
            string header = "HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: " + type
                + "\r\nContent-Length: " + data.Length + "\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(header);
            await stream.WriteAsync(h, 0, h.Length).ConfigureAwait(false);
            if (data.Length > 0) await stream.WriteAsync(data, 0, data.Length).ConfigureAwait(false);
        }

        private sealed class Entry
        {
            public string Name;
            public string Relative;
            public bool Directory;
        }
    }
}