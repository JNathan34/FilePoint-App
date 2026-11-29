using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using FilePoint.Desktop;

internal static class SessionTests
{
    private const string Address = "https://session.example/";
    private const string OldToken = "old.header.signature", NewToken = "renewed.header.signature";

    internal static void Run(string root)
    {
        var connectionWindow = new ConnectionWindow();
        Require(((StackPanel)connectionWindow.Content).Children.OfType<CheckBox>().Single().IsChecked == true, "Keep me signed in is enabled by default");
        connectionWindow.Close();
        string path = Path.Combine(root, "remembered-session.bin");
        var saved = new SavedConnection(Address, OldToken, "test-user", "test-password");
        saved.Save(path);
        Require(SavedConnection.Load(path) == saved && !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("test-password", StringComparison.Ordinal), "Remembered credentials are encrypted by Windows");
        var state = new State { ExpireOldToken = true };
        using (var api = new FilePointApi(new Uri(Address), new Handler(state)))
        {
            Require(api.RestoreAccount(saved).Username == "test-user" && state.Logins == 1, "An expired session reconnects with remembered credentials");
            api.RenewSavedConnection(saved).Save(path);
        }
        Require(SavedConnection.Load(path) is { Token: NewToken, HasPassword: true }, "The renewed session is saved for the next process");
        using (var api = new FilePointApi(new Uri(Address), new Handler(state)))
            Require(api.RestoreAccount(SavedConnection.Load(path)!).Username == "test-user" && state.Logins == 1, "Restart reuses the renewed session without another login");
        using (var api = new FilePointApi(new Uri(Address), new Handler(new State { RenewStatus = HttpStatusCode.ServiceUnavailable })))
        {
            api.UseToken(NewToken);
            try { api.RenewSavedConnection(saved); throw new InvalidOperationException("Expected a transient renewal error"); }
            catch (HttpRequestException) { }
            Require(SavedConnection.Load(path)?.Token == NewToken, "A transient renewal failure keeps the saved sign-in");
        }
        using (var api = new FilePointApi(new Uri(Address), new Handler(new State { ExpireOldToken = true, RequireOtp = true })))
        {
            try { api.RestoreAccount(saved); throw new InvalidOperationException("Expected verification for an expired MFA session"); }
            catch (VerificationRequiredException) { }
            Require(SavedConnection.Load(path)?.Token == NewToken, "Verification requirements do not erase remembered credentials");
        }
        SavedConnection.Forget(path); Require(!File.Exists(path), "Explicit sign-out forgets the saved connection");
        Console.WriteLine("Passed encrypted remembered credentials, expired-token recovery, renewal persistence, transient failures and verification requirements.");
    }

    internal static void Live()
    {
        var saved = SavedConnection.Load() ?? throw new IOException("No saved Desktop connection is available.");
        using (var api = new FilePointApi(new Uri(saved.Address)))
        {
            api.RestoreAccount(saved);
            api.RenewSavedConnection(saved).Save();
        }
        using var reopened = new FilePointApi(new Uri(saved.Address));
        var restored = reopened.RestoreAccount(SavedConnection.Load()!);
        Require(restored.Scopes.Length > 0, "A new client restores the renewed saved session");
        Console.WriteLine("Live session renewed, Windows-encrypted save verified, and a fresh client reconnected without entering credentials.");
    }

    internal static async Task Reconnect(Window owner, string root)
    {
        string path = Path.Combine(root, "reconnect-session.bin");
        new SavedConnection(Address, OldToken).Save(path);
        var state = new State { AccountFailures = 1 };
        using var storage = new BrowserStorage(Path.Combine(root, "reconnect-icons"));
        var window = new BrowserWindow(storage, restoreSession: false, homeLayout: HomeLayout.Load(Path.Combine(root, "reconnect-home.json")),
            sessionPath: path, sessionApiFactory: uri => new FilePointApi(uri, new Handler(state))) { Owner = owner };
        try
        {
            window.Show();
            await window.RestoreConnection();
            Require(!storage.Connected && File.Exists(path), "A startup outage retains the saved session");
            for (int attempt = 0; attempt < 450 && !storage.Connected; attempt++) await Task.Delay(50);
            Require(storage.Connected, "The real reconnect timer restores the server after a temporary outage");
            for (int attempt = 0; attempt < 60 && SavedConnection.Load(path)?.Token != NewToken; attempt++) await Task.Delay(50);
            Require(SavedConnection.Load(path)?.Token == NewToken, "Automatic reconnect durably stores the renewed token");
        }
        finally { window.Close(); }
        Console.WriteLine("Passed startup outage and real automatic reconnect without signing in again.");
    }

    private sealed class State
    {
        internal bool ExpireOldToken, RequireOtp;
        internal int Logins, AccountFailures;
        internal HttpStatusCode RenewStatus = HttpStatusCode.OK;
    }

    private sealed class Handler(State state) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Reply(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Reply(request));
        private HttpResponseMessage Reply(HttpRequestMessage request)
        {
            string endpoint = request.RequestUri!.AbsolutePath;
            if (endpoint == "/api/auth/login")
            {
                state.Logins++;
                Require(request.Headers.GetValues("X-Password").Single() == "test-password", "Remembered password is supplied only to login");
                return state.RequireOtp ? Text("OTP code is required for user", HttpStatusCode.Forbidden) : Text(NewToken);
            }
            if (endpoint == "/api/auth/renew")
            {
                Require(request.Method == HttpMethod.Post && request.Headers.Authorization is not null, "Session renewal uses authenticated POST");
                return Text(NewToken, state.RenewStatus);
            }
            if (endpoint == "/api/users")
            {
                if (state.AccountFailures > 0) { state.AccountFailures--; return Text("temporary outage", HttpStatusCode.ServiceUnavailable); }
                if (state.ExpireOldToken && request.Headers.Authorization?.Parameter == OldToken) return Text("expired", HttpStatusCode.Unauthorized);
                return Text("""{"username":"test-user","scopes":[{"name":"Files","scope":"/"}],"admin":true}""");
            }
            if (endpoint == "/__foldericons/icons") return Text("""{"icons":{}}""");
            if (endpoint == "/__foldericons/folder-icon" || endpoint == "/__foldericons/icon") return Text("", HttpStatusCode.NotFound);
            if (endpoint == "/api/resources") return Text("""{"folders":[],"files":[]}""");
            throw new InvalidOperationException("Unexpected session fixture endpoint");
        }
        private static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
