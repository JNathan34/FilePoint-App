using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private readonly DispatcherTimer sessionTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private readonly DispatcherTimer reconnectTimer = new();
    private bool sessionTimersAttached;
    private int sessionEpoch, reconnectAttempts;
    private Task? sessionRenewal;
    private readonly string? sessionPath;
    private readonly Func<Uri, FilePointApi> sessionApiFactory;

    private void EnsureSessionTimers()
    {
        if (sessionTimersAttached) return;
        sessionTimersAttached = true;
        sessionTimer.Tick += async (_, _) => await RenewRememberedSession();
        reconnectTimer.Tick += async (_, _) => { reconnectTimer.Stop(); await RestoreConnection(); };
    }

    private void StartRememberedSession()
    {
        EnsureSessionTimers(); reconnectTimer.Stop(); reconnectAttempts = 0; sessionEpoch++;
        sessionTimer.Interval = TimeSpan.FromMinutes(30); sessionTimer.Start();
    }

    private void StopSessionTimers()
    {
        sessionEpoch++; sessionTimer.Stop(); reconnectTimer.Stop();
    }

    internal async Task RestoreConnection()
    {
        if (closed || connecting || storage.Connected) return;
        EnsureSessionTimers();
        connecting = true; ConnectionButton.IsEnabled = false;
        FilePointApi? api = null;
        try
        {
            var saved = SavedConnection.Load(sessionPath);
            if (saved is null) return;
            api = sessionApiFactory(new Uri(saved.Address));
            var account = await Task.Run(() => api.RestoreAccount(saved));
            if (closed) return;
            storage.Connect(api, account, new Uri(saved.Address).Host); api = null;
            StartRememberedSession();
            ConnectionButton.ToolTip = account.Username + " · Server"; BuildSidebar();
            await RenewRememberedSession();
            if (!closed && Location.IsDashboard) await LoadFolder();
        }
        catch (Exception error) when (error is VerificationRequiredException or CryptographicException or JsonException or ArgumentException or InvalidDataException
            || error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
        {
            if (!closed) SetStatus("Your saved server sign-in needs verification. Connect server to continue.", true);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException)
        {
            if (!closed)
            {
                reconnectTimer.Interval = TimeSpan.FromSeconds(Math.Min(120, 15 * Math.Pow(2, Math.Min(reconnectAttempts++, 3))));
                reconnectTimer.Start();
                SetStatus("Server temporarily unavailable. Your saved sign-in is kept; reconnecting automatically.");
            }
        }
        finally { api?.Dispose(); connecting = false; ConnectionButton.IsEnabled = true; }
    }

    private Task RenewRememberedSession() => sessionRenewal is { IsCompleted: false } pending
        ? pending : sessionRenewal = RenewRememberedSessionCore();

    private async Task RenewRememberedSessionCore()
    {
        if (closed || !storage.Connected) return;
        int epoch = sessionEpoch;
        string? account = storage.AccountIdentity;
        try
        {
            var saved = SavedConnection.Load(sessionPath);
            if (saved is null) { sessionTimer.Stop(); return; }
            var refreshed = await Task.Run(() => storage.RenewSavedConnection(saved));
            if (closed || epoch != sessionEpoch || account != storage.AccountIdentity) return;
            if (refreshed != saved) refreshed.Save(sessionPath);
            sessionTimer.Interval = TimeSpan.FromMinutes(30);
        }
        catch (Exception error) when (error is VerificationRequiredException
            || error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
        {
            if (!closed && epoch == sessionEpoch)
            {
                sessionTimer.Stop();
                SetStatus("Your server sign-in needs verification. Reconnect to continue.", true);
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException
            or CryptographicException or JsonException or ArgumentException)
        {
            // A network outage, unsupported response or failed disk write never
            // forgets the saved connection or disconnects a working session.
            if (!closed && epoch == sessionEpoch) sessionTimer.Interval = TimeSpan.FromMinutes(1);
        }
    }
}
