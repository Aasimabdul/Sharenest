using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using ShareNest;

internal static class Program
{
    private static async Task Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "sharenest-protocol-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            TestShareRootValidation(root);
            TestShareAddressValidation();
            TestPathBackendConfinement(root);
            await TestFtp(root);
            await TestHttp(root);
            Console.WriteLine("FTP and HTTP protocol smoke tests passed.");
        }
        finally
        {
            FtpServerManager.Stop();
            HttpFileServer.Stop();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void TestShareRootValidation(string root)
    {
        string nested = Path.Combine(root, "Shared", "Photos");
        Require(ShareRootPath.Resolve(root, nested) == Path.GetFullPath(nested), "A valid selected folder was rejected");
        bool rejected = false;
        try { ShareRootPath.Resolve(root, Path.Combine(root, "..", "outside")); }
        catch (UnauthorizedAccessException) { rejected = true; }
        Require(rejected, "A share folder outside the storage root was accepted");
    }

    private static void TestShareAddressValidation()
    {
        Require(ShareAddress.IsUsableLanIpv4("192.168.43.1"), "A private hotspot IPv4 address was rejected");
        Require(!ShareAddress.IsUsableLanIpv4("127.0.0.1"), "Loopback was exposed as the LAN address");
        Require(!ShareAddress.IsUsableLanIpv4("169.254.5.1"), "A link-local IPv4 address was exposed as the LAN address");
        Require(ShareAddress.IsRfc1918("192.168.43.1"), "Hotspot IPv4 was not recognized as private");
    }

    private static void TestPathBackendConfinement(string root)
    {
        var backend = new PathStorageBackend(root);
        bool rejected = false;
        try { backend.PathExists("../outside", out _); }
        catch (UnauthorizedAccessException) { rejected = true; }
        Require(rejected, "SMB storage backend accepted a path outside the selected share root");
    }

    private static async Task TestFtp(string root)
    {
        const string sampleName = "ftp-smoke-file.txt";
        const string sampleContent = "ShareNest FTP download smoke test";
        File.WriteAllText(Path.Combine(root, sampleName), sampleContent);
        FtpServerManager.Start(root, "smoke-user", "smoke-pass-42");
        await AssertFtpReachableOnLanInterface();
        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", FtpServerManager.Port);
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true))
            using (var writer = new StreamWriter(stream, Encoding.ASCII, 1024, true) { AutoFlush = true, NewLine = "\r\n" })
            {
                Require((await Read(reader)).StartsWith("220", StringComparison.Ordinal), "FTP server greeting was missing");
                await writer.WriteLineAsync("USER smoke-user");
                Require((await Read(reader)).StartsWith("331", StringComparison.Ordinal), "FTP did not request a password");
                await writer.WriteLineAsync("PASS incorrect");
                Require((await Read(reader)).StartsWith("530", StringComparison.Ordinal), "FTP accepted an incorrect password");
                await writer.WriteLineAsync("USER smoke-user");
                Require((await Read(reader)).StartsWith("331", StringComparison.Ordinal), "FTP did not reset login after a rejected password");
                await writer.WriteLineAsync("PASS smoke-pass-42");
                Require((await Read(reader)).StartsWith("230", StringComparison.Ordinal), "FTP rejected the configured password");
                await TestFtpDownload(reader, writer, sampleName, sampleContent);
                await writer.WriteLineAsync("QUIT");
                Require((await Read(reader)).StartsWith("221", StringComparison.Ordinal), "FTP did not close the session cleanly");
            }
        }
    }

    private static async Task TestFtpDownload(StreamReader controlReader, StreamWriter controlWriter, string fileName, string expectedContent)
    {
        await controlWriter.WriteLineAsync("EPSV");
        string passiveReply = await Read(controlReader);
        Require(passiveReply.StartsWith("229", StringComparison.Ordinal), "FTP did not enable passive data transfer");
        int start = passiveReply.IndexOf("|||", StringComparison.Ordinal);
        int end = start < 0 ? -1 : passiveReply.IndexOf('|', start + 3);
        int dataPort = 0;
        Require(start >= 0 && end > start + 3
            && int.TryParse(passiveReply.Substring(start + 3, end - start - 3), out dataPort),
            "FTP returned an invalid passive data port");

        using (var dataClient = new TcpClient())
        {
            await dataClient.ConnectAsync("127.0.0.1", dataPort);
            await controlWriter.WriteLineAsync("RETR " + fileName);
            string transferReply = await Read(controlReader);
            Require(transferReply.StartsWith("150", StringComparison.Ordinal)
                || transferReply.StartsWith("125", StringComparison.Ordinal),
                "FTP did not start the file download");
            using (var dataReader = new StreamReader(dataClient.GetStream(), Encoding.UTF8))
            {
                Task<string> readTask = dataReader.ReadToEndAsync();
                if (await Task.WhenAny(readTask, Task.Delay(TimeSpan.FromSeconds(10))) != readTask)
                    throw new TimeoutException("Timed out waiting for FTP file data.");
                Require(await readTask == expectedContent, "FTP download returned the wrong file contents");
            }
        }

        Require((await Read(controlReader)).StartsWith("226", StringComparison.Ordinal), "FTP did not complete the file download");
    }

    private static async Task AssertFtpReachableOnLanInterface()
    {
        foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
            foreach (var address in ni.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address.Address)) continue;
                using (var client = new TcpClient())
                {
                    try
                    {
                        await client.ConnectAsync(address.Address, FtpServerManager.Port);
                        using (var reader = new StreamReader(client.GetStream(), Encoding.ASCII, false, 1024, true))
                            Require((await Read(reader)).StartsWith("220", StringComparison.Ordinal), "FTP LAN interface greeting was missing");
                        return;
                    }
                    catch (SocketException) { }
                }
            }
        }
        throw new InvalidOperationException("FTP did not accept a connection on any non-loopback IPv4 interface.");
    }

    private static async Task TestHttp(string root)
    {
        const string fileName = "smoke-file.txt";
        const string fileContent = "ShareNest HTTP read-only smoke test";
        await File.WriteAllTextAsync(Path.Combine(root, fileName), fileContent);
        HttpFileServer.Start(root, "smoke-user", "smoke-pass-42");
        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
        {
            var anonymous = await client.GetAsync("http://127.0.0.1:" + HttpFileServer.Port + "/");
            Require(anonymous.StatusCode == HttpStatusCode.Unauthorized, "HTTP exposed the file listing without credentials");
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("smoke-user:smoke-pass-42")));
            string index = await client.GetStringAsync("http://127.0.0.1:" + HttpFileServer.Port + "/");
            Require(index.Contains(fileName), "HTTP browser did not list the sample file");
            string downloaded = await client.GetStringAsync("http://127.0.0.1:" + HttpFileServer.Port + "/?path=" + Uri.EscapeDataString(fileName));
            Require(downloaded == fileContent, "HTTP file download returned the wrong content");
            var upload = await client.PostAsync("http://127.0.0.1:" + HttpFileServer.Port + "/", new StringContent("must not be written"));
            Require(upload.StatusCode == HttpStatusCode.MethodNotAllowed, "HTTP accepted a write method");
            var traversal = await client.GetAsync("http://127.0.0.1:" + HttpFileServer.Port + "/?path=" + Uri.EscapeDataString("../outside.txt"));
            Require(traversal.StatusCode == HttpStatusCode.Forbidden, "HTTP allowed a path outside the shared root");
        }
        HttpFileServer.Stop();
    }

    private static async Task<string> Read(StreamReader reader)
    {
        var task = reader.ReadLineAsync();
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10))) != task)
            throw new TimeoutException("Timed out waiting for FTP.");
        return await task ?? string.Empty;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}