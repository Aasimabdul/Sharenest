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
            int background = dark ? unchecked((int)0xFF111714) : unchecked((int)0xFFF7F9F8);
            int surface = dark ? unchecked((int)0xFF1D2621) : unchecked((int)0xFFFFFFFF);
            int text = dark ? unchecked((int)0xFFF0F3F1) : unchecked((int)0xFF18231D);
            var page = new LinearLayout(this) { Orientation = Orientation.Vertical };
            page.SetPadding(Dp(20), Dp(24), Dp(20), Dp(20));
            page.SetBackgroundColor(new Android.Graphics.Color(background));

            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            _name = new TextView(this) { Text = AppName, TextSize = 25 };
            _name.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            _name.SetTextColor(new Android.Graphics.Color(text));
            header.AddView(_name, new LinearLayout.LayoutParams(0, Dp(52), 1f));
            var settings = new TextView(this) { Text = "⚙", TextSize = 27, Gravity = GravityFlags.Center };
            settings.SetTextColor(new Android.Graphics.Color(text));
            settings.Click += (s, e) => ShowSettings();
            header.AddView(settings, new LinearLayout.LayoutParams(Dp(52), Dp(52)));
            page.AddView(header);

            _ip = new TextView(this) { TextSize = 15 };
            _ip.SetTextColor(new Android.Graphics.Color(text));
            _ip.SetPadding(0, Dp(8), 0, Dp(18));
            page.AddView(_ip);

            AddProtocolRow(page, surface, text, "SMB / Samba", SmbService.KeySmbEnabled, 0);
            AddProtocolRow(page, surface, text, "FTP", SmbService.KeyFtpEnabled, 1);
            AddProtocolRow(page, surface, text, "UPnP / DLNA", SmbService.KeyDlnaEnabled, 2);
            AddProtocolRow(page, surface, text, "HTTP", SmbService.KeyHttpEnabled, 3);

            SetContentView(page);
            RefreshUi();
        }

        private void AddProtocolRow(LinearLayout parent, int surface, int textColor, string title, string key, int index)
        {
            var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            card.SetGravity(GravityFlags.CenterVertical);
            card.SetPadding(Dp(16), Dp(8), Dp(12), Dp(8));
            card.Background = RoundedBackground(surface);
            var labels = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var heading = new TextView(this) { Text = title, TextSize = 17 };
            heading.SetTypeface(null, Android.Graphics.TypefaceStyle.Bold);
            heading.SetTextColor(new Android.Graphics.Color(textColor));
            labels.AddView(heading);
            _protocolStatus[index] = new TextView(this) { TextSize = 12 };
            _protocolStatus[index].SetTextColor(new Android.Graphics.Color(textColor));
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
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(80));
            lp.BottomMargin = Dp(12);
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
            _ip.Text = string.IsNullOrEmpty(ip) ? "IP  •  Waiting for Wi-Fi" : "IP  •  " + ip;
            bool smb = _service?.IsSmbRunning ?? false;
            bool ftp = _service?.IsFtpRunning ?? false;
            bool upnp = _service?.IsDlnaRunning ?? false;
            bool http = _service?.IsHttpRunning ?? false;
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
            var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
            body.SetPadding(Dp(20), Dp(8), Dp(20), Dp(8));
            var name = new EditText(this) { Hint = "App name", Text = AppName };
            name.SetSingleLine(true);
            body.AddView(name);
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
            var dark = new Android.Widget.Switch(this) { Text = "Dark theme", Checked = Preferences.GetBoolean(KeyDark, false) };
            body.AddView(dark);
            var dialog = new AlertDialog.Builder(this)
                .SetTitle("Settings")
                .SetView(body)
                .SetNegativeButton("Cancel", (s, e) => { })
                .SetPositiveButton("Save", (s, e) =>
                {
                    string newName = name.Text?.Trim();
                    if (!string.IsNullOrEmpty(newName))
                        Preferences.Edit().PutString(KeyName, newName).Apply();
                    if (!SmbService.TrySetCredentials(user.Text, password.Text))
                    {
                        Toast.MakeText(this, "Enter a username and password.", ToastLength.Long).Show();
                        return;
                    }
                    _service?.RefreshFtpCredentials();
                    Preferences.Edit().PutBoolean(KeyDark, dark.Checked).Apply();
                    Recreate();
                })
                .Create();
            dialog.Show();
        }

        private Android.Graphics.Drawables.Drawable RoundedBackground(int color)
        {
            var drawable = new Android.Graphics.Drawables.GradientDrawable();
            drawable.SetColor(new Android.Graphics.Color(color));
            drawable.SetCornerRadius(Dp(18));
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