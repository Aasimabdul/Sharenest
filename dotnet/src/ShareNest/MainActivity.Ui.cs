using System;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace ShareNest
{
    // Visual layer of the main activity: palette, small view factories and the three screens
    // (home, settings, recent transfers). Behaviour (services, permissions, pickers) lives in
    // MainActivity.cs and is untouched by this file.
    public partial class MainActivity
    {
        private sealed class Palette
        {
            public bool Dark;
            public int Bg, Surface, Raised, Line, Text, Muted, Accent, AccentSoft, OnAccent, Warm, Danger, DangerSoft;
        }

        // Applies system-bar insets as padding. Targeting API 35+ makes Android draw the app
        // edge-to-edge, so without this the header sits under the status bar and the last card
        // sits under the gesture/navigation bar.
        private sealed class InsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
        {
            private readonly View _target;
            public InsetsListener(View target) { _target = target; }

            public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
            {
#pragma warning disable CS0618, CA1422
                _target.SetPadding(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop,
                    insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom);
#pragma warning restore CS0618, CA1422
                return insets;
            }
        }

        private Palette _pal;
        private View _statusDot;

        private static int Rgb(uint argb) { return unchecked((int)argb); }

        private Palette PaletteFor(bool dark)
        {
            var p = new Palette { Dark = dark };
            if (dark)
            {
                p.Bg = Rgb(0xFF0B111C); p.Surface = Rgb(0xFF121A28); p.Raised = Rgb(0xFF182234);
                p.Line = Rgb(0xFF25324A); p.Text = Rgb(0xFFE8EEF8); p.Muted = Rgb(0xFF93A1B8);
                p.Warm = Rgb(0xFFFFB547); p.Danger = Rgb(0xFFFF8A7A); p.DangerSoft = Rgb(0xFF3A1F24);
            }
            else
            {
                p.Bg = Rgb(0xFFF3F0E8); p.Surface = Rgb(0xFFFBFAF6); p.Raised = Rgb(0xFFFFFFFF);
                p.Line = Rgb(0xFFDAD5C8); p.Text = Rgb(0xFF111A2A); p.Muted = Rgb(0xFF596579);
                p.Warm = Rgb(0xFF8A5200); p.Danger = Rgb(0xFFB3402E); p.DangerSoft = Rgb(0xFFFBE9E3);
            }
            string accent = Preferences.GetString(KeyAccent, "cyan");
            if (string.Equals(accent, "amber", StringComparison.OrdinalIgnoreCase))
            {
                p.Accent = dark ? Rgb(0xFFFFB547) : Rgb(0xFF8A5200);
                p.AccentSoft = dark ? Rgb(0xFF3A2B10) : Rgb(0xFFF5E8D0);
                p.OnAccent = dark ? Rgb(0xFF2A1A00) : Rgb(0xFFFFFFFF);
            }
            else if (string.Equals(accent, "green", StringComparison.OrdinalIgnoreCase))
            {
                p.Accent = dark ? Rgb(0xFF78CDA2) : Rgb(0xFF176B4A);
                p.AccentSoft = dark ? Rgb(0xFF163227) : Rgb(0xFFDCEBE2);
                p.OnAccent = dark ? Rgb(0xFF082016) : Rgb(0xFFFFFFFF);
            }
            else
            {
                p.Accent = dark ? Rgb(0xFF4FD8F0) : Rgb(0xFF076D88);
                p.AccentSoft = dark ? Rgb(0xFF10303A) : Rgb(0xFFDDEDF0);
                p.OnAccent = dark ? Rgb(0xFF06222B) : Rgb(0xFFFFFFFF);
            }
            return p;
        }

        private int GetAccentColor(bool dark) { return PaletteFor(dark).Accent; }

        // ---- small view factories -------------------------------------------------------

        private static Android.Graphics.Color Col(int argb) { return new Android.Graphics.Color(argb); }

        private static Android.Content.Res.ColorStateList Tint(int color)
        {
            return new Android.Content.Res.ColorStateList(new int[][] { new int[0] }, new int[] { color });
        }

        private static int WithAlpha(int color, int alpha)
        {
            return unchecked((int)(((uint)color & 0x00FFFFFFu) | ((uint)alpha << 24)));
        }

        private LinearLayout Row()
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            return row;
        }

        private LinearLayout Column()
        {
            return new LinearLayout(this) { Orientation = Orientation.Vertical };
        }

        private TextView Label(string text, float size, int color, bool bold = false, bool mono = false)
        {
            var view = new TextView(this) { Text = text, TextSize = size };
            view.SetTextColor(Col(color));
            if (mono) view.Typeface = Android.Graphics.Typeface.Create(Android.Graphics.Typeface.Monospace, bold ? Android.Graphics.TypefaceStyle.Bold : Android.Graphics.TypefaceStyle.Normal);
            else view.Typeface = Android.Graphics.Typeface.Create(bold ? "sans-serif-medium" : "sans-serif", Android.Graphics.TypefaceStyle.Normal);
            return view;
        }

        // Small upper-case caption in the monospace face used for technical values.
        private TextView Caption(string text, Palette p)
        {
            var view = Label(text, 11, p.Muted, bold: true, mono: true);
            view.LetterSpacing = 0.08f;
            return view;
        }

        private ImageView Glyph(int resource, int color)
        {
            var image = new ImageView(this);
            image.SetImageResource(resource);
            image.ImageTintList = Tint(color);
            image.ImportantForAccessibility = ImportantForAccessibility.No;
            return image;
        }

        private void Pressable(View view, Android.Graphics.Drawables.Drawable content, Palette p)
        {
            view.Background = new Android.Graphics.Drawables.RippleDrawable(Tint(WithAlpha(p.Accent, 0x33)), content, null);
            view.Clickable = true;
            view.Focusable = true;
        }

        private ImageView IconButton(Palette p, int resource, string description, Action onClick)
        {
            var button = new ImageView(this);
            button.SetImageResource(resource);
            button.ImageTintList = Tint(p.Text);
            button.SetScaleType(ImageView.ScaleType.Center);
            button.ContentDescription = description;
            Pressable(button, RoundedBackground(p.Surface, p.Line, 12), p);
            button.Click += (s, e) => onClick();
            return button;
        }

        private LinearLayout Panel(Palette p, int fill, int radiusDp = 16)
        {
            var panel = Column();
            panel.Background = RoundedBackground(fill, p.Line, radiusDp);
            return panel;
        }

        private void Hairline(LinearLayout parent, Palette p, int startDp = 0)
        {
            var line = new View(this);
            line.SetBackgroundColor(Col(p.Line));
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 1);
            lp.LeftMargin = Dp(startDp);
            parent.AddView(line, lp);
        }

        private View Segmented(Palette p, string[] labels, int selected, Action<int> onSelect)
        {
            var wrap = Row();
            wrap.SetPadding(Dp(3), Dp(3), Dp(3), Dp(3));
            wrap.Background = RoundedBackground(p.Bg, p.Line, 12);
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                bool on = i == selected;
                var option = Label(labels[i], 13, on ? p.OnAccent : p.Muted, bold: on);
                option.Gravity = GravityFlags.Center;
                option.SetMinimumHeight(Dp(40));
                option.SetPadding(Dp(8), 0, Dp(8), 0);
                if (on) option.Background = RoundedBackground(p.Accent, 0, 9);
                option.Click += (s, e) => onSelect(index);
                wrap.AddView(option, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            }
            return wrap;
        }

        private void StyleSwitch(Android.Widget.Switch toggle, Palette p)
        {
            int[][] states = new int[][] { new int[] { Android.Resource.Attribute.StateChecked }, new int[0] };
            toggle.ThumbTintList = new Android.Content.Res.ColorStateList(states, new int[] { p.OnAccent, p.Muted });
            toggle.TrackTintList = new Android.Content.Res.ColorStateList(states, new int[] { p.Accent, p.Line });
        }

        // Creates the scroll container for a screen: background, width cap for tablets and
        // landscape, and system-bar inset handling.
        private LinearLayout NewPage(Palette p, out ScrollView scroll)
        {
            ApplySystemBars(p.Bg, p.Dark);
            scroll = new ScrollView(this) { FillViewport = true };
            scroll.SetBackgroundColor(Col(p.Bg));
            scroll.SetOnApplyWindowInsetsListener(new InsetsListener(scroll));

            var page = Column();
            int screenWidth = Resources.Configuration.ScreenWidthDp;
            int side = screenWidth < 380 ? 16 : 22;
            page.SetPadding(Dp(side), Dp(14), Dp(side), Dp(28));
            int width = screenWidth > 560 ? Dp(560) : ViewGroup.LayoutParams.MatchParent;
            var lp = new FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.WrapContent) { Gravity = GravityFlags.CenterHorizontal };
            scroll.AddView(page, lp);
            return page;
        }

        private void ResetScreenState()
        {
            _showingHistory = false;
            _showingSettings = false;
            _historyList = null;
            _dashboardSummary = null;
            _connectionsSummary = null;
            _overallStatus = null;
            _statusDot = null;
            _name = null;
            _ip = null;
            _protocolStatus = new TextView[4];
        }

        private LinearLayout ScreenHeader(Palette p, string title, Action back, out TextView titleView)
        {
            var header = Row();
            header.AddView(IconButton(p, Resource.Drawable.ic_back, "Back", back), new LinearLayout.LayoutParams(Dp(44), Dp(44)));
            titleView = Label(title, 21, p.Text, bold: true);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            lp.LeftMargin = Dp(12);
            header.AddView(titleView, lp);
            return header;
        }

        // ---- home -------------------------------------------------------------------------

        private void BuildHome(bool dark)
        {
            ResetScreenState();
            var p = _pal = PaletteFor(dark);
            _statusOnColor = p.Accent;
            _statusOffColor = p.Muted;
            var page = NewPage(p, out ScrollView scroll);

            // Header: logo tile, wordmark, settings.
            var header = Row();
            var logo = new ImageView(this);
            logo.SetImageResource(Resource.Drawable.ic_logo);
            logo.ContentDescription = "ShareNest logo";
            header.AddView(logo, new LinearLayout.LayoutParams(Dp(44), Dp(44)));
            var brand = Column();
            _name = Label(AppName, 22, p.Text, bold: true);
            _name.SetSingleLine(true);
            _name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            brand.AddView(_name);
            var tagline = Label("Share. Stream. Access.", 12, p.Muted, mono: true);
            brand.AddView(tagline);
            var brandParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            brandParams.LeftMargin = Dp(12);
            header.AddView(brand, brandParams);
            header.AddView(IconButton(p, Resource.Drawable.ic_settings, "Settings", ShowSettings), new LinearLayout.LayoutParams(Dp(44), Dp(44)));
            page.AddView(header);
            AddGap(page, 18);

            // Address plate: live state, copy action and the local address in monospace.
            var plate = Panel(p, p.Raised, 18);
            plate.SetPadding(Dp(16), Dp(14), Dp(10), Dp(18));
            var plateTop = Row();
            var chip = Row();
            chip.SetPadding(Dp(10), Dp(6), Dp(12), Dp(6));
            chip.Background = RoundedBackground(p.Bg, p.Line, 20);
            _statusDot = new View(this);
            var dotShape = new Android.Graphics.Drawables.GradientDrawable();
            dotShape.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
            dotShape.SetColor(Col(p.Muted));
            _statusDot.Background = dotShape;
            chip.AddView(_statusDot, new LinearLayout.LayoutParams(Dp(8), Dp(8)));
            _overallStatus = Label("ALL SERVICES OFF", 11, p.Muted, bold: true, mono: true);
            _overallStatus.LetterSpacing = 0.06f;
            var statusParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            statusParams.LeftMargin = Dp(8);
            chip.AddView(_overallStatus, statusParams);
            plateTop.AddView(chip, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var copy = IconButton(p, Resource.Drawable.ic_copy, "Copy local address", () =>
            {
                var value = _service?.LanIpv4;
                if (!string.IsNullOrEmpty(value))
                {
                    var clipboard = (Android.Content.ClipboardManager)GetSystemService(ClipboardService);
                    if (clipboard != null) clipboard.PrimaryClip = ClipData.NewPlainText("ShareNest IP", value);
                    Toast.MakeText(this, "IP address copied.", ToastLength.Short).Show();
                }
            });
            var copyParams = new LinearLayout.LayoutParams(Dp(44), Dp(44));
            copyParams.LeftMargin = Dp(10);
            plateTop.AddView(copy, copyParams);
            plate.AddView(plateTop);
            AddGap(plate, 16);
            var plateInset = Column();
            plateInset.SetPadding(0, 0, Dp(6), 0);
            plateInset.AddView(Caption("LOCAL ADDRESS", p));
            AddGap(plateInset, 4);
            _ip = Label("Waiting for local network", 15, p.Muted, bold: true, mono: true);
            plateInset.AddView(_ip);
            plate.AddView(plateInset);
            page.AddView(plate, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 24);

            // Services: one panel, one block per protocol (switch + its own folder).
            page.AddView(Label("Sharing services", 17, p.Text, bold: true));
            AddGap(page, 2);
            page.AddView(Label("Choose what is available on your network", 12, p.Muted));
            AddGap(page, 12);
            var services = Panel(p, p.Surface);
            AddServiceBlock(services, p, "SMB / Samba", SmbService.KeySmbEnabled, SmbService.KeyShareRoot, Resource.Drawable.ic_smb, 0);
            Hairline(services, p, 14);
            AddServiceBlock(services, p, "FTP", SmbService.KeyFtpEnabled, SmbService.KeyFtpShareRoot, Resource.Drawable.ic_ftp, 1);
            Hairline(services, p, 14);
            AddServiceBlock(services, p, "UPnP / DLNA", SmbService.KeyDlnaEnabled, SmbService.KeyDlnaShareRoot, Resource.Drawable.ic_dlna, 2);
            Hairline(services, p, 14);
            AddServiceBlock(services, p, "HTTP", SmbService.KeyHttpEnabled, SmbService.KeyHttpShareRoot, Resource.Drawable.ic_http, 3);
            page.AddView(services, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 14);

            // Connection help row.
            var help = Row();
            help.SetMinimumHeight(Dp(64));
            help.SetPadding(Dp(14), Dp(10), Dp(10), Dp(10));
            Pressable(help, RoundedBackground(p.AccentSoft, p.Line, 16), p);
            help.ContentDescription = "Connection help. Tap for setup instructions.";
            help.Click += (s, e) => ShowConnectionGuide();
            help.AddView(Glyph(Resource.Drawable.ic_info, p.Accent), new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            var helpCopy = Column();
            helpCopy.AddView(Label("Connect on the same Wi-Fi", 14, p.Text, bold: true));
            helpCopy.AddView(Label("Use the address above on another device.", 12, p.Muted));
            var helpParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            helpParams.LeftMargin = Dp(12);
            help.AddView(helpCopy, helpParams);
            help.AddView(Glyph(Resource.Drawable.ic_chevron, p.Muted), new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            page.AddView(help, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 14);

            // Android owns hotspot activation; this shortcut respects system tethering controls.
            var hotspot = Row();
            hotspot.SetMinimumHeight(Dp(64));
            hotspot.SetPadding(Dp(14), Dp(10), Dp(10), Dp(10));
            Pressable(hotspot, RoundedBackground(p.Surface, p.Line, 16), p);
            hotspot.ContentDescription = "Open Android hotspot settings for ShareNest local sharing";
            hotspot.Click += (s, e) => OpenHotspotSettings();
            hotspot.AddView(Glyph(Resource.Drawable.ic_link, p.Accent), new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            var hotspotCopy = Column();
            hotspotCopy.AddView(Label("ShareNest hotspot", 14, p.Text, bold: true));
            hotspotCopy.AddView(Label("Connect a PC directly using Android hotspot", 12, p.Muted));
            var hotspotParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            hotspotParams.LeftMargin = Dp(12);
            hotspot.AddView(hotspotCopy, hotspotParams);
            hotspot.AddView(Glyph(Resource.Drawable.ic_chevron, p.Muted), new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            page.AddView(hotspot, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 14);

            // Live overview.
            var overview = Panel(p, p.Surface);
            overview.SetPadding(Dp(16), Dp(14), Dp(16), Dp(16));
            var overviewHead = Row();
            overviewHead.AddView(Label("Live overview", 15, p.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var activity = Row();
            activity.SetMinimumHeight(Dp(44));
            activity.SetGravity(GravityFlags.CenterVertical | GravityFlags.Right);
            activity.ContentDescription = "Open recent transfer activity";
            activity.AddView(Label("Recent activity", 13, p.Accent, bold: true));
            activity.AddView(Glyph(Resource.Drawable.ic_chevron, p.Accent), new LinearLayout.LayoutParams(Dp(20), Dp(20)));
            activity.Click += (s, e) => ShowTransferHistory(Preferences.GetBoolean(KeyDark, false));
            overviewHead.AddView(activity);
            overview.AddView(overviewHead);
            _dashboardSummary = Label("Checking services…", 16, p.Text, bold: true);
            overview.AddView(_dashboardSummary);
            AddGap(overview, 2);
            _connectionsSummary = Label("Checking connected devices…", 12, p.Muted);
            overview.AddView(_connectionsSummary);
            AddGap(overview, 14);
            var actions = Row();
            AddActionTile(actions, p, Resource.Drawable.ic_link, "Addresses", "Copy active sharing addresses", CopyShareAddresses, true);
            AddActionTile(actions, p, Resource.Drawable.ic_qr, "QR code", "Show connection QR code", ShowConnectionQr, true);
            AddActionTile(actions, p, Resource.Drawable.ic_pulse, "Diagnostics", "View service diagnostics", ShowDiagnostics, false);
            overview.AddView(actions);
            page.AddView(overview, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            SetContentView(scroll);
            RefreshUi();
        }

        private void AddActionTile(LinearLayout parent, Palette p, int icon, string label, string description, Action onClick, bool gapAfter)
        {
            var tile = Column();
            tile.SetGravity(GravityFlags.Center);
            tile.SetMinimumHeight(Dp(68));
            tile.SetPadding(Dp(4), Dp(10), Dp(4), Dp(10));
            Pressable(tile, RoundedBackground(p.Raised, p.Line, 14), p);
            tile.ContentDescription = description;
            tile.Click += (s, e) => onClick();
            var glyph = Glyph(icon, p.Accent);
            tile.AddView(glyph, new LinearLayout.LayoutParams(Dp(24), Dp(24)) { Gravity = GravityFlags.CenterHorizontal });
            var text = Label(label, 12, p.Text, bold: true);
            text.Gravity = GravityFlags.Center;
            text.SetSingleLine(true);
            text.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            var textParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            textParams.TopMargin = Dp(6);
            tile.AddView(text, textParams);
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            if (gapAfter) lp.RightMargin = Dp(8);
            parent.AddView(tile, lp);
        }

        private void AddServiceBlock(LinearLayout parent, Palette p, string title, string key, string folderKey, int icon, int index)
        {
            var block = Column();
            block.SetPadding(Dp(14), Dp(14), Dp(14), Dp(2));

            var top = Row();
            var tile = new FrameLayout(this);
            tile.Background = RoundedBackground(p.Raised, p.Line, 12);
            var glyph = Glyph(icon, p.Accent);
            tile.AddView(glyph, new FrameLayout.LayoutParams(Dp(24), Dp(24), GravityFlags.Center));
            top.AddView(tile, new LinearLayout.LayoutParams(Dp(44), Dp(44)));

            var labels = Column();
            var heading = Label(title, 16, p.Text, bold: true);
            heading.SetSingleLine(true);
            labels.AddView(heading);
            var status = Label("Off", 12, p.Muted, mono: true);
            status.SetSingleLine(true);
            status.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            _protocolStatus[index] = status;
            labels.AddView(status);
            var labelParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            labelParams.LeftMargin = Dp(12);
            labelParams.RightMargin = Dp(8);
            top.AddView(labels, labelParams);

            var toggle = new Android.Widget.Switch(this) { Checked = Preferences.GetBoolean(key, false), ContentDescription = "Enable or disable " + title };
            StyleSwitch(toggle, p);
            toggle.CheckedChange += (s, e) => { if (!_suppressToggleEvents) OnProtocolChanged(key, e.IsChecked); };
            switch (index)
            {
                case 0: _smb = toggle; break;
                case 1: _ftp = toggle; break;
                case 2: _upnp = toggle; break;
                default: _http = toggle; break;
            }
            top.AddView(toggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            block.AddView(top);

            // Folder line, aligned with the text column above (44dp tile + 12dp gap).
            var folder = Row();
            folder.SetMinimumHeight(Dp(44));
            folder.ContentDescription = "Choose " + title + " shared folder";
            folder.AddView(Glyph(Resource.Drawable.ic_folder, p.Muted), new LinearLayout.LayoutParams(Dp(16), Dp(16)));
            var path = Label(GetFolderDisplayName(GetProtocolFolder(folderKey)), 12, p.Muted, mono: true);
            path.SetSingleLine(true);
            path.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
            var pathParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            pathParams.LeftMargin = Dp(8);
            folder.AddView(path, pathParams);
            folder.AddView(Label("Change", 13, p.Accent, bold: true));
            folder.Click += (s, e) => OpenFolderPicker(folderKey);
            var folderParams = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
            folderParams.LeftMargin = Dp(56);
            block.AddView(folder, folderParams);
            parent.AddView(block, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        // ---- settings ---------------------------------------------------------------------

        private void BuildSettings(bool dark)
        {
            ResetScreenState();
            _showingSettings = true;
            var p = _pal = PaletteFor(dark);
            var page = NewPage(p, out ScrollView scroll);

            page.AddView(ScreenHeader(p, "Settings", () => BuildHome(Preferences.GetBoolean(KeyDark, false)), out TextView _));
            AddGap(page, 6);
            var intro = Label("Make ShareNest yours", 13, p.Muted);
            intro.SetPadding(Dp(56), 0, 0, 0);
            page.AddView(intro);
            AddGap(page, 18);

            // Appearance.
            page.AddView(Caption("APPEARANCE", p));
            AddGap(page, 8);
            var appearance = Panel(p, p.Surface);
            appearance.SetPadding(Dp(16), Dp(4), Dp(16), Dp(16));

            var nameRow = Row();
            nameRow.SetMinimumHeight(Dp(56));
            var nameStack = Column();
            nameStack.AddView(Label("App name", 15, p.Text, bold: true));
            nameStack.AddView(Label(AppName, 12, p.Muted, mono: true));
            nameRow.AddView(nameStack, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            nameRow.AddView(Glyph(Resource.Drawable.ic_edit, p.Accent), new LinearLayout.LayoutParams(Dp(22), Dp(22)));
            nameRow.ContentDescription = "Edit app name";
            nameRow.Click += (s, e) => ShowAppNameEditor(dark);
            appearance.AddView(nameRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            Hairline(appearance, p);
            AddGap(appearance, 14);

            appearance.AddView(Label("Theme", 15, p.Text, bold: true));
            AddGap(appearance, 8);
            appearance.AddView(Segmented(p, new[] { "Light", "Dark" }, dark ? 1 : 0, index => SetTheme(index == 1)));
            AddGap(appearance, 16);

            appearance.AddView(Label("Accent", 15, p.Text, bold: true));
            AddGap(appearance, 8);
            string selectedAccent = Preferences.GetString(KeyAccent, "cyan");
            string[] accentValues = { "cyan", "amber", "green" };
            int accentIndex = Math.Max(0, Array.FindIndex(accentValues, v => string.Equals(v, selectedAccent, StringComparison.OrdinalIgnoreCase)));
            appearance.AddView(Segmented(p, new[] { "Cyan", "Amber", "Green" }, accentIndex, index =>
            {
                Preferences.Edit().PutString(KeyAccent, accentValues[index]).Apply();
                BuildSettings(Preferences.GetBoolean(KeyDark, dark));
            }));
            page.AddView(appearance, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 22);

            // Default folder.
            page.AddView(Caption("DEFAULT FOLDER", p));
            AddGap(page, 8);
            var folderCard = Row();
            folderCard.SetMinimumHeight(Dp(64));
            folderCard.SetPadding(Dp(16), Dp(12), Dp(12), Dp(12));
            Pressable(folderCard, RoundedBackground(p.Surface, p.Line, 16), p);
            folderCard.ContentDescription = "Choose the default SMB folder";
            folderCard.AddView(Glyph(Resource.Drawable.ic_folder, p.Accent), new LinearLayout.LayoutParams(Dp(24), Dp(24)));
            var folderText = Column();
            folderText.AddView(Label("SMB folder", 15, p.Text, bold: true));
            var folderValue = Label(GetFolderDisplayName(SmbService.ShareRoot), 12, p.Muted, mono: true);
            folderValue.SetSingleLine(true);
            folderValue.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
            folderText.AddView(folderValue);
            var folderTextParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            folderTextParams.LeftMargin = Dp(12);
            folderCard.AddView(folderText, folderTextParams);
            folderCard.AddView(Label("Choose", 13, p.Accent, bold: true));
            folderCard.Click += (s, e) => OpenFolderPicker();
            page.AddView(folderCard, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 6);
            page.AddView(Label("FTP, HTTP and DLNA use their own folders, chosen on the home screen.", 12, p.Muted));
            AddGap(page, 22);

            // Credentials (one shared login for SMB and FTP).
            page.AddView(Caption("SMB AND FTP LOGIN", p));
            AddGap(page, 8);
            var credentials = Panel(p, p.Surface);
            credentials.SetPadding(Dp(16), Dp(4), Dp(8), Dp(4));
            credentials.ContentDescription = "Edit SMB and FTP credentials";
            Pressable(credentials, RoundedBackground(p.Surface, p.Line, 16), p);
            AddCredentialRow(credentials, p, "Username", SmbService.ConfiguredUsername);
            Hairline(credentials, p);
            AddCredentialRow(credentials, p, "Password", "••••••••");
            credentials.Click += (s, e) => ShowCredentialsEditor();
            page.AddView(credentials, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddGap(page, 14);

            if (SmbService.ConfiguredPassword == SmbService.DefaultPassword)
            {
                var warning = Row();
                warning.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
                warning.Background = RoundedBackground(p.DangerSoft, p.Danger, 14);
                warning.AddView(Glyph(Resource.Drawable.ic_shield, p.Danger), new LinearLayout.LayoutParams(Dp(22), Dp(22)));
                var warningText = Label("The default password is widely known. Change it before enabling SMB or FTP.", 13, p.Danger);
                var warningParams = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                warningParams.LeftMargin = Dp(12);
                warning.AddView(warningText, warningParams);
                page.AddView(warning, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                AddGap(page, 14);
            }

            var note = Label("Credentials stay private to this app. Share only on a trusted Wi-Fi network. HTTP is read-only but not password-protected.", 12, p.Muted);
            note.SetLineSpacing(0f, 1.15f);
            page.AddView(note);

            SetContentView(scroll);
        }

        private void AddCredentialRow(LinearLayout parent, Palette p, string label, string value)
        {
            var row = Row();
            row.SetMinimumHeight(Dp(52));
            row.AddView(Label(label, 14, p.Text), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var valueView = Label(value, 13, p.Muted, mono: true);
            valueView.SetSingleLine(true);
            valueView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            valueView.SetMaxWidth(Dp(180));
            row.AddView(valueView);
            var edit = Glyph(Resource.Drawable.ic_edit, p.Muted);
            var editParams = new LinearLayout.LayoutParams(Dp(20), Dp(20));
            editParams.LeftMargin = Dp(10);
            row.AddView(edit, editParams);
            parent.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        // ---- recent transfers -------------------------------------------------------------

        private void ShowTransferHistory(bool dark)
        {
            ResetScreenState();
            _showingHistory = true;
            var p = _pal = PaletteFor(dark);
            var page = NewPage(p, out ScrollView scroll);

            var header = ScreenHeader(p, "Recent transfers", () => BuildHome(Preferences.GetBoolean(KeyDark, false)), out TextView titleView);
            titleView.SetSingleLine(true);
            titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            var clear = Label("Clear", 14, p.Accent, bold: true);
            clear.Gravity = GravityFlags.Center;
            clear.SetMinimumHeight(Dp(44));
            clear.SetPadding(Dp(12), 0, Dp(4), 0);
            clear.Click += (s, e) => new AlertDialog.Builder(this)
                .SetTitle("Clear transfer history?")
                .SetMessage("Completed and interrupted transfer records will be removed.")
                .SetNegativeButton("Cancel", (sender, args) => { })
                .SetPositiveButton("Clear", (sender, args) => { TransferHistory.Clear(); RefreshHistoryList(); })
                .Show();
            header.AddView(clear);
            page.AddView(header);
            AddGap(page, 12);
            var hint = Label("HTTP downloads show live progress and average speed. SMB file reads and writes are recorded on close. Tap an interrupted HTTP item to retry in your browser.", 12, p.Muted);
            hint.SetLineSpacing(0f, 1.15f);
            page.AddView(hint);
            AddGap(page, 16);
            _historyList = Column();
            page.AddView(_historyList, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            SetContentView(scroll);
            RefreshHistoryList();
        }

        private void RefreshHistoryList()
        {
            if (_historyList == null) return;
            var p = _pal ?? PaletteFor(Preferences.GetBoolean(KeyDark, false));
            _historyList.RemoveAllViews();
            var entries = TransferHistory.GetRecent(30);
            if (entries.Count == 0)
            {
                var empty = Column();
                empty.SetGravity(GravityFlags.CenterHorizontal);
                empty.SetPadding(Dp(20), Dp(28), Dp(20), Dp(28));
                empty.Background = RoundedBackground(p.Surface, p.Line, 16);
                empty.AddView(Glyph(Resource.Drawable.ic_clock, p.Muted), new LinearLayout.LayoutParams(Dp(32), Dp(32)) { Gravity = GravityFlags.CenterHorizontal });
                AddGap(empty, 10);
                var message = Label("No transfers yet. Download a file over HTTP or open files over SMB to see activity here.", 13, p.Muted);
                message.Gravity = GravityFlags.Center;
                empty.AddView(message);
                _historyList.AddView(empty, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                return;
            }
            foreach (var entry in entries)
            {
                var card = Column();
                card.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
                card.Background = RoundedBackground(p.Surface, p.Line, 14);
                var file = Label(entry.FileName, 14, p.Text, bold: true);
                file.SetMaxLines(2);
                file.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
                card.AddView(file);
                string detail = entry.Protocol + " · " + entry.Status + " · " + FormatTransferBytes(entry.BytesTransferred);
                if (entry.Status == "In progress") detail += " / " + FormatTransferBytes(entry.TotalBytes) + " · " + entry.ProgressPercent + "%";
                if (entry.BytesPerSecond > 0) detail += " · " + FormatTransferRate(entry.BytesPerSecond);
                if (entry.DurationMs > 0) detail += " · " + (entry.DurationMs / 1000.0).ToString("0.0") + " s";
                card.AddView(Label(detail, 12, p.Muted, mono: true));
                if (!string.IsNullOrWhiteSpace(entry.Detail)) card.AddView(Label(entry.Detail, 12, p.Muted));
                bool retryable = entry.Protocol == "HTTP" && (entry.Status == "Interrupted" || entry.Status == "Failed");
                if (retryable)
                {
                    var retry = Label("Open download again", 13, p.Accent, bold: true);
                    retry.SetMinimumHeight(Dp(40));
                    retry.Gravity = GravityFlags.CenterVertical;
                    card.AddView(retry);
                    card.Click += (s, e) => RetryTransfer(entry);
                }
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                lp.BottomMargin = Dp(8);
                _historyList.AddView(card, lp);
            }
        }
    }
}
