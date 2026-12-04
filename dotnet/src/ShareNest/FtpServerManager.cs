using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using FubarDev.FtpServer;
using FubarDev.FtpServer.AccountManagement;
using FubarDev.FtpServer.FileSystem.DotNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ShareNest
{
    internal static class FtpServerManager
    {
        public const int Port = 2121;
        private static readonly object Gate = new object();
        private static ServiceProvider _services;
        private static IFtpServerHost _host;
        private static X509Certificate2 _certificate;

        public static bool Running { get { lock (Gate) return _host != null; } }

        public static void Start(string root, string username, string password)
        {
            lock (Gate)
            {
                if (_host != null) return;
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                    throw new InvalidOperationException("Set a username and password before starting FTP.");
                System.IO.Directory.CreateDirectory(root);
                var services = new ServiceCollection();
                services.AddFtpServer(builder => builder.UseDotNetFileSystem());
                var membershipProvider = new ShareNestFtpMembershipProvider(username.Trim(), password);
                // FubarDev's command handlers resolve IMembershipProvider from DI.
                // Register both interfaces because the provider supports both API shapes.
                services.AddSingleton<IMembershipProvider>(membershipProvider);
                services.AddSingleton<IMembershipProviderAsync>(membershipProvider);
                services.Configure<FtpServerOptions>(options =>
                {
                    options.ServerAddress = "0.0.0.0";
                    options.Port = Port;
                    options.MaxActiveConnections = 5;
                });
                services.Configure<DotNetFileSystemOptions>(options => options.RootPath = root);
                var certificate = CreateCertificate();
                services.Configure<AuthTlsOptions>(options => options.ServerCertificate = certificate);
                _services = services.BuildServiceProvider();
                _certificate = certificate;
                _host = _services.GetRequiredService<IFtpServerHost>();
                try { Task.Run(async () => await _host.StartAsync(CancellationToken.None).ConfigureAwait(false)).GetAwaiter().GetResult(); }
                catch
                {
                    _host = null;
                    try { _services?.Dispose(); } finally { _services = null; }
                    try { _certificate?.Dispose(); } finally { _certificate = null; }
                    throw;
                }
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                if (_host == null) return;
                var host = _host;
                _host = null;
                try
                {
                    Task.Run(async () => await host.StopAsync(CancellationToken.None).ConfigureAwait(false)).GetAwaiter().GetResult();
                }
                catch
                {
                    // Always release resources even if the listener has already failed.
                }
                finally
                {
                    try { _services?.Dispose(); }
                    finally
                    {
                        _services = null;
                        _certificate?.Dispose();
                        _certificate = null;
                    }
                }
            }
        }

        private static X509Certificate2 CreateCertificate()
        {
            using (var rsa = RSA.Create(2048))
            {
                var request = new CertificateRequest("CN=ShareNest local FTP", rsa,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddYears(2));
                return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);
            }
        }
    }

    internal sealed class ShareNestFtpMembershipProvider : IMembershipProvider, IMembershipProviderAsync
    {
        private readonly string _username;
        private readonly string _password;
        public ShareNestFtpMembershipProvider(string username, string password)
        {
            _username = username;
            _password = password;
        }

        public Task<MemberValidationResult> ValidateUserAsync(
            string username, string password, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValidateUserAsync(username, password);
        }

        public Task<MemberValidationResult> ValidateUserAsync(string username, string password)
        {
            if (!string.Equals(username, _username, StringComparison.Ordinal)
                || !FixedEquals(password, _password))
                return Task.FromResult(new MemberValidationResult(MemberValidationStatus.InvalidLogin));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimsIdentity.DefaultNameClaimType, _username),
                new Claim(ClaimsIdentity.DefaultRoleClaimType, "user")
            }, "ShareNest FTP"));
            return Task.FromResult(new MemberValidationResult(
                MemberValidationStatus.AuthenticatedUser, principal));
        }

        public Task LogOutAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
            => Task.CompletedTask;

        private static bool FixedEquals(string candidate, string expected)
        {
            if (candidate == null || expected == null) return false;
            var a = System.Text.Encoding.UTF8.GetBytes(candidate);
            var b = System.Text.Encoding.UTF8.GetBytes(expected);
            return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }
    }
}