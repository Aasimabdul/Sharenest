using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using System.Diagnostics;
using System.Security.Cryptography;

namespace ShareNest.Desktop.Gui;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

internal sealed class App : Application
{
    public override void Initialize() => RequestedThemeVariant = ThemeVariant.Dark;

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class MainWindow : Window
{
    private readonly TextBox _folder;
    private readonly TextBox _username;
    private readonly TextBox _password;
    private readonly TextBlock _status;
    private readonly TextBlock _log;
    private readonly Button _start;
    private readonly Button _stop;
    private Process? _host;
    private bool _closing;

    public MainWindow()
    {
        Title = "ShareNest";
        Width = 760;
        Height = 650;
        MinWidth = 620;
        MinHeight = 560;
        Background = Brush("#0B1220");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _folder = new TextBox { Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ShareNestShare"), Watermark = "Folder to share" };
        _username = new TextBox { Text = "sharenest" };
        _password = new TextBox { Text = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant() };
        _status = new TextBlock { Text = "Ready · sharing is stopped", Foreground = Brush("#9CAFC4"), FontSize = 13 };
        _log = new TextBlock { Text = "Choose a folder, check the login details, then start sharing.\n", Foreground = Brush("#C6D3E2"), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        _start = new Button { Content = "Start sharing", MinHeight = 42, Background = Brush("#00C2D1"), Foreground = Brush("#07111F"), FontWeight = FontWeight.SemiBold };
        _stop = new Button { Content = "Stop sharing", MinHeight = 42, IsEnabled = false };
        var browse = new Button { Content = "Choose folder…", MinHeight = 38 };

        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose ShareNest folder", AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is string path) _folder.Text = path;
        };
        _start.Click += (_, _) => StartHost();
        _stop.Click += (_, _) => StopHost();
        Closing += (_, e) =>
        {
            _closing = true;
            if (_host is { HasExited: false }) { e.Cancel = true; StopHost(); Close(); }
        };

        var root = new StackPanel { Margin = new Avalonia.Thickness(28), Spacing = 18 };
        root.Children.Add(new TextBlock { Text = "ShareNest", FontSize = 32, FontWeight = FontWeight.Bold, Foreground = Brush("#F4F8FC") });
        root.Children.Add(new TextBlock { Text = "Share. Stream. Access.", FontSize = 14, Foreground = Brush("#00C2D1") });
        root.Children.Add(Card("Shared folder", _folder, browse));
        root.Children.Add(Card("Login details", _username, _password));
        root.Children.Add(new TextBlock { Text = "SMB · FTP · HTTP read-only · DLNA", Foreground = Brush("#9CAFC4"), FontSize = 13 });
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _start, _stop } });
        root.Children.Add(_status);
        root.Children.Add(new Border { Background = Brush("#101C2E"), BorderBrush = Brush("#20334B"), BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(12), Padding = new Avalonia.Thickness(16), Child = _log, MinHeight = 120 });
        root.Children.Add(new TextBlock { Text = "Keep this window open while sharing. Use only on networks and folders you trust.", Foreground = Brush("#8195AC"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
        Content = new ScrollViewer { Content = root };
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private static Border Card(string title, TextBox first, Control second)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock { Text = title, Foreground = Brush("#DDE8F5"), FontWeight = FontWeight.SemiBold });
        stack.Children.Add(first);
        if (second is TextBox) stack.Children.Add(second);
        else stack.Children.Add(second);
        return new Border { Background = Brush("#101C2E"), BorderBrush = Brush("#20334B"), BorderThickness = new Avalonia.Thickness(1), CornerRadius = new Avalonia.CornerRadius(12), Padding = new Avalonia.Thickness(16), Child = stack };
    }

    private void StartHost()
    {
        if (_host is { HasExited: false }) return;
        if (string.IsNullOrWhiteSpace(_folder.Text) || string.IsNullOrWhiteSpace(_username.Text) || string.IsNullOrEmpty(_password.Text))
        {
            _status.Text = "Enter a folder, username and password first.";
            return;
        }

        try
        {
            Directory.CreateDirectory(_folder.Text.Trim());
            var baseDir = AppContext.BaseDirectory;
            var hostPath = Path.Combine(baseDir, "host", OperatingSystem.IsWindows() ? "ShareNest.Desktop.exe" : "ShareNest.Desktop");
            if (!File.Exists(hostPath))
            {
                _status.Text = "Desktop host not found. Re-download the complete ShareNest desktop package.";
                AppendLog("Missing host executable: " + hostPath);
                return;
            }

            var startInfo = new ProcessStartInfo(hostPath)
            {
                WorkingDirectory = Path.GetDirectoryName(hostPath)!,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--root"); startInfo.ArgumentList.Add(_folder.Text.Trim());
            startInfo.ArgumentList.Add("--username"); startInfo.ArgumentList.Add(_username.Text.Trim());
            startInfo.ArgumentList.Add("--password"); startInfo.ArgumentList.Add(_password.Text);
            _host = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            _host.OutputDataReceived += (_, e) => { if (e.Data is not null) Avalonia.Threading.Dispatcher.UIThread.Post(() => AppendLog(e.Data)); };
            _host.ErrorDataReceived += (_, e) => { if (e.Data is not null) Avalonia.Threading.Dispatcher.UIThread.Post(() => AppendLog(e.Data)); };
            _host.Exited += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _status.Text = "Sharing stopped.";
                _start.IsEnabled = true;
                _stop.IsEnabled = false;
                if (!_closing) AppendLog("Host process exited.");
            });
            if (!_host.Start()) throw new InvalidOperationException("The ShareNest host process did not start.");
            _host.BeginOutputReadLine();
            _host.BeginErrorReadLine();
            _status.Text = "Starting services…";
            _start.IsEnabled = false;
            _stop.IsEnabled = true;
        }
        catch (Exception ex)
        {
            _status.Text = "Could not start sharing.";
            AppendLog(ex.Message);
            _start.IsEnabled = true;
            _stop.IsEnabled = false;
        }
    }

    private void StopHost()
    {
        try { if (_host is { HasExited: false }) _host.Kill(entireProcessTree: true); }
        catch (Exception ex) { AppendLog("Stop error: " + ex.Message); }
        _status.Text = "Sharing stopped.";
        _start.IsEnabled = true;
        _stop.IsEnabled = false;
    }

    private void AppendLog(string line)
    {
        _log.Text += line + "\n";
        if (_log.Text.Length > 9000) _log.Text = _log.Text[^7000..];
    }
}
