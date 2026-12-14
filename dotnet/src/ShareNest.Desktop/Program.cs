using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using SMBLibrary;
using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Server;

namespace ShareNest
{
    internal static class Program
    {
        private static PortableSmbServer _smb;
        private static UpnpMediaServer _upnp;

        private static int Main(string[] args)
        {
            if (Array.Exists(args, value => value == "--help" || value == "-h"))
            {
                PrintHelp();
                return 0;
            }

            string userFolder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(userFolder)) userFolder = AppContext.BaseDirectory;
            string root = Path.GetFullPath(GetValue(args, "--root",
                Path.Combine(userFolder, "ShareNestShare")));
            string username = GetValue(args, "--username", "sharenest");
            string password = GetValue(args, "--password", Environment.GetEnvironmentVariable("SHARENEST_PASSWORD") ?? Guid.NewGuid().ToString("N"));
            int smbPort = 4450;
            if (!int.TryParse(GetValue(args, "--smb-port", "4450"), out smbPort)
                || smbPort < 1024 || smbPort > 65535)
            {
                Console.Error.WriteLine("SMB port must be between 1024 and 65535.");
                return 2;
            }

            bool smbEnabled = !HasFlag(args, "--no-smb");
            bool ftpEnabled = !HasFlag(args, "--no-ftp");
            bool upnpEnabled = !HasFlag(args, "--no-upnp");
            bool httpEnabled = !HasFlag(args, "--no-http");
            Directory.CreateDirectory(root);
            root = ShareRootPath.Resolve(root, root);

            Console.WriteLine("ShareNest desktop sharing host");
            Console.WriteLine("Folder: " + root);
            Console.WriteLine("Login: " + username);
            Console.WriteLine("Password: hidden (use the ShareNest GUI or configured credentials).");
            Console.WriteLine("Connect this computer and your other device to the same local network.");
            string ip = ShareAddress.DiscoverLanIpv4();
            Console.WriteLine("Local IPv4: " + (ip ?? "waiting for a local network"));
            bool started = false;

            try
            {
                if (smbEnabled)
                {
                    try
                    {
                        var backend = new PathStorageBackend(root);
                        var shares = new SMBShareCollection();
                        shares.Add(new FileSystemShare("ShareNest", new AndroidFileSystemAdapter(backend)));
                        var provider = new GSSProvider(new IndependentNTLMAuthenticationProvider(
                            requestedUser => string.Equals(requestedUser, username, StringComparison.OrdinalIgnoreCase) ? password : null,
                            5, TimeSpan.FromMinutes(5)));
                        _smb = new PortableSmbServer(shares, provider);
                        _smb.StartOnPort(IPAddress.Any, SMBTransportType.DirectTCPTransport, smbPort,
                            enableSMB1: false, enableSMB2: true, enableSMB3: true,
                            connectionInactivityTimeout: TimeSpan.FromMinutes(5));
                        Console.WriteLine("SMB/Samba: \\\\" + (ip ?? "<IP>") + "\\ShareNest  (port " + smbPort + ")");
                        started = true;
                    }
                    catch (Exception ex)
                    {
                        try { _smb?.Stop(); } catch { }
                        _smb = null;
                        Console.Error.WriteLine("SMB could not start: " + ex.Message);
                    }
                }

                if (ftpEnabled)
                {
                    try
                    {
                        FtpServerManager.Start(root, username, password);
                        Console.WriteLine("FTP: ftp://" + (ip ?? "<IP>") + ":" + FtpServerManager.Port);
                        started = true;
                    }
                    catch (Exception ex) { Console.Error.WriteLine("FTP could not start: " + ex.Message); }
                }

                if (upnpEnabled)
                {
                    try
                    {
                        _upnp = new UpnpMediaServer(root, ShareAddress.DiscoverLanIpv4);
                        _upnp.Failed += ex => Console.Error.WriteLine("UPnP/DLNA stopped: " + ex.Message);
                        _upnp.Start();
                        Console.WriteLine("UPnP/DLNA: UDP 1900 discovery, HTTP " + UpnpMediaServer.HttpPort);
                        started = true;
                    }
                    catch (Exception ex)
                    {
                        try { _upnp?.Dispose(); } catch { }
                        _upnp = null;
                        Console.Error.WriteLine("UPnP/DLNA could not start: " + ex.Message);
                    }
                }

                if (httpEnabled)
                {
                    try
                    {
                        HttpFileServer.Start(root, username, password);
                        Console.WriteLine("HTTP read-only: http://" + (ip ?? "<IP>") + ":" + HttpFileServer.Port);
                        started = true;
                    }
                    catch (Exception ex) { Console.Error.WriteLine("HTTP could not start: " + ex.Message); }
                }

                if (!started) return 1;
                Console.WriteLine();
                Console.WriteLine("Sharing is active. Press Enter or Ctrl+C to stop.");
                using (var stop = new ManualResetEventSlim(false))
                {
                    ConsoleCancelEventHandler cancel = (s, e) => { e.Cancel = true; stop.Set(); };
                    Console.CancelKeyPress += cancel;
                    if (!Console.IsInputRedirected)
                        Task.Run(() => { Console.ReadLine(); stop.Set(); });
                    stop.Wait();
                    Console.CancelKeyPress -= cancel;
                }
                return 0;
            }
            finally
            {
                try { HttpFileServer.Stop(); } catch { }
                try { FtpServerManager.Stop(); } catch { }
                try { _upnp?.Dispose(); } catch { }
                try { _smb?.Stop(); } catch { }
            }
        }

        private static string GetValue(string[] args, string name, string fallback)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return fallback;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            return Array.Exists(args, value => string.Equals(value, flag, StringComparison.OrdinalIgnoreCase));
        }

        private static void PrintHelp()
        {
            Console.WriteLine("ShareNest desktop");
            Console.WriteLine("Options: --root <folder> --username <name> --password <password> --smb-port <port>");
            Console.WriteLine("Disable individual services with --no-smb, --no-ftp, --no-upnp, or --no-http.");
            Console.WriteLine("SMB and FTP allow changes to files. HTTP and UPnP/DLNA are read-only.");
        }
    }
}
