using System;
using System.Net;
using System.Threading;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
[assembly: UsesPermission(Android.Manifest.Permission.AccessNetworkState)]
[assembly: UsesPermission(Android.Manifest.Permission.AccessWifiState)]
[assembly: UsesPermission(Android.Manifest.Permission.ChangeWifiMulticastState)]
[assembly: UsesPermission(Android.Manifest.Permission.ForegroundService)]
[assembly: UsesPermission(Android.Manifest.Permission.ForegroundServiceDataSync)]
[assembly: UsesPermission(Android.Manifest.Permission.PostNotifications)]
[assembly: UsesPermission(Android.Manifest.Permission.ManageExternalStorage)]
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
        private const int StorageRequestCode = 1002;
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
        private readonly Handler _handler = new Handler(Looper.MainLooper);
        private readonly RefreshTask _refresh = new RefreshTask();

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
            _statusOnColor = unchecked((int)0xFF176B4A);
            _statusOffColor = dark ? unchecked((int)0xFFB9C4BD) : unchecked((int)0xFF6E7B73);
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF5F7F4);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int green = unchecked((int)0xFF176B4A);
            int paleGreen = dark ? unchecked((int)0xFF23372D) : unchecked((int)0xFFE6F2EA);

            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            page.SetPadding(Dp(24), Dp(24), Dp(24), Dp(24));
            page.SetBackgroundColor(new Android.Graphics.Color(background));

            var scroll = new ScrollView(this) { FillViewport = true };
            scroll.AddView(page);

            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            var mark = new TextView(this) { Text = "S", TextSize = 18, Gravity = GravityFlags.Center };
            mark.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            mark.SetTextColor(new Android.Graphics.Color(Android.Graphics.Color.White));
            mark.Background = RoundedBackground(green);
            header.AddView(mark, new LinearLayout.LayoutParams(Dp(40), Dp(40)));

            var brand = new LinearLayout(this) { Orientation = Orientation.Vertical };
            brand.SetPadding(Dp(10), 0, 0, 0);
            var title = new TextView(this) { Text = AppName, TextSize = 20 };
            title.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            title.SetTextColor(new Android.Graphics.Color(text));
            brand.AddView(title);
            var tagline = new TextView(this) { Text = "Share. Stream. Access.", TextSize = 11 };
            tagline.SetTextColor(new Android.Graphics.Color(muted));
            brand.AddView(tagline);
            header.AddView(brand, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

            var settings = new TextView(this) { Text = "⚙", TextSize = 22, Gravity = GravityFlags.Center };
            settings.SetTextColor(new Android.Graphics.Color(text));
            settings.Background = RoundedBackground(surface, dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6));
            settings.Click += (s, e) => ShowSettings();
            header.AddView(settings, new LinearLayout.LayoutParams(Dp(42), Dp(42)));
            page.AddView(header);
            AddGap(page, 20);

            var active = _service != null && (_service.IsSmbRunning || _service.IsFtpRunning || _service.IsDlnaRunning || _service.IsHttpRunning);
            var badge = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            badge.SetGravity(GravityFlags.CenterVertical);
            badge.SetPadding(Dp(11), Dp(7), Dp(11), Dp(7));
            badge.Background = RoundedBackground(active ? paleGreen : surface, active ? 0 : unchecked((int)0xFFE6EBE6));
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
            page.AddView(badge);
            AddGap(page, 18);

            var address = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            address.SetGravity(GravityFlags.CenterVertical);
            address.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
            address.Background = RoundedBackground(green, green);
            var wifi = new TextView(this) { Text = "⌁", TextSize = 25, Gravity = GravityFlags.Center };
            wifi.SetTextColor(new Android.Graphics.Color(Android.Graphics.Color.White));
            wifi.Background = RoundedBackground(unchecked((int)0xFF2A7A59));
            address.AddView(wifi, new LinearLayout.LayoutParams(Dp(42), Dp(42)));
            var ipLabels = new LinearLayout(this) { Orientation = Orientation.Vertical };
            ipLabels.SetPadding(Dp(12), 0, 0, 0);
            var ipCaption = new TextView(this) { Text = "YOUR LOCAL ADDRESS", TextSize = 10 };
            ipCaption.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            ipCaption.SetTextColor(new Android.Graphics.Color(unchecked((int)0xFFB8D9C6)));
            ipLabels.AddView(ipCaption);
            _ip = new TextView(this) { Text = "Waiting for Wi-Fi", TextSize = 18 };
            _ip.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            _ip.SetTextColor(new Android.Graphics.Color(Android.Graphics.Color.White));
            ipLabels.AddView(_ip);
            address.AddView(ipLabels, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var copy = new TextView(this) { Text = "▢", TextSize = 20, Gravity = GravityFlags.Center };
            copy.SetTextColor(new Android.Graphics.Color(Android.Graphics.Color.White));
            copy.Click += (s, e) =>
            {
                var value = _service?.LanIpv4;
                if (!string.IsNullOrEmpty(value))
                {
                    var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                    clipboard?.SetPrimaryClip(ClipData.NewPlainText("ShareNest IP", value));
                    Toast.MakeText(this, "IP address copied.", ToastLength.Short).Show();
                }
            };
            address.AddView(copy, new LinearLayout.LayoutParams(Dp(28), Dp(42)));
            page.AddView(address);
            AddGap(page, 20);

            var sectionTitle = new TextView(this) { Text = "Sharing services", TextSize = 16 };
            sectionTitle.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            sectionTitle.SetTextColor(new Android.Graphics.Color(text));
            page.AddView(sectionTitle);
            var sectionHint = new TextView(this) { Text = "Choose what’s available on your network", TextSize = 11 };
            sectionHint.SetTextColor(new Android.Graphics.Color(muted));
            page.AddView(sectionHint);
            AddGap(page, 12);

            AddProtocolRow(page, surface, text, muted, "SMB / Samba", SmbService.KeySmbEnabled, "S", 0);
            AddProtocolRow(page, surface, text, muted, "FTP", SmbService.KeyFtpEnabled, "F", 1);
            AddProtocolRow(page, surface, text, muted, "UPnP / DLNA", SmbService.KeyDlnaEnabled, "U", 2);
            AddProtocolRow(page, surface, text, muted, "HTTP", SmbService.KeyHttpEnabled, "H", 3);

            SetContentView(scroll);
            RefreshUi();
        }

        private void AddProtocolRow(LinearLayout parent, int surface, int textColor, int mutedColor, string title, string key, string iconText, int index)
        {
            var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            card.SetGravity(GravityFlags.CenterVertical);
            card.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));
            card.Background = RoundedBackground(surface, unchecked((int)0xFFE6EBE6));

            var icon = new TextView(this) { Text = iconText, TextSize = 16, Gravity = GravityFlags.Center };
            icon.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            icon.SetTextColor(new Android.Graphics.Color(unchecked((int)0xFF176B4A)));
            icon.Background = RoundedBackground(unchecked((int)0xFFF0F5F1));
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

            var toggle = new Android.Widget.Switch(this) { Checked = Preferences.GetBoolean(key, false) };
            toggle.CheckedChange += (s, e) => OnProtocolChanged(key, e.IsChecked);
            switch (index)
            {
                case 0: _smb = toggle; break;
                case 1: _ftp = toggle; break;
                case 2: _upnp = toggle; break;
                default: _http = toggle; break;
            }
            card.AddView(toggle);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(72));
            lp.BottomMargin = Dp(10);
            parent.AddView(card, lp);
        }

        private void OnProtocolChanged(string key, bool enabled)
        {
            Preferences.Edit().PutBoolean(key, enabled).Apply();
            if (enabled)
            {
                if (!HasStorageAccess())
                {
                    _pendingProtocolKey = key;
                    RequestStorageAccessIfNeeded();
                    return;
                }
                var intent = new Intent(this, typeof(SmbService));
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
                else StartService(intent);
            }
            if (_service != null) ApplyProtocol(_service, key, enabled);
            RefreshUi();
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
            if (_name == null) return;
            if (Looper.MyLooper() != Looper.MainLooper)
            {
                RunOnUiThread(RefreshUi);
                return;
            }
            string appName = AppName;
            if (_name.Text != appName) _name.Text = appName;
            string ip = _service?.LanIpv4;
            _ip.Text = string.IsNullOrEmpty(ip) ? "Waiting for Wi-Fi" : ip;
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
            UpdateProtocolStatus(2, upnp, ip, "DLNA on local network");
            UpdateProtocolStatus(3, http, ip, "http://" + ip + ":" + HttpFileServer.Port);
        }

        private void UpdateProtocolStatus(int index, bool running, string ip, string address)
        {
            if (_protocolStatus[index] == null) return;
            _protocolStatus[index].Text = running
                ? (index == 2 ? address : (string.IsNullOrEmpty(ip) ? "Running · waiting for IP" : address))
                : "Off";
            _protocolStatus[index].SetTextColor(new Android.Graphics.Color(running ? _statusOnColor : _statusOffColor));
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
            _name = null;
            _ip = null;
            _protocolStatus = new TextView[4];
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF5F7F4);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF17231D);
            int muted = dark ? unchecked((int)0xFFABB7AF) : unchecked((int)0xFF6E7B73);
            int green = unchecked((int)0xFF176B4A);
            int pale = dark ? unchecked((int)0xFF23372D) : unchecked((int)0xFFE6F2EA);
            int border = dark ? unchecked((int)0xFF303B34) : unchecked((int)0xFFE6EBE6);

            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            page.SetPadding(Dp(24), Dp(24), Dp(24), Dp(24));
            page.SetBackgroundColor(new Android.Graphics.Color(background));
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
            page.AddView(appearance);
            AddGap(page, 20);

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

            var note = new TextView(this) { Text = "Credentials are stored on this device.", TextSize = 11, Gravity = GravityFlags.CenterVertical };
            note.SetPadding(Dp(12), 0, Dp(12), 0);
            note.SetTextColor(new Android.Graphics.Color(green));
            note.Background = RoundedBackground(pale, pale);
            page.AddView(note, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48)));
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
            body.AddView(password);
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
                    _service?.RefreshFtpCredentials();
                    BuildSettings(Preferences.GetBoolean(KeyDark, false));
                })
                .Show();
        }

        private void SetTheme(bool dark)
        {
            Preferences.Edit().PutBoolean(KeyDark, dark).Apply();
            Recreate();
        }

        private void AddGap(LinearLayout parent, int height)
        {
            parent.AddView(new View(this), new LinearLayout.LayoutParams(1, Dp(height)));
        }

        private int _statusOnColor;
        private int _statusOffColor;

        private Android.Graphics.Drawables.Drawable RoundedBackground(int color, int strokeColor = 0)
        {
            var drawable = new Android.Graphics.Drawables.GradientDrawable();
            drawable.SetColor(new Android.Graphics.Color(color));
            drawable.SetCornerRadius(Dp(18));
            if (strokeColor != 0) drawable.SetStroke(Dp(1), new Android.Graphics.Color(strokeColor));
            return drawable;
        }

        private int Dp(int value) => (int)(value * Resources.DisplayMetrics.Density + 0.5f);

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
            catch { }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            base.OnActivityResult(requestCode, resultCode, data);
            if (requestCode != StorageRequestCode || string.IsNullOrEmpty(_pendingProtocolKey)) return;
            if (HasStorageAccess())
            {
                var intent = new Intent(this, typeof(SmbService));
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O) StartForegroundService(intent);
                else StartService(intent);
            }
            else
            {
                Preferences.Edit().PutBoolean(_pendingProtocolKey, false).Apply();
                ToggleForKey(_pendingProtocolKey).Checked = false;
                Toast.MakeText(this, "Storage access is needed to share files.", ToastLength.Long).Show();
            }
            _pendingProtocolKey = null;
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