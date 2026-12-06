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
    public class MainActivity : Activity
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

        private void BuildHome(bool dark)
        {
            _showingHistory = false;
            _historyList = null;
            _dashboardSummary = null;
            _connectionsSummary = null;
            _statusOnColor = GetAccentColor(dark);
            _statusOffColor = dark ? unchecked((int)0xFFB9C4BD) : unchecked((int)0xFF6E7B73);
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF5F7F4);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int green = GetAccentColor(dark);
            int paleGreen = GetAccentSoftColor(dark);
            int border = dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6);

            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int screenWidth = Resources.Configuration.ScreenWidthDp;
            int horizontalPadding = screenWidth < 380 ? 16 : screenWidth >= 600 ? 48 : 22;
            page.SetPadding(Dp(horizontalPadding), Dp(20), Dp(horizontalPadding), Dp(24));
            page.SetBackgroundColor(new Android.Graphics.Color(background));
            ApplySystemBars(background, dark);

            var scroll = new ScrollView(this) { FillViewport = true };
            scroll.AddView(page);

            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            var mark = new ImageView(this);
            mark.SetScaleType(ImageView.ScaleType.CenterInside);
            mark.SetImageResource(Resource.Drawable.ic_launcher_foreground);
            mark.SetPadding(0, 0, 0, 0);
            mark.Background = RoundedBackground(green, 0, 12);
            header.AddView(mark, new LinearLayout.LayoutParams(Dp(36), Dp(36)));

            var brand = new LinearLayout(this) { Orientation = Orientation.Vertical };
            brand.SetPadding(Dp(8), 0, 0, 0);
            var title = new TextView(this) { Text = AppName, TextSize = 20 };
            _name = title;
            title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            title.SetTextColor(new Android.Graphics.Color(text));
            brand.AddView(title);
            var tagline = new TextView(this) { Text = "Share. Stream. Access.", TextSize = 11 };
            tagline.SetTextColor(new Android.Graphics.Color(muted));
            brand.AddView(tagline);
            header.AddView(brand, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            var settings = new TextView(this) { Text = "⚙", TextSize = 21, Gravity = GravityFlags.Center, ContentDescription = "Settings" };
            settings.SetTextColor(new Android.Graphics.Color(text));
            settings.Background = RoundedBackground(surface, dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6), 14);
            settings.Click += (s, e) => ShowSettings();
            header.AddView(settings, new LinearLayout.LayoutParams(Dp(40), Dp(40)));
            page.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(50)));
            AddGap(page, 18);

            var active = _service != null && (_service.IsSmbRunning || _service.IsFtpRunning || _service.IsDlnaRunning || _service.IsHttpRunning);
            var badge = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            badge.SetGravity(GravityFlags.CenterVertical);
            badge.SetPadding(Dp(11), Dp(7), Dp(11), Dp(7));
            badge.Background = RoundedBackground(active ? paleGreen : surface, active ? 0 : unchecked((int)0xFFE6EBE6), 14);
            var dot = new View(this);
            var dotDrawable = new Android.Graphics.Drawables.GradientDrawable();
            dotDrawable.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            dotDrawable.SetColor(new Android.Graphics.Color(active ? green : muted));
            dot.Background = dotDrawable;
            badge.AddView(dot, new LinearLayout.LayoutParams(Dp(7), Dp(7)));
            var statusText = new TextView(this) { Text = active ? "SHARING ACTIVE" : "ALL SERVICES OFF", TextSize = 10 };
            statusText.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            statusText.SetTextColor(new Android.Graphics.Color(active ? green : muted));
            var statusParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            statusParams.LeftMargin = Dp(8);
            badge.AddView(statusText, statusParams);
            _overallStatus = statusText;
            page.AddView(badge, new LinearLayout.LayoutParams(Dp(134), Dp(28)));
            AddGap(page, 18);

            var address = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            address.SetGravity(GravityFlags.CenterVertical);
            address.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
            address.Background = RoundedBackground(green, green, 20);
            var wifi = new TextView(this) { Text = "⌁", TextSize = 25, Gravity = GravityFlags.Center };
            wifi.SetTextColor(Android.Graphics.Color.White);
            wifi.Background = RoundedBackground(unchecked((int)0xFF2A7A59), 0, 14);
            address.AddView(wifi, new LinearLayout.LayoutParams(Dp(42), Dp(42)));
            var ipLabels = new LinearLayout(this) { Orientation = Orientation.Vertical };
            ipLabels.SetPadding(Dp(12), 0, 0, 0);
            var ipCaption = new TextView(this) { Text = "YOUR LOCAL ADDRESS", TextSize = 10 };
            ipCaption.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            ipCaption.SetTextColor(new Android.Graphics.Color(unchecked((int)0xFFB8D9C6)));
            ipLabels.AddView(ipCaption);
            _ip = new TextView(this) { Text = "Waiting for Wi-Fi", TextSize = 18 };
            _ip.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            _ip.SetTextColor(Android.Graphics.Color.White);
            ipLabels.AddView(_ip);
            address.AddView(ipLabels, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var copy = new TextView(this) { Text = "⧉", TextSize = 20, Gravity = GravityFlags.Center, ContentDescription = "Copy local address" };
            copy.SetTextColor(Android.Graphics.Color.White);
            copy.Click += (s, e) =>
            {
                var value = _service?.LanIpv4;
                if (!string.IsNullOrEmpty(value))
                {
                    var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                    if (clipboard != null) clipboard.PrimaryClip = ClipData.NewPlainText("ShareNest IP", value);
                    Toast.MakeText(this, "IP address copied.", ToastLength.Short).Show();
                }
            };
            address.AddView(copy, new LinearLayout.LayoutParams(Dp(28), Dp(42)));
            page.AddView(address, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(90)));
            AddGap(page, 20);

            var sectionTitle = new TextView(this) { Text = "Sharing services", TextSize = 17 };
            sectionTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            sectionTitle.SetTextColor(new Android.Graphics.Color(text));
            page.AddView(sectionTitle);
            var sectionHint = new TextView(this) { Text = "Choose what’s available on your network", TextSize = 11 };
            sectionHint.SetTextColor(new Android.Graphics.Color(muted));
            page.AddView(sectionHint);
            AddGap(page, 12);

            AddProtocolRow(page, surface, text, muted, border, "SMB / Samba", SmbService.KeySmbEnabled, "▤", 0, dark);
            AddProtocolFolderRow(page, "SMB", SmbService.KeyShareRoot, surface, text, muted, border, dark);
            AddProtocolRow(page, surface, text, muted, border, "FTP", SmbService.KeyFtpEnabled, "⇄", 1, dark);
            AddProtocolFolderRow(page, "FTP", SmbService.KeyFtpShareRoot, surface, text, muted, border, dark);
            AddProtocolRow(page, surface, text, muted, border, "UPnP / DLNA", SmbService.KeyDlnaEnabled, "◉", 2, dark);
            AddProtocolFolderRow(page, "DLNA", SmbService.KeyDlnaShareRoot, surface, text, muted, border, dark);
            AddProtocolRow(page, surface, text, muted, border, "HTTP", SmbService.KeyHttpEnabled, "↗", 3, dark);
            AddProtocolFolderRow(page, "HTTP", SmbService.KeyHttpShareRoot, surface, text, muted, border, dark);

            AddGap(page, 6);
            var connectionTip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            connectionTip.SetGravity(GravityFlags.CenterVertical);
            connectionTip.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
            connectionTip.Background = RoundedBackground(paleGreen, border, 16);
            connectionTip.Clickable = true;
            connectionTip.Focusable = true;
            connectionTip.ContentDescription = "Connection help. Tap for setup instructions.";
            connectionTip.Click += (s, e) => ShowConnectionGuide();
            var tipIcon = new TextView(this) { Text = "i", TextSize = 17, Gravity = GravityFlags.Center };
            tipIcon.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            tipIcon.SetTextColor(new Android.Graphics.Color(Android.Graphics.Color.ParseColor("#FFFFFF")));
            tipIcon.Background = RoundedBackground(green, 0, 11);
            connectionTip.AddView(tipIcon, new LinearLayout.LayoutParams(Dp(34), Dp(34)));
            var tipCopy = new LinearLayout(this) { Orientation = Orientation.Vertical };
            tipCopy.SetPadding(Dp(12), 0, 0, 0);
            var tipTitle = new TextView(this) { Text = "Connect on the same Wi-Fi", TextSize = 12 };
            tipTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            tipTitle.SetTextColor(new Android.Graphics.Color(text));
            tipCopy.AddView(tipTitle);
            var tipDescription = new TextView(this) { Text = "Use the address above on another device.", TextSize = 10 };
            tipDescription.SetTextColor(new Android.Graphics.Color(muted));
            tipCopy.AddView(tipDescription);
            connectionTip.AddView(tipCopy, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            page.AddView(connectionTip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(72)));

            AddGap(page, 12);
            var dashboard = new LinearLayout(this) { Orientation = Orientation.Vertical };
            dashboard.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
            dashboard.Background = RoundedBackground(surface, border);
            var dashboardHeader = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            dashboardHeader.SetGravity(GravityFlags.CenterVertical);
            var dashboardTitle = new TextView(this) { Text = "Live overview", TextSize = 14 };
            dashboardTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            dashboardTitle.SetTextColor(new Android.Graphics.Color(text));
            dashboardHeader.AddView(dashboardTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var historyButton = new TextView(this) { Text = "Recent activity  ›", TextSize = 11 };
            historyButton.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            historyButton.SetTextColor(new Android.Graphics.Color(green));
            historyButton.Click += (s, e) => ShowTransferHistory(Preferences.GetBoolean(KeyDark, false));
            dashboardHeader.AddView(historyButton);
            dashboard.AddView(dashboardHeader);
            AddGap(dashboard, 8);
            _dashboardSummary = new TextView(this) { Text = "Checking services…", TextSize = 12 };
            _dashboardSummary.SetTextColor(new Android.Graphics.Color(text));
            dashboard.AddView(_dashboardSummary);
            _connectionsSummary = new TextView(this) { Text = "Checking connected devices…", TextSize = 10 };
            _connectionsSummary.SetTextColor(new Android.Graphics.Color(muted));
            dashboard.AddView(_connectionsSummary);
            AddGap(dashboard, 10);
            var dashboardActions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            dashboardActions.SetGravity(GravityFlags.CenterVertical);
            var copyAddresses = new TextView(this) { Text = "Addresses", TextSize = 11, Gravity = GravityFlags.Center, ContentDescription = "Copy active sharing addresses" };
            copyAddresses.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            copyAddresses.SetTextColor(new Android.Graphics.Color(green));
            copyAddresses.Background = RoundedBackground(paleGreen, border, 12);
            copyAddresses.SetPadding(Dp(4), Dp(10), Dp(4), Dp(10));
            copyAddresses.Click += (s, e) => CopyShareAddresses();
            var addressActionParams = new LinearLayout.LayoutParams(0, Dp(44), 1f);
            addressActionParams.RightMargin = Dp(6);
            dashboardActions.AddView(copyAddresses, addressActionParams);
            var qrButton = new TextView(this) { Text = "QR code", TextSize = 11, Gravity = GravityFlags.Center, ContentDescription = "Show connection QR code" };
            qrButton.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            qrButton.SetTextColor(new Android.Graphics.Color(text));
            qrButton.Background = RoundedBackground(surface, border, 12);
            qrButton.SetPadding(Dp(4), Dp(10), Dp(4), Dp(10));
            qrButton.Click += (s, e) => ShowConnectionQr();
            var qrActionParams = new LinearLayout.LayoutParams(0, Dp(44), 1f);
            qrActionParams.RightMargin = Dp(6);
            dashboardActions.AddView(qrButton, qrActionParams);
            var diagnosticsButton = new TextView(this) { Text = "Diagnostics", TextSize = 11, Gravity = GravityFlags.Center, ContentDescription = "View service diagnostics" };
            diagnosticsButton.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            diagnosticsButton.SetTextColor(new Android.Graphics.Color(text));
            diagnosticsButton.Background = RoundedBackground(surface, border, 12);
            diagnosticsButton.SetPadding(Dp(4), Dp(10), Dp(4), Dp(10));
            diagnosticsButton.Click += (s, e) => ShowDiagnostics();
            dashboardActions.AddView(diagnosticsButton, new LinearLayout.LayoutParams(0, Dp(44), 1f));
            dashboard.AddView(dashboardActions);
            page.AddView(dashboard, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            SetContentView(scroll);
            RefreshUi();
        }

        private void StyleSwitch(Android.Widget.Switch toggle, bool dark)
        {
            int accent = GetAccentColor(dark);
            int inactiveTrack = dark ? unchecked((int)0xFF39453E) : unchecked((int)0xFFE6EBE6);
            int inactiveThumb = dark ? unchecked((int)0xFFCAD3CC) : unchecked((int)0xFFFFFFFF);
            int[][] states = new int[][]
            {
                new int[] { Android.Resource.Attribute.StateChecked },
                new int[0]
            };
            toggle.ThumbTintList = new Android.Content.Res.ColorStateList(states, new int[]
            {
                Android.Graphics.Color.White.ToArgb(),
                inactiveThumb
            });
            toggle.TrackTintList = new Android.Content.Res.ColorStateList(states, new int[]
            {
                accent,
                inactiveTrack
            });
            toggle.SetPadding(0, 0, 0, 0);
        }

        private void AddProtocolRow(LinearLayout parent, int surface, int textColor, int mutedColor, int border, string title, string key, string iconText, int index, bool dark)
        {
            var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            card.SetGravity(GravityFlags.CenterVertical);
            card.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));
            card.Background = RoundedBackground(surface, border);

            var icon = new TextView(this) { Text = iconText, TextSize = 19, Gravity = GravityFlags.Center, ContentDescription = title + " service icon" };
            icon.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            int accent = GetAccentColor(dark);
            icon.SetTextColor(new Android.Graphics.Color(accent));
            icon.Background = RoundedBackground(dark ? unchecked((int)0xFF23372D) : unchecked((int)0xFFF0F5F1), 0, 13);
            card.AddView(icon, new LinearLayout.LayoutParams(Dp(40), Dp(40)));

            var labels = new LinearLayout(this) { Orientation = Orientation.Vertical };
            labels.SetPadding(Dp(12), 0, Dp(8), 0);
            var heading = new TextView(this) { Text = title, TextSize = 14 };
            heading.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            heading.SetTextColor(new Android.Graphics.Color(textColor));
            labels.AddView(heading);
            _protocolStatus[index] = new TextView(this) { Text = "Off", TextSize = 10 };
            _protocolStatus[index].SetTextColor(new Android.Graphics.Color(mutedColor));
            labels.AddView(_protocolStatus[index]);
            card.AddView(labels, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            var toggle = new Android.Widget.Switch(this) { Checked = Preferences.GetBoolean(key, false), ContentDescription = "Enable or disable " + title };
            StyleSwitch(toggle, dark);
            toggle.CheckedChange += (s, e) => { if (!_suppressToggleEvents) OnProtocolChanged(key, e.IsChecked); };
            switch (index)
            {
                case 0: _smb = toggle; break;
                case 1: _ftp = toggle; break;
                case 2: _upnp = toggle; break;
                default: _http = toggle; break;
            }
            card.AddView(toggle);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(80));
            lp.BottomMargin = Dp(10);
            parent.AddView(card, lp);
        }

        private void AddProtocolFolderRow(LinearLayout parent, string protocol, string preferenceKey, int surface, int textColor, int mutedColor, int border, bool dark)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(Dp(12), Dp(5), Dp(10), Dp(5));
            row.Background = RoundedBackground(surface, border, 12);
            var labels = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var heading = new TextView(this) { Text = protocol + " folder", TextSize = 10 };
            heading.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            heading.SetTextColor(new Android.Graphics.Color(mutedColor));
            labels.AddView(heading);
            var path = new TextView(this) { Text = GetFolderDisplayName(GetProtocolFolder(preferenceKey)), TextSize = 11, Ellipsize = Android.Text.TextUtils.TruncateAt.Middle };
            path.SetSingleLine(true);
            path.SetTextColor(new Android.Graphics.Color(textColor));
            labels.AddView(path);
            row.AddView(labels, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var choose = new TextView(this) { Text = "Change", TextSize = 11, Gravity = GravityFlags.Center, ContentDescription = "Choose " + protocol + " shared folder" };
            choose.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            choose.SetTextColor(new Android.Graphics.Color(GetAccentColor(dark)));
            choose.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
            choose.Click += (s, e) => OpenFolderPicker(preferenceKey);
            row.AddView(choose, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(36)));
            row.Click += (s, e) => OpenFolderPicker(preferenceKey);
            parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(52)));
            AddGap(parent, 8);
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
            _ip.Text = string.IsNullOrEmpty(ip) ? "Waiting for local network" : ip;
            bool smb = _service?.IsSmbRunning ?? false;
            bool ftp = _service?.IsFtpRunning ?? false;
            bool upnp = _service?.IsDlnaRunning ?? false;
            bool http = _service?.IsHttpRunning ?? false;
            if (_overallStatus != null)
            {
                bool any = smb || ftp || upnp || http;
                _overallStatus.Text = any ? "SHARING ACTIVE" : "ALL SERVICES OFF";
                _overallStatus.SetTextColor(new Android.Graphics.Color(any ? _statusOnColor : _statusOffColor));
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
                _protocolStatus[index].SetTextColor(new Android.Graphics.Color(unchecked((int)0xFFB54735)));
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

        private void BuildSettings(bool dark)
        {
            _showingHistory = false;
            _historyList = null;
            _dashboardSummary = null;
            _connectionsSummary = null;
            _name = null;
            _ip = null;
            _protocolStatus = new TextView[4];
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF5F7F4);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int green = GetAccentColor(dark);
            int pale = GetAccentSoftColor(dark);
            int border = dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6);

            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int screenWidth = Resources.Configuration.ScreenWidthDp;
            int horizontalPadding = screenWidth < 380 ? 16 : screenWidth >= 600 ? 48 : 22;
            page.SetPadding(Dp(horizontalPadding), Dp(20), Dp(horizontalPadding), Dp(24));
            page.SetBackgroundColor(new Android.Graphics.Color(background));
            ApplySystemBars(background, dark);
            var scroll = new ScrollView(this) { FillViewport = true };
            scroll.AddView(page);

            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            var back = new TextView(this) { Text = "‹", TextSize = 28, Gravity = GravityFlags.Center };
            back.SetTextColor(new Android.Graphics.Color(text));
            back.Background = RoundedBackground(surface, border);
            back.Click += (s, e) => BuildHome(Preferences.GetBoolean(KeyDark, false));
            header.AddView(back, new LinearLayout.LayoutParams(Dp(40), Dp(40)));
            var title = new TextView(this) { Text = "Settings", TextSize = 22 };
            title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            title.SetTextColor(new Android.Graphics.Color(text));
            var titleParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            titleParams.LeftMargin = Dp(12);
            header.AddView(title, titleParams);
            page.AddView(header);
            AddGap(page, 14);
            var intro = new TextView(this) { Text = "Make ShareNest yours", TextSize = 12 };
            intro.SetTextColor(new Android.Graphics.Color(muted));
            page.AddView(intro);
            AddGap(page, 18);

            var appearance = new LinearLayout(this) { Orientation = Orientation.Vertical };
            appearance.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));
            appearance.Background = RoundedBackground(surface, border);
            var cap = new TextView(this) { Text = "APPEARANCE", TextSize = 10 };
            cap.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            cap.SetTextColor(new Android.Graphics.Color(muted));
            appearance.AddView(cap);
            AddGap(appearance, 14);

            var appNameRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            appNameRow.SetGravity(GravityFlags.CenterVertical);
            var nameStack = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var nameTitle = new TextView(this) { Text = "App name", TextSize = 13 };
            nameTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            nameTitle.SetTextColor(new Android.Graphics.Color(text));
            nameStack.AddView(nameTitle);
            var nameValue = new TextView(this) { Text = AppName, TextSize = 10 };
            nameValue.SetTextColor(new Android.Graphics.Color(muted));
            nameStack.AddView(nameValue);
            appNameRow.AddView(nameStack, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var editName = new TextView(this) { Text = "Edit  ›", TextSize = 11 };
            editName.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            editName.SetTextColor(new Android.Graphics.Color(green));
            editName.Click += (s, e) => ShowAppNameEditor(dark);
            appNameRow.AddView(editName);
            appNameRow.Click += (s, e) => ShowAppNameEditor(dark);
            appearance.AddView(appNameRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48)));

            var divider = new View(this);
            divider.SetBackgroundColor(new Android.Graphics.Color(border));
            appearance.AddView(divider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(1)));
            AddGap(appearance, 10);

            var themeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            themeRow.SetGravity(GravityFlags.CenterVertical);
            var themeLabel = new TextView(this) { Text = "Theme", TextSize = 13 };
            themeLabel.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            themeLabel.SetTextColor(new Android.Graphics.Color(text));
            themeRow.AddView(themeLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var themeOptions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            themeOptions.SetPadding(Dp(3), Dp(3), Dp(3), Dp(3));
            themeOptions.Background = RoundedBackground(dark ? unchecked((int)0xFF151D19) : unchecked((int)0xFFF0F5F1));
            var lightOption = new TextView(this) { Text = "Light", TextSize = 10, Gravity = GravityFlags.Center };
            lightOption.SetTextColor(new Android.Graphics.Color(dark ? muted : green));
            if (!dark) lightOption.Background = RoundedBackground(surface);
            lightOption.Click += (s, e) => SetTheme(false);
            themeOptions.AddView(lightOption, new LinearLayout.LayoutParams(Dp(70), Dp(28)));
            var darkOption = new TextView(this) { Text = "Dark", TextSize = 10, Gravity = GravityFlags.Center };
            darkOption.SetTextColor(new Android.Graphics.Color(dark ? green : muted));
            if (dark) darkOption.Background = RoundedBackground(surface);
            darkOption.Click += (s, e) => SetTheme(true);
            themeOptions.AddView(darkOption, new LinearLayout.LayoutParams(Dp(70), Dp(28)));
            themeRow.AddView(themeOptions);
            appearance.AddView(themeRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(44)));
            AddGap(appearance, 10);
            var accentRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            accentRow.SetGravity(GravityFlags.CenterVertical);
            var accentLabel = new TextView(this) { Text = "Accent", TextSize = 13 };
            accentLabel.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            accentLabel.SetTextColor(new Android.Graphics.Color(text));
            accentRow.AddView(accentLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            string selectedAccent = Preferences.GetString(KeyAccent, "green");
            AddAccentOption(accentRow, "Green", "green", selectedAccent, dark, surface, border);
            AddAccentOption(accentRow, "Cyan", "cyan", selectedAccent, dark, surface, border);
            AddAccentOption(accentRow, "Violet", "violet", selectedAccent, dark, surface, border);
            appearance.AddView(accentRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42)));
            page.AddView(appearance);
            AddGap(page, 16);

            var folderCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
            folderCard.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
            folderCard.Background = RoundedBackground(surface, border);
            var folderRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            folderRow.SetGravity(GravityFlags.CenterVertical);
            var folderText = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var folderTitle = new TextView(this) { Text = "Default folder · SMB", TextSize = 14 };
            folderTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            folderTitle.SetTextColor(new Android.Graphics.Color(text));
            folderText.AddView(folderTitle);
            string storageRoot = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
            string selectedRoot = SmbService.ShareRoot;
            string selectedLabel = "Internal storage";
            try
            {
                string relative = Path.GetRelativePath(Path.GetFullPath(storageRoot), Path.GetFullPath(selectedRoot));
                if (relative != ".") selectedLabel = relative.Replace(Path.DirectorySeparatorChar, '/');
            }
            catch { }
            var folderValue = new TextView(this) { Text = selectedLabel, TextSize = 11 };
            folderValue.SetTextColor(new Android.Graphics.Color(muted));
            folderText.AddView(folderValue);
            folderRow.AddView(folderText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var chooseFolder = new TextView(this) { Text = "Choose", TextSize = 12 };
            chooseFolder.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            chooseFolder.SetTextColor(new Android.Graphics.Color(green));
            folderRow.AddView(chooseFolder);
            folderCard.AddView(folderRow);
            var folderHint = new TextView(this) { Text = "FTP, HTTP and DLNA can use separate folders from the home screen.", TextSize = 10 };
            folderHint.SetTextColor(new Android.Graphics.Color(muted));
            folderCard.AddView(folderHint);
            folderCard.Click += (s, e) => OpenFolderPicker();
            chooseFolder.Click += (s, e) => OpenFolderPicker();
            page.AddView(folderCard);
            AddGap(page, 18);

            var credentials = new LinearLayout(this) { Orientation = Orientation.Vertical };
            credentials.SetPadding(Dp(16), Dp(16), Dp(16), Dp(16));
            credentials.Background = RoundedBackground(surface, border);
            var credentialsTitle = new TextView(this) { Text = "Access credentials", TextSize = 15 };
            credentialsTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            credentialsTitle.SetTextColor(new Android.Graphics.Color(text));
            credentials.AddView(credentialsTitle);
            AddGap(credentials, 4);
            var credentialsHint = new TextView(this) { Text = "Protect connections to your shared files.", TextSize = 11 };
            credentialsHint.SetTextColor(new Android.Graphics.Color(muted));
            credentials.AddView(credentialsHint);
            AddGap(credentials, 14);

            AddCredentialSection(credentials, "SMB / SAMBA", muted, green, surface, text, border);
            AddGap(credentials, 12);
            AddCredentialSection(credentials, "FTP", muted, green, surface, text, border);
            page.AddView(credentials);
            AddGap(page, 20);

            if (SmbService.ConfiguredPassword == SmbService.DefaultPassword)
            {
                var securityWarning = new TextView(this)
                {
                    Text = "Security warning: the default password is widely known. Change it before enabling SMB or FTP.",
                    TextSize = 11
                };
                securityWarning.SetTextColor(new Android.Graphics.Color(unchecked((int)0xFFB54735)));
                securityWarning.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
                securityWarning.Background = RoundedBackground(dark ? unchecked((int)0xFF382720) : unchecked((int)0xFFFFF0E8), border);
                page.AddView(securityWarning, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                AddGap(page, 10);
            }

            var note = new TextView(this) { Text = "App-private credentials · Share only on trusted Wi-Fi. HTTP is read-only, but not password-protected.", TextSize = 10, Gravity = GravityFlags.CenterVertical };
            note.SetPadding(Dp(12), 0, Dp(12), 0);
            note.SetTextColor(new Android.Graphics.Color(green));
            note.Background = RoundedBackground(pale, pale);
            page.AddView(note, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(58)));
            SetContentView(scroll);
        }

        private void AddCredentialSection(LinearLayout parent, string title, int muted, int green, int surface, int text, int border)
        {
            var label = new TextView(this) { Text = title, TextSize = 10 };
            label.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            label.SetTextColor(new Android.Graphics.Color(green));
            parent.AddView(label);
            AddGap(parent, 7);

            var userRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            userRow.SetGravity(GravityFlags.CenterVertical);
            userRow.SetPadding(Dp(12), 0, Dp(12), 0);
            userRow.Background = RoundedBackground(surface, border);
            var user = new TextView(this) { Text = "Username  ·  " + SmbService.ConfiguredUsername, TextSize = 12 };
            user.SetTextColor(new Android.Graphics.Color(text));
            userRow.AddView(user, new LinearLayout.LayoutParams(0, Dp(42), 1f));
            var edit = new TextView(this) { Text = "✎", TextSize = 14 };
            edit.SetTextColor(new Android.Graphics.Color(muted));
            userRow.AddView(edit);
            userRow.Click += (s, e) => ShowCredentialsEditor();
            edit.Click += (s, e) => ShowCredentialsEditor();
            parent.AddView(userRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42)));
            AddGap(parent, 6);

            var passwordRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            passwordRow.SetGravity(GravityFlags.CenterVertical);
            passwordRow.SetPadding(Dp(12), 0, Dp(12), 0);
            passwordRow.Background = RoundedBackground(surface, border);
            var password = new TextView(this) { Text = "Password", TextSize = 12 };
            password.SetTextColor(new Android.Graphics.Color(text));
            passwordRow.AddView(password, new LinearLayout.LayoutParams(0, Dp(42), 1f));
            var mask = new TextView(this) { Text = "••••••••", TextSize = 12 };
            mask.SetTextColor(new Android.Graphics.Color(muted));
            passwordRow.AddView(mask);
            passwordRow.Click += (s, e) => ShowCredentialsEditor();
            parent.AddView(passwordRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42)));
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

        private void AddAccentOption(LinearLayout parent, string label, string value, string selected, bool dark, int surface, int border)
        {
            bool isSelected = string.Equals(value, selected, StringComparison.OrdinalIgnoreCase);
            var option = new TextView(this) { Text = label, TextSize = 10, Gravity = GravityFlags.Center };
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            option.SetTextColor(new Android.Graphics.Color(isSelected ? GetAccentColor(dark) : muted));
            option.Background = RoundedBackground(isSelected ? GetAccentSoftColor(dark) : surface, isSelected ? GetAccentColor(dark) : border, 12);
            option.Click += (s, e) =>
            {
                Preferences.Edit().PutString(KeyAccent, value).Apply();
                BuildSettings(Preferences.GetBoolean(KeyDark, dark));
            };
            var lp = new LinearLayout.LayoutParams(Dp(58), Dp(30));
            lp.LeftMargin = Dp(4);
            parent.AddView(option, lp);
        }

        private int GetAccentColor(bool dark)
        {
            string accent = Preferences.GetString(KeyAccent, "green");
            if (string.Equals(accent, "cyan", StringComparison.OrdinalIgnoreCase))
                return Android.Graphics.Color.ParseColor(dark ? "#70DDF5" : "#007F99");
            if (string.Equals(accent, "violet", StringComparison.OrdinalIgnoreCase))
                return Android.Graphics.Color.ParseColor(dark ? "#C5A7FF" : "#6941C6");
            return dark ? unchecked((int)0xFF78CDA2) : unchecked((int)0xFF176B4A);
        }

        private int GetAccentSoftColor(bool dark)
        {
            string accent = Preferences.GetString(KeyAccent, "green");
            if (string.Equals(accent, "cyan", StringComparison.OrdinalIgnoreCase))
                return Android.Graphics.Color.ParseColor(dark ? "#1C3540" : "#E2F7FC");
            if (string.Equals(accent, "violet", StringComparison.OrdinalIgnoreCase))
                return Android.Graphics.Color.ParseColor(dark ? "#302742" : "#F0E9FF");
            return dark ? unchecked((int)0xFF23372D) : unchecked((int)0xFFE6F2EA);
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

        private void ShowTransferHistory(bool dark)
        {
            _showingHistory = true;
            _name = null;
            _ip = null;
            _protocolStatus = new TextView[4];
            _dashboardSummary = null;
            _connectionsSummary = null;
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF5F7F4);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int border = dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6);
            int accent = GetAccentColor(dark);
            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int screenWidth = Resources.Configuration.ScreenWidthDp;
            int horizontalPadding = screenWidth < 380 ? 16 : screenWidth >= 600 ? 48 : 22;
            page.SetPadding(Dp(horizontalPadding), Dp(20), Dp(horizontalPadding), Dp(24));
            page.SetBackgroundColor(new Android.Graphics.Color(background));
            ApplySystemBars(background, dark);
            var scroll = new ScrollView(this) { FillViewport = true };
            scroll.AddView(page);
            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            var back = new TextView(this) { Text = "‹", TextSize = 28, Gravity = GravityFlags.Center };
            back.SetTextColor(new Android.Graphics.Color(text));
            back.Background = RoundedBackground(surface, border);
            back.Click += (s, e) => BuildHome(Preferences.GetBoolean(KeyDark, false));
            header.AddView(back, new LinearLayout.LayoutParams(Dp(40), Dp(40)));
            var title = new TextView(this) { Text = "Recent transfers", TextSize = 21 };
            title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            title.SetTextColor(new Android.Graphics.Color(text));
            var titleParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            titleParams.LeftMargin = Dp(12);
            header.AddView(title, titleParams);
            var clear = new TextView(this) { Text = "Clear", TextSize = 12, Gravity = GravityFlags.Center };
            clear.SetTextColor(new Android.Graphics.Color(accent));
            clear.Click += (s, e) => new AlertDialog.Builder(this)
                .SetTitle("Clear transfer history?")
                .SetMessage("Completed and interrupted transfer records will be removed.")
                .SetNegativeButton("Cancel", (sender, args) => { })
                .SetPositiveButton("Clear", (sender, args) => { TransferHistory.Clear(); RefreshHistoryList(); })
                .Show();
            header.AddView(clear);
            page.AddView(header);
            AddGap(page, 12);
            var hint = new TextView(this)
            {
                Text = "HTTP downloads show live progress and average speed. SMB file reads/writes are recorded on close. Tap an interrupted HTTP item to retry in your browser.",
                TextSize = 11
            };
            hint.SetTextColor(new Android.Graphics.Color(muted));
            page.AddView(hint);
            AddGap(page, 14);
            _historyList = new LinearLayout(this) { Orientation = Orientation.Vertical };
            page.AddView(_historyList, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            SetContentView(scroll);
            RefreshHistoryList();
        }

        private void RefreshHistoryList()
        {
            if (_historyList == null) return;
            _historyList.RemoveAllViews();
            var entries = TransferHistory.GetRecent(30);
            if (entries.Count == 0)
            {
                bool darkEmpty = Preferences.GetBoolean(KeyDark, false);
                var empty = new TextView(this) { Text = "No transfers yet. Download a file over HTTP or access files over SMB to see activity here.", TextSize = 12 };
                empty.SetPadding(Dp(16), Dp(18), Dp(16), Dp(18));
                empty.SetTextColor(new Android.Graphics.Color(darkEmpty ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73)));
                empty.Background = RoundedBackground(darkEmpty ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF), unchecked((int)0xFFE6EBE6));
                _historyList.AddView(empty);
                return;
            }
            bool dark = Preferences.GetBoolean(KeyDark, false);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int textColor = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int border = dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6);
            foreach (var entry in entries)
            {
                var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
                card.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
                card.Background = RoundedBackground(surface, border, 14);
                var file = new TextView(this) { Text = entry.FileName, TextSize = 13 };
                file.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                file.SetTextColor(new Android.Graphics.Color(textColor));
                card.AddView(file);
                string detail = entry.Protocol + " · " + entry.Status + " · " + FormatTransferBytes(entry.BytesTransferred);
                if (entry.Status == "In progress") detail += " / " + FormatTransferBytes(entry.TotalBytes) + " · " + entry.ProgressPercent + "%";
                if (entry.BytesPerSecond > 0) detail += " · " + FormatTransferRate(entry.BytesPerSecond);
                if (entry.DurationMs > 0) detail += " · " + (entry.DurationMs / 1000.0).ToString("0.0") + " s";
                var metadata = new TextView(this) { Text = detail, TextSize = 10 };
                metadata.SetTextColor(new Android.Graphics.Color(muted));
                card.AddView(metadata);
                if (!string.IsNullOrWhiteSpace(entry.Detail))
                {
                    var reason = new TextView(this) { Text = entry.Detail, TextSize = 10 };
                    reason.SetTextColor(new Android.Graphics.Color(muted));
                    card.AddView(reason);
                }
                bool retryable = entry.Protocol == "HTTP" && (entry.Status == "Interrupted" || entry.Status == "Failed");
                if (retryable)
                {
                    var retry = new TextView(this) { Text = "Open download again  ›", TextSize = 11 };
                    retry.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
                    retry.SetTextColor(new Android.Graphics.Color(GetAccentColor(dark)));
                    card.AddView(retry);
                    card.Click += (s, e) => RetryTransfer(entry);
                }
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                lp.BottomMargin = Dp(8);
                _historyList.AddView(card, lp);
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