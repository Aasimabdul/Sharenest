using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using Net.Codecrete.QrCodeGenerator;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
[assembly: UsesPermission(Android.Manifest.Permission.AccessNetworkState)]
[assembly: UsesPermission(Android.Manifest.Permission.AccessWifiState)]
[assembly: UsesPermission(Android.Manifest.Permission.ChangeWifiMulticastState)]
[assembly: UsesPermission(Android.Manifest.Permission.ForegroundService)]
[assembly: UsesPermission(Android.Manifest.Permission.ForegroundServiceDataSync)]
[assembly: UsesPermission(Android.Manifest.Permission.PostNotifications)]
[assembly: UsesPermission(Android.Manifest.Permission.ManageExternalStorage)]
[assembly: UsesPermission("android.permission.ACCESS_LOCAL_NETWORK")]
[assembly: UsesPermission(Android.Manifest.Permission.ReadExternalStorage)]
[assembly: UsesPermission(Android.Manifest.Permission.WriteExternalStorage)]
[assembly: Application(AllowBackup = false, Icon = "@mipmap/ic_launcher")]

namespace ShareNest
{
    [Activity(Label = "ShareNest", MainLauncher = true, Theme = "@android:style/Theme.Material.Light.NoActionBar")]
    public partial class MainActivity : Activity
    {
        private const string KeyName = "ui_app_name";
        private const string KeyDark = "sharenest_dark_mode";
        private const string KeyAccent = "sharenest_accent";
        private const int StorageRequestCode = 1002;
        private const int FolderRequestCode = 1003;
        private const int LocalNetworkRequestCode = 1004;
        private const string LocalNetworkPermission = "android.permission.ACCESS_LOCAL_NETWORK";
        private Android.Widget.Switch _smb;
        private Android.Widget.Switch _ftp;
        private Android.Widget.Switch _upnp;
        private Android.Widget.Switch _http;
        private TextView _name;
        private TextView _ip;
        private TextView _overallStatus;
        private TextView[] _protocolStatus = new TextView[4];
        private SmbService _service;
        private bool _bound;
        private string _pendingProtocolKey;
        private string _pendingFolderPreferenceKey;
        private bool _folderPickerReturnHome;
        private bool _suppressToggleEvents;
        private readonly Handler _handler = new Handler(Looper.MainLooper);
        private readonly RefreshTask _refresh = new RefreshTask();
        private TextView _dashboardSummary;
        private TextView _connectionsSummary;
        private bool _showingHistory;
        private bool _showingSettings;
        private LinearLayout _historyList;

        private sealed class RefreshTask : Java.Lang.Object, Java.Lang.IRunnable
        {
            public MainActivity Host;
            public void Run()
            {
                if (Host == null) return;
                Host.RefreshUi();
                Host._handler.PostDelayed(this, 1000);
            }
        }

        private sealed class ServiceConnection : Java.Lang.Object, IServiceConnection
        {
            public MainActivity Host;
            public void OnServiceConnected(ComponentName name, IBinder binder)
            {
                Host._service = ((SmbService.SmbBinder)binder).Service;
                Host.RefreshUi();
            }
            public void OnServiceDisconnected(ComponentName name)
            {
                Host._service = null;
                Host.RefreshUi();
            }
        }

        private readonly ServiceConnection _connection = new ServiceConnection();

        private Android.Content.ISharedPreferences Preferences =>
            GetSharedPreferences(SmbService.PrefName, FileCreationMode.Private);

        protected override void OnCreate(Bundle savedInstanceState)
        {
            bool dark = Preferences.GetBoolean(KeyDark, false);
            SetTheme(dark ? Android.Resource.Style.ThemeMaterialNoActionBar : Android.Resource.Style.ThemeMaterialLightNoActionBar);
            base.OnCreate(savedInstanceState);
            _connection.Host = this;
            BuildHome(dark);
        }

        private string GetProtocolFolder(string preferenceKey)
        {
            if (preferenceKey == SmbService.KeyShareRoot) return SmbService.ShareRoot;
            if (preferenceKey == SmbService.KeyFtpShareRoot) return SmbService.FtpShareRoot;
            if (preferenceKey == SmbService.KeyHttpShareRoot) return SmbService.HttpShareRoot;
            if (preferenceKey == SmbService.KeyDlnaShareRoot) return SmbService.DlnaShareRoot;
            return SmbService.ShareRoot;
        }

        private string GetFolderDisplayName(string folder)
        {
            string storageRoot = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
            try
            {
                string relative = Path.GetRelativePath(Path.GetFullPath(storageRoot), Path.GetFullPath(folder));
                return relative == "." ? "Internal storage" : relative.Replace(Path.DirectorySeparatorChar, '/');
            }
            catch { return folder ?? "Internal storage"; }
        }

        private void OnProtocolChanged(string key, bool enabled)
        {
            Preferences.Edit().PutBoolean(key, enabled).Apply();
            if (enabled && !HasStorageAccess())
            {
                _pendingProtocolKey = key;
                RequestStorageAccessIfNeeded();
                return;
            }
            if (enabled && RequiresLocalNetworkPermission() && !HasLocalNetworkAccess())
            {
                _pendingProtocolKey = key;
                RequestLocalNetworkAccess();
                return;
            }

            var intent = new Intent(this, typeof(SmbService));
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
            else StartService(intent);

            SmbService service = _service;
            if (service == null)
            {
                RefreshUi();
                return;
            }

            Android.Widget.Switch toggle = ToggleForKey(key);
            if (toggle != null) toggle.Enabled = false;
            Task.Run(() =>
            {
                try { ApplyProtocol(service, key, enabled); }
                catch (Exception ex) { Android.Util.Log.Error("ShareNest-UI", "Protocol change failed: " + ex.Message); }
                RunOnUiThread(() =>
                {
                    if (toggle != null) toggle.Enabled = true;
                    RefreshUi();
                });
            });
        }

        private void ApplyProtocol(SmbService service, string key, bool enabled)
        {
            if (key == SmbService.KeySmbEnabled) service.SetSmbEnabled(enabled);
            else if (key == SmbService.KeyFtpEnabled) service.SetFtpEnabled(enabled);
            else if (key == SmbService.KeyDlnaEnabled) service.SetDlnaEnabled(enabled);
            else if (key == SmbService.KeyHttpEnabled) service.SetHttpEnabled(enabled);
        }

        public override void OnBackPressed()
        {
            // Back always returns to the dashboard. On the dashboard, keep the
            // activity alive so the user cannot accidentally exit while sharing.
            if (_showingHistory || _showingSettings)
            {
                BuildHome(Preferences.GetBoolean(KeyDark, false));
                return;
            }

            Toast.MakeText(this,
                "ShareNest stays open. Turn off sharing services when you are done.",
                ToastLength.Short).Show();
        }

        protected override void OnResume()
        {
            base.OnResume();
            _bound = BindService(new Intent(this, typeof(SmbService)), _connection, Bind.AutoCreate);
            _refresh.Host = this;
            _handler.Post(_refresh);
        }

        protected override void OnPause()
        {
            _handler.RemoveCallbacks(_refresh);
            if (_bound)
            {
                try { UnbindService(_connection); } catch { }
                _bound = false;
            }
            _service = null;
            base.OnPause();
        }

        private void RefreshUi()
        {
            if (Looper.MyLooper() != Looper.MainLooper)
            {
                RunOnUiThread(RefreshUi);
                return;
            }
            if (_showingHistory)
            {
                RefreshHistoryList();
                return;
            }
            if (_name == null) return;
            _service?.RefreshNetworkAddress();
            string appName = AppName;
            if (_name.Text != appName) _name.Text = appName;
            string ip = _service?.LanIpv4;
            bool hasIp = !string.IsNullOrEmpty(ip);
            _ip.Text = hasIp ? ip : "Waiting for local network";
            _ip.TextSize = hasIp ? 26 : 15;
            if (_pal != null) _ip.SetTextColor(new Android.Graphics.Color(hasIp ? _pal.Text : _pal.Muted));
            bool smb = _service?.IsSmbRunning ?? false;
            bool ftp = _service?.IsFtpRunning ?? false;
            bool upnp = _service?.IsDlnaRunning ?? false;
            bool http = _service?.IsHttpRunning ?? false;
            if (_overallStatus != null)
            {
                bool any = smb || ftp || upnp || http;
                _overallStatus.Text = any ? "SHARING ACTIVE" : "ALL SERVICES OFF";
                _overallStatus.SetTextColor(new Android.Graphics.Color(any ? _statusOnColor : _statusOffColor));
                if (_statusDot?.Background is Android.Graphics.Drawables.GradientDrawable dot && _pal != null)
                    dot.SetColor(new Android.Graphics.Color(any ? _pal.Warm : _pal.Muted));
            }
            UpdateProtocolStatus(0, smb, ip, "smb://" + ip + ":" + SmbService.ConfiguredPort);
            UpdateProtocolStatus(1, ftp, ip, "ftp://" + ip + ":" + FtpServerManager.Port);
            UpdateProtocolStatus(2, upnp, ip, "Discoverable on Wi-Fi");
            UpdateProtocolStatus(3, http, ip, "http://" + ip + ":" + HttpFileServer.Port);
            if (_dashboardSummary != null)
            {
                int activeCount = (smb ? 1 : 0) + (ftp ? 1 : 0) + (upnp ? 1 : 0) + (http ? 1 : 0);
                _dashboardSummary.Text = activeCount + " of 4 services active";
            }
            if (_connectionsSummary != null)
            {
                if (_service == null || !_service.NetworkAvailable)
                    _connectionsSummary.Text = "Waiting for local network · reconnect to resume discovery";
                else
                {
                    int connectionCount = 0;
                    try { connectionCount = _service.GetConnections().Count; } catch { }
                    _connectionsSummary.Text = connectionCount + (connectionCount == 1 ? " SMB connection" : " SMB connections");
                }
            }
        }

        private void UpdateProtocolStatus(int index, bool running, string ip, string address)
        {
            if (_protocolStatus[index] == null) return;
            string key = index == 0 ? SmbService.KeySmbEnabled
                : index == 1 ? SmbService.KeyFtpEnabled
                : index == 2 ? SmbService.KeyDlnaEnabled : SmbService.KeyHttpEnabled;
            bool enabled = SmbService.IsProtocolEnabled(key);
            string error = _service?.GetProtocolError(key);
            if (running)
            {
                _protocolStatus[index].Text = index == 2 ? address
                    : (string.IsNullOrEmpty(ip) ? "Running · waiting for IP" : address);
                _protocolStatus[index].SetTextColor(new Android.Graphics.Color(_statusOnColor));
            }
            else if (enabled && !string.IsNullOrWhiteSpace(error))
            {
                string shortError = error.Trim();
                if (shortError.Length > 38) shortError = shortError.Substring(0, 35) + "…";
                _protocolStatus[index].Text = "Error · " + shortError;
                _protocolStatus[index].SetTextColor(new Android.Graphics.Color(_pal != null ? _pal.Danger : unchecked((int)0xFFB54735)));
            }
            else
            {
                _protocolStatus[index].Text = enabled ? "Starting…" : "Off";
                _protocolStatus[index].SetTextColor(new Android.Graphics.Color(_statusOffColor));
            }
        }

        private string AppName
        {
            get
            {
                string name = Preferences.GetString(KeyName, "ShareNest");
                return string.IsNullOrWhiteSpace(name) ? "ShareNest" : name.Trim();
            }
        }

        private void ShowSettings()
        {
            bool dark = Preferences.GetBoolean(KeyDark, false);
            BuildSettings(dark);
        }

        private void ShowAppNameEditor(bool dark)
        {
            var input = new EditText(this) { Hint = "App name", Text = AppName };
            input.SetSingleLine(true);
            new AlertDialog.Builder(this)
                .SetTitle("App name")
                .SetView(input)
                .SetNegativeButton("Cancel", (s, e) => { })
                .SetPositiveButton("Save", (s, e) =>
                {
                    string newName = input.Text?.Trim();
                    if (!string.IsNullOrEmpty(newName))
                        Preferences.Edit().PutString(KeyName, newName).Apply();
                    BuildSettings(Preferences.GetBoolean(KeyDark, dark));
                })
                .Show();
        }

        private void ShowCredentialsEditor()
        {
            var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.SetPadding(Dp(20), Dp(8), Dp(20), Dp(8));
            var user = new EditText(this) { Hint = "FTP and SMB username", Text = SmbService.ConfiguredUsername };
            user.SetSingleLine(true);
            body.AddView(user);
            var password = new EditText(this)
            {
                Hint = "FTP and SMB password",
                Text = SmbService.ConfiguredPassword,
                InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationPassword
            };
            password.SetSingleLine(true);
            var passwordRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            passwordRow.SetGravity(GravityFlags.CenterVertical);
            passwordRow.AddView(password, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var reveal = new TextView(this) { Text = "Show", TextSize = 12, Gravity = GravityFlags.Center };
            reveal.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
            reveal.Click += (s, e) =>
            {
                bool visible = (password.InputType & Android.Text.InputTypes.TextVariationVisiblePassword) == Android.Text.InputTypes.TextVariationVisiblePassword;
                password.InputType = Android.Text.InputTypes.ClassText
                    | (visible ? Android.Text.InputTypes.TextVariationPassword : Android.Text.InputTypes.TextVariationVisiblePassword);
                reveal.Text = visible ? "Show" : "Hide";
                password.SetSelection(password.Text?.Length ?? 0);
            };
            passwordRow.AddView(reveal);
            body.AddView(passwordRow);
            new AlertDialog.Builder(this)
                .SetTitle("Access credentials")
                .SetView(body)
                .SetNegativeButton("Cancel", (s, e) => { })
                .SetPositiveButton("Save", (s, e) =>
                {
                    if (!SmbService.TrySetCredentials(user.Text, password.Text))
                    {
                        Toast.MakeText(this, "Enter a username and password.", ToastLength.Long).Show();
                        return;
                    }
                    SmbService service = _service;
                    if (service != null)
                    {
                        Task.Run(() =>
                        {
                            try { service.RefreshFtpCredentials(); }
                            catch (Exception ex) { Android.Util.Log.Error("ShareNest-UI", "Could not restart FTP with new credentials: " + ex.Message); }
                            RunOnUiThread(() => Toast.MakeText(this, "Credentials saved.", ToastLength.Short).Show());
                        });
                    }
                    else if (SmbService.IsProtocolEnabled(SmbService.KeyFtpEnabled))
                    {
                        var intent = new Intent(this, typeof(SmbService));
                        intent.PutExtra(SmbService.ExtraRefreshFtpCredentials, true);
                        if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
                        else StartService(intent);
                        Toast.MakeText(this, "Credentials saved.", ToastLength.Short).Show();
                    }
                    BuildSettings(Preferences.GetBoolean(KeyDark, false));
                })
                .Show();
        }

        private void CopyShareAddresses()
        {
            string ip = _service?.LanIpv4;
            if (string.IsNullOrWhiteSpace(ip))
            {
                Toast.MakeText(this, "Connect to Wi-Fi first.", ToastLength.Short).Show();
                return;
            }
            var links = new System.Text.StringBuilder();
            if (_service?.IsSmbRunning == true) links.AppendLine("SMB: smb://" + ip + ":" + SmbService.ConfiguredPort);
            if (_service?.IsFtpRunning == true) links.AppendLine("FTP: ftp://" + ip + ":" + FtpServerManager.Port);
            if (_service?.IsHttpRunning == true) links.AppendLine("HTTP: http://" + ip + ":" + HttpFileServer.Port);
            if (_service?.IsDlnaRunning == true) links.AppendLine("UPnP/DLNA: discoverable on the same Wi-Fi");
            if (links.Length == 0)
            {
                Toast.MakeText(this, "Start a sharing service first.", ToastLength.Short).Show();
                return;
            }
            var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
            if (clipboard != null) clipboard.PrimaryClip = ClipData.NewPlainText("ShareNest addresses", links.ToString().Trim());
            Toast.MakeText(this, "Active addresses copied.", ToastLength.Short).Show();
        }

        private void OpenHotspotSettings()
        {
            new AlertDialog.Builder(this)
                .SetTitle("ShareNest hotspot")
                .SetMessage("Use your phone's Android hotspot to connect a PC or another device directly. Android controls hotspot security and may require you to enable it in system settings. After connecting the other device, return here and enable the sharing services you need.")
                .SetNegativeButton("Cancel", (s, e) => { })
                .SetPositiveButton("Open hotspot settings", (s, e) =>
                {
                    try
                    {
                        StartActivity(new Intent("android.settings.TETHER_SETTINGS"));
                    }
                    catch
                    {
                        try { StartActivity(new Intent(Android.Provider.Settings.ActionWirelessSettings)); }
                        catch (Exception ex)
                        {
                            Toast.MakeText(this, "Could not open hotspot settings: " + ex.Message, ToastLength.Long).Show();
                        }
                    }
                })
                .Show();
        }

        private void ShowConnectionGuide()
        {
            string ip = _service?.LanIpv4;
            var message = new System.Text.StringBuilder();
            message.AppendLine("1. Connect your phone and the other device to the same Wi-Fi network, or connect the laptop to your phone hotspot.");
            message.AppendLine();
            message.AppendLine("2. Turn on the sharing protocol you need.");
            message.AppendLine("• SMB: use a file-manager network share; port " + SmbService.ConfiguredPort + ".");
            message.AppendLine("• FTP: use an FTP client; port " + FtpServerManager.Port + ".");
            message.AppendLine("• HTTP: open the address in a browser; port " + HttpFileServer.Port + ".");
            message.AppendLine("• UPnP / DLNA: discover ShareNest from a compatible media player on the same LAN.");
            message.AppendLine();
            message.AppendLine(string.IsNullOrWhiteSpace(ip) ? "3. Connect to Wi-Fi to see your local address." : "3. Use local address " + ip + " and the port shown below each service.");
            message.AppendLine();
            message.Append("Use configured credentials for SMB and FTP. Never share your password or expose these services to an untrusted network.");
            new AlertDialog.Builder(this)
                .SetTitle("How to connect")
                .SetMessage(message.ToString())
                .SetPositiveButton("View diagnostics", (s, e) => ShowDiagnostics())
                .SetNegativeButton("Close", (s, e) => { })
                .Show();
        }

        private void ShowDiagnostics()
        {
            string ip = _service?.LanIpv4;
            var report = new System.Text.StringBuilder();
            report.AppendLine("NETWORK");
            report.AppendLine("Service binding: " + (_service == null ? "Not connected" : "Connected"));
            report.AppendLine("Local network: " + ((_service?.NetworkAvailable ?? false) ? "Available" : "Unavailable"));
            report.AppendLine("Local address: " + (string.IsNullOrWhiteSpace(ip) ? "Not available" : ip));
            report.AppendLine();
            report.AppendLine("SHARING SERVICES");
            AppendDiagnostic(report, "SMB / Samba", SmbService.KeySmbEnabled, _service?.IsSmbRunning ?? false, "smb://" + (ip ?? "—") + ":" + SmbService.ConfiguredPort);
            AppendDiagnostic(report, "FTP", SmbService.KeyFtpEnabled, _service?.IsFtpRunning ?? false, "ftp://" + (ip ?? "—") + ":" + FtpServerManager.Port);
            AppendDiagnostic(report, "UPnP / DLNA", SmbService.KeyDlnaEnabled, _service?.IsDlnaRunning ?? false, "Discoverable on the same LAN");
            AppendDiagnostic(report, "HTTP", SmbService.KeyHttpEnabled, _service?.IsHttpRunning ?? false, "http://" + (ip ?? "—") + ":" + HttpFileServer.Port);
            report.AppendLine();
            report.AppendLine("PROTOCOL FOLDERS");
            report.AppendLine("SMB: " + SmbService.ShareRoot);
            report.AppendLine("FTP: " + SmbService.FtpShareRoot);
            report.AppendLine("HTTP: " + SmbService.HttpShareRoot);
            report.Append("UPnP / DLNA: " + SmbService.DlnaShareRoot);
            new AlertDialog.Builder(this)
                .SetTitle("ShareNest diagnostics")
                .SetMessage(report.ToString())
                .SetPositiveButton("Copy report", (s, e) =>
                {
                    var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                    if (clipboard != null) clipboard.PrimaryClip = ClipData.NewPlainText("ShareNest diagnostics", report.ToString());
                    Toast.MakeText(this, "Diagnostics copied.", ToastLength.Short).Show();
                })
                .SetNegativeButton("Close", (s, e) => { })
                .Show();
        }

        private void AppendDiagnostic(System.Text.StringBuilder report, string name, string key, bool running, string address)
        {
            bool enabled = SmbService.IsProtocolEnabled(key);
            string state = running ? "RUNNING" : enabled ? "STARTING / ERROR" : "OFF";
            report.AppendLine(name + ": " + state);
            if (running && name != "UPnP / DLNA") report.AppendLine("  Address: " + address);
            string error = _service?.GetProtocolError(key);
            if (!string.IsNullOrWhiteSpace(error)) report.AppendLine("  Last error: " + error.Trim());
        }

        private void ShowConnectionQr()
        {
            string ip = _service?.LanIpv4;
            if (string.IsNullOrWhiteSpace(ip))
            {
                Toast.MakeText(this, "Connect to Wi-Fi first.", ToastLength.Short).Show();
                return;
            }

            string protocol;
            string address;
            string guidance;
            if (_service?.IsSmbRunning == true)
            {
                protocol = "SMB";
                address = "smb://" + ip + ":" + SmbService.ConfiguredPort + "/" + SmbService.ShareName;
                guidance = "Scan with an SMB-compatible client. Your ShareNest username and password are still required.";
            }
            else if (_service?.IsHttpRunning == true)
            {
                protocol = "HTTP";
                address = "http://" + ip + ":" + HttpFileServer.Port + "/";
                guidance = "Scan to open the read-only file browser on this Wi-Fi network.";
            }
            else if (_service?.IsFtpRunning == true)
            {
                protocol = "FTP";
                address = "ftp://" + ip + ":" + FtpServerManager.Port + "/";
                guidance = "Scan with an FTP-compatible client. Your ShareNest username and password are still required.";
            }
            else
            {
                Toast.MakeText(this, "Start SMB, HTTP, or FTP sharing first.", ToastLength.Short).Show();
                return;
            }

            try
            {
                var qr = QrCode.EncodeText(address, QrCode.Ecc.Medium);
                byte[] png = qr.ToPngBitmap(4, 6, GetAccentColor(Preferences.GetBoolean(KeyDark, false)), 0xFFFFFF);
                var bitmap = Android.Graphics.BitmapFactory.DecodeByteArray(png, 0, png.Length);
                if (bitmap == null) throw new InvalidOperationException("Could not decode QR image.");
                {
                    var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
                    content.SetGravity(GravityFlags.CenterHorizontal);
                    content.SetPadding(Dp(20), Dp(8), Dp(20), Dp(8));
                    var image = new ImageView(this);
                    image.SetScaleType(ImageView.ScaleType.FitCenter);
                    image.SetImageBitmap(bitmap);
                    content.AddView(image, new LinearLayout.LayoutParams(Dp(236), Dp(236)));
                    var addressText = new TextView(this) { Text = protocol + " · " + address, TextSize = 11, Gravity = GravityFlags.Center };
                    addressText.SetTextColor(new Android.Graphics.Color(GetAccentColor(Preferences.GetBoolean(KeyDark, false))));
                    content.AddView(addressText);
                    AddGap(content, 8);
                    var hint = new TextView(this) { Text = guidance, TextSize = 11, Gravity = GravityFlags.Center };
                    hint.SetTextColor(new Android.Graphics.Color(Preferences.GetBoolean(KeyDark, false)
                        ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73)));
                    content.AddView(hint);
                    var dialog = new AlertDialog.Builder(this)
                        .SetTitle("Connection QR · " + protocol)
                        .SetView(content)
                        .SetNegativeButton("Close", (s, e) => { })
                        .SetPositiveButton("Copy address", (s, e) =>
                        {
                            var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                            if (clipboard != null) clipboard.PrimaryClip = ClipData.NewPlainText("ShareNest address", address);
                            Toast.MakeText(this, "Address copied.", ToastLength.Short).Show();
                        })
                        .Create();
                    dialog.Show();
                }
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("ShareNest-UI", "QR generation failed: " + ex.Message);
                Toast.MakeText(this, "Could not generate the connection QR.", ToastLength.Long).Show();
            }
        }

        private void RetryTransfer(TransferHistoryEntry entry)
        {
            if (entry == null || entry.Protocol != "HTTP" || (entry.Status != "Interrupted" && entry.Status != "Failed")) return;
            string root = SmbService.ShareRoot;
            string target = Path.GetFullPath(Path.Combine(root, (entry.RelativePath ?? "").Replace('/', Path.DirectorySeparatorChar)));
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!target.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                || !File.Exists(target))
            {
                Toast.MakeText(this, "That file is no longer in the shared folder.", ToastLength.Short).Show();
                return;
            }
            string ip = _service?.LanIpv4;
            if (string.IsNullOrWhiteSpace(ip) || !HttpFileServer.Running)
            {
                Toast.MakeText(this, "Start HTTP sharing and connect to Wi-Fi before retrying.", ToastLength.Short).Show();
                return;
            }
            string url = "http://" + ip + ":" + HttpFileServer.Port + "/?path=" + Uri.EscapeDataString(entry.RelativePath ?? "");
            try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))); }
            catch (Exception ex) { Toast.MakeText(this, "Could not open download: " + ex.Message, ToastLength.Long).Show(); }
        }

        private string FormatTransferBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return Math.Max(0, bytes) + " B";
        }

        private string FormatTransferRate(double bytesPerSecond)
        {
            if (bytesPerSecond >= 1024.0 * 1024.0) return (bytesPerSecond / (1024.0 * 1024.0)).ToString("0.0") + " MB/s";
            if (bytesPerSecond >= 1024.0) return (bytesPerSecond / 1024.0).ToString("0.0") + " KB/s";
            return Math.Max(0, bytesPerSecond).ToString("0") + " B/s";
        }

        private void SetTheme(bool dark)
        {
            Preferences.Edit().PutBoolean(KeyDark, dark).Apply();
            Recreate();
        }

        private void ApplySystemBars(int background, bool dark)
        {
            if (Window == null) return;
            var color = new Android.Graphics.Color(background);
            // Target API 35+ draws edge-to-edge and ignores the bar colours; the window background
            // is what shows behind the transparent bars, so it must match the page.
            Window.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(color));
            Window.SetStatusBarColor(color);
            Window.SetNavigationBarColor(color);
            if ((int)Build.VERSION.SdkInt >= 23)
            {
                SystemUiFlags flags = dark
                    ? (SystemUiFlags)0
                    : SystemUiFlags.LightStatusBar | SystemUiFlags.LightNavigationBar;
                Window.DecorView.SystemUiFlags = flags;
            }
        }

        private void AddGap(LinearLayout parent, int height)
        {
            parent.AddView(new View(this), new LinearLayout.LayoutParams(1, Dp(height)));
        }

        private int _statusOnColor;
        private int _statusOffColor;

        private Android.Graphics.Drawables.Drawable RoundedBackground(int color, int strokeColor = 0, int radiusDp = 18)
        {
            var drawable = new Android.Graphics.Drawables.GradientDrawable();
            drawable.SetColor(new Android.Graphics.Color(color));
            drawable.SetCornerRadius(Dp(radiusDp));
            if (strokeColor != 0) drawable.SetStroke(Dp(1), new Android.Graphics.Color(strokeColor));
            return drawable;
        }

        private int Dp(int value) => (int)(value * Resources.DisplayMetrics.Density + 0.5f);

        private void OpenFolderPicker()
        {
            OpenFolderPicker(SmbService.KeyShareRoot);
        }

        private void OpenFolderPicker(string preferenceKey)
        {
            _pendingFolderPreferenceKey = preferenceKey;
            _folderPickerReturnHome = _name != null && !_showingHistory;
            try
            {
                var intent = new Intent(Android.Content.Intent.ActionOpenDocumentTree);
                intent.AddFlags(ActivityFlags.GrantReadUriPermission
                    | ActivityFlags.GrantWriteUriPermission
                    | ActivityFlags.GrantPersistableUriPermission);
                StartActivityForResult(intent, FolderRequestCode);
            }
            catch (Exception ex)
            {
                Toast.MakeText(this, "Folder picker unavailable: " + ex.Message, ToastLength.Long).Show();
            }
        }

        private void SaveSelectedFolder(Intent data)
        {
            try
            {
                Android.Net.Uri uri = data?.Data;
                if (uri == null) return;
                string documentId = Android.Provider.DocumentsContract.GetTreeDocumentId(uri);
                int colon = documentId?.IndexOf(':') ?? -1;
                if (colon < 0 || !string.Equals(documentId.Substring(0, colon), "primary", StringComparison.OrdinalIgnoreCase))
                    throw new UnauthorizedAccessException("Choose a folder inside internal storage.");

                string relative = documentId.Substring(colon + 1).Replace('/', Path.DirectorySeparatorChar);
                string storageRoot = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
                string selected = ShareRootPath.Resolve(storageRoot, Path.Combine(storageRoot, relative));
                if (!Directory.Exists(selected))
                    throw new DirectoryNotFoundException("That folder is no longer available.");

                try
                {
                    ActivityFlags grantFlags = data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
                    if (grantFlags != (ActivityFlags)0) ContentResolver.TakePersistableUriPermission(uri, grantFlags);
                }
                catch { }

                string preferenceKey = string.IsNullOrEmpty(_pendingFolderPreferenceKey) ? SmbService.KeyShareRoot : _pendingFolderPreferenceKey;
                Preferences.Edit().PutString(preferenceKey, selected).Apply();
                _pendingFolderPreferenceKey = null;
                RefreshServicesForSelectedFolder();
                string protocol = preferenceKey == SmbService.KeyFtpShareRoot ? "FTP"
                    : preferenceKey == SmbService.KeyHttpShareRoot ? "HTTP"
                    : preferenceKey == SmbService.KeyDlnaShareRoot ? "DLNA" : "SMB";
                Toast.MakeText(this, protocol + " folder updated.", ToastLength.Short).Show();
            }
            catch (Exception ex)
            {
                Toast.MakeText(this, ex.Message, ToastLength.Long).Show();
            }
            if (_folderPickerReturnHome) BuildHome(Preferences.GetBoolean(KeyDark, false));
            else BuildSettings(Preferences.GetBoolean(KeyDark, false));
            _folderPickerReturnHome = false;
        }

        private void RefreshServicesForSelectedFolder()
        {
            SmbService service = _service;
            if (service != null)
            {
                Task.Run(() =>
                {
                    try { service.RefreshShareRoot(); }
                    catch (Exception ex) { Android.Util.Log.Error("ShareNest-UI", "Could not reload the selected folder: " + ex.Message); }
                    RunOnUiThread(RefreshUi);
                });
                return;
            }

            bool anyEnabled = SmbService.IsProtocolEnabled(SmbService.KeySmbEnabled)
                || SmbService.IsProtocolEnabled(SmbService.KeyFtpEnabled)
                || SmbService.IsProtocolEnabled(SmbService.KeyDlnaEnabled)
                || SmbService.IsProtocolEnabled(SmbService.KeyHttpEnabled);
            if (!anyEnabled) return;
            var intent = new Intent(this, typeof(SmbService));
            intent.PutExtra(SmbService.ExtraRefreshShareRoot, true);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
            else StartService(intent);
        }

        private bool RequiresLocalNetworkPermission()
        {
            return (int)Build.VERSION.SdkInt >= 37
                && (int)ApplicationInfo.TargetSdkVersion >= 37;
        }

        private bool HasLocalNetworkAccess()
        {
            return CheckSelfPermission(LocalNetworkPermission) == Android.Content.PM.Permission.Granted;
        }

        private void RequestLocalNetworkAccess()
        {
            try
            {
                RequestPermissions(new[] { LocalNetworkPermission }, LocalNetworkRequestCode);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("ShareNest-UI", "Local network permission request failed: " + ex.Message);
                RejectPendingProtocol("Local network access is needed to share files on Wi-Fi.");
            }
        }

        private void ResumePendingProtocol()
        {
            string key = _pendingProtocolKey;
            _pendingProtocolKey = null;
            if (!string.IsNullOrEmpty(key)) OnProtocolChanged(key, true);
        }

        private void RejectPendingProtocol(string message)
        {
            string key = _pendingProtocolKey;
            _pendingProtocolKey = null;
            if (string.IsNullOrEmpty(key)) return;

            Preferences.Edit().PutBoolean(key, false).Apply();
            Android.Widget.Switch toggle = ToggleForKey(key);
            if (toggle != null)
            {
                _suppressToggleEvents = true;
                try { toggle.Checked = false; }
                finally { _suppressToggleEvents = false; }
            }
            Toast.MakeText(this, message, ToastLength.Long).Show();
            OnProtocolChanged(key, false);
        }

        private bool HasStorageAccess()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30)) return Android.OS.Environment.IsExternalStorageManager;
            return CheckSelfPermission(Android.Manifest.Permission.WriteExternalStorage) == Android.Content.PM.Permission.Granted;
        }

        private void RequestStorageAccessIfNeeded()
        {
            try
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                    StartActivityForResult(new Intent(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                        Android.Net.Uri.Parse("package:" + PackageName)), StorageRequestCode);
                else
                    RequestPermissions(new[] { Android.Manifest.Permission.ReadExternalStorage, Android.Manifest.Permission.WriteExternalStorage }, StorageRequestCode);
            }
            catch (Exception ex)
            {
                Toast.MakeText(this, "Could not open storage access settings: " + ex.Message, ToastLength.Long).Show();
                RejectPendingProtocol("Could not open storage access settings.");
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            if (requestCode == FolderRequestCode)
            {
                if (resultCode == Result.Ok) SaveSelectedFolder(data);
                else
                {
                    _pendingFolderPreferenceKey = null;
                    if (_folderPickerReturnHome) BuildHome(Preferences.GetBoolean(KeyDark, false));
                    else BuildSettings(Preferences.GetBoolean(KeyDark, false));
                    _folderPickerReturnHome = false;
                }
                return;
            }
            if (requestCode != StorageRequestCode || string.IsNullOrEmpty(_pendingProtocolKey)) return;
            if (HasStorageAccess()) ResumePendingProtocol();
            else RejectPendingProtocol("Storage access is needed to share files.");
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Android.Content.PM.Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (string.IsNullOrEmpty(_pendingProtocolKey)) return;

            if (requestCode == StorageRequestCode)
            {
                if (HasStorageAccess()) ResumePendingProtocol();
                else RejectPendingProtocol("Storage access is needed to share files.");
                return;
            }

            if (requestCode == LocalNetworkRequestCode)
            {
                if (HasLocalNetworkAccess()) ResumePendingProtocol();
                else RejectPendingProtocol("Local network access is needed to share files on Wi-Fi.");
            }
        }

        private Android.Widget.Switch ToggleForKey(string key)
        {
            if (key == SmbService.KeySmbEnabled) return _smb;
            if (key == SmbService.KeyFtpEnabled) return _ftp;
            if (key == SmbService.KeyDlnaEnabled) return _upnp;
            return _http;
        }
    }
}