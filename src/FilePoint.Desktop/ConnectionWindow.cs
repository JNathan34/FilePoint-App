using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FilePoint.Desktop;

internal sealed class ConnectionWindow : Window
{
    private readonly TextBox address = new() { Text = "https://files.plexpoint.uk" };
    private readonly TextBox username = new();
    private readonly PasswordBox password = new();
    private readonly TextBox otp = new();
    private readonly CheckBox remember = new() { Content = "Keep me signed in on this PC", IsChecked = true, Margin = new Thickness(0, 16, 0, 0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button connect = new() { Content = "Connect", IsDefault = true, Margin = new Thickness(0, 18, 0, 0) };
    private bool busy;
    internal FilePointApi? Api { get; private set; }
    internal Account? Account { get; private set; }
    internal string? Server { get; private set; }

    internal ConnectionWindow()
    {
        Title = "Connect FilePoint server"; Width = 420; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("WindowBrush");
        Foreground = (Brush)Application.Current.FindResource("TextBrush");
        status.Foreground = (Brush)Application.Current.FindResource("ErrorBrush");
        remember.Foreground = Foreground;
        UiTheme.StyleCaption(this);
        var panel = new StackPanel { Margin = new Thickness(26) };
        panel.Children.Add(new TextBlock { Text = "Connect your server", FontSize = 24, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Browse server files alongside files on this PC.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 7) });
        Add("Server URL", address); Add("Username", username); Add("Password", password); Add("Verification code (if required)", otp);
        panel.Children.Add(remember); panel.Children.Add(connect); panel.Children.Add(status); Content = panel;
        connect.Click += Connect;
        Closing += (_, args) => { if (busy) args.Cancel = true; };
        Loaded += (_, _) => username.Focus();
        void Add(string label, Control field)
        {
            panel.Children.Add(new Label { Content = label, Target = field, Margin = new Thickness(0, 13, 0, 6) }); panel.Children.Add(field);
        }
    }

    private async void Connect(object sender, RoutedEventArgs args)
    {
        if (busy) return;
        string input = address.Text.Trim();
        if (!input.Contains("://", StringComparison.Ordinal)) input = "https://" + input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri)) { status.Text = "Enter your HTTPS server address."; return; }
        if (username.Text.Trim().Length == 0 || password.Password.Length == 0) { status.Text = "Enter your username and password."; return; }
        FilePointApi? api = null;
        busy = true; connect.IsEnabled = false; connect.Content = "Connecting…"; status.Text = "";
        string user = username.Text.Trim(), secret = password.Password, code = otp.Text.Trim();
        try
        {
            api = new FilePointApi(uri);
            string token = "";
            var account = await Task.Run(() => { token = api.Login(user, secret, code); return api.GetAccount(); });
            if (account.Scopes is not { Length: > 0 }) throw new InvalidOperationException("This account has no storage sources.");
            if (remember.IsChecked == true) new SavedConnection(uri.AbsoluteUri, token, user, secret).Save();
            else SavedConnection.Forget();
            Api = api; api = null; Account = account; Server = uri.Host;
            password.Clear(); busy = false; DialogResult = true;
        }
        catch (VerificationRequiredException) { status.Text = "Enter the verification code from your authenticator app."; otp.Focus(); }
        catch (Exception error) { status.Text = error.Message; }
        finally { api?.Dispose(); busy = false; connect.IsEnabled = true; connect.Content = "Connect"; }
    }
}
