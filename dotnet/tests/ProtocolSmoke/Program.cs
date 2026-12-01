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

    private static async Task TestFtp(string root)
    {
        FtpServerManager.Start(root, "smoke-user", "smoke-pass-42");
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
                await writer.WriteLineAsync("QUIT");
                Require((await Read(reader)).StartsWith("221", StringComparison.Ordinal), "FTP did not close the session cleanly");
            }
        }
    }

    private static async Task TestHttp(string root)
    {
        const string fileName = "smoke-file.txt";
        const string fileContent = "ShareNest HTTP read-only smoke test";
        await File.WriteAllTextAsync(Path.Combine(root, fileName), fileContent);
        HttpFileServer.Start(root);
        using (var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
        {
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