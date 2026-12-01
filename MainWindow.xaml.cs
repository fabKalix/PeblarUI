using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace PeblarApp;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private PeblarClient? _client;
    private bool _refreshing;
    private bool _limitInitialised;
    private bool _canWrite;
    private bool _force1PhaseAllowed;

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeblarApp", "settings.json");

    private record Settings(string Host, string Token);

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        _timer.Tick += async (_, _) => await RefreshAsync();
        UpdateControlState();
        SliderValue.Text = $"{LimitSlider.Value:0} A";
    }

    // ---------- connection ----------

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(HostBox.Text))
        {
            SetStatus("Enter the charger's IP address.", true);
            return;
        }

        _timer.Stop();
        _client?.Dispose();
        _client = null;
        _canWrite = false;
        UpdateControlState();
        ConnectButton.IsEnabled = false;
        SetStatus("Connecting...");

        try
        {
            var client = new PeblarClient(HostBox.Text, TokenBox.Password);
            var health = await client.GetHealthAsync();
            SysApi.Text = $"API: v{health?.ApiVersion} ({health?.AccessMode})";
            _canWrite = string.Equals(health?.AccessMode, "ReadWrite", StringComparison.OrdinalIgnoreCase);

            _client = client;
            _limitInitialised = false;
            await RefreshAsync(throwOnError: true);
            SaveSettings();
            UpdateControlState();
            SetStatus(_canWrite ? "Connected (ReadWrite)." : "Connected (ReadOnly - control disabled).");
            _timer.Start();
        }
        catch (Exception ex)
        {
            _client?.Dispose();
            _client = null;
            UpdateControlState();
            SetStatus("Connection failed: " + Describe(ex), true);
        }
        finally
        {
            ConnectButton.IsEnabled = true;
        }
    }

    private async Task RefreshAsync(bool throwOnError = false)
    {
        var client = _client;
        if (client is null || _refreshing) return;
        _refreshing = true;
        try
        {
            var sys = await client.GetSystemAsync();
            var ev = await client.GetEvInterfaceAsync();
            var meter = await client.GetMeterAsync();
            ShowSystem(sys);
            ShowEv(ev, sys);
            ShowMeter(meter);
            SetStatus($"Updated {DateTime.Now:T}");
        }
        catch (Exception ex)
        {
            if (throwOnError) throw;
            SetStatus("Refresh failed: " + Describe(ex), true);
        }
        finally
        {
            _refreshing = false;
        }
    }

    // ---------- display ----------

    private void ShowSystem(SystemInfo? s)
    {
        if (s is null) return;
        SysModel.Text = $"Product: {s.ProductPn}";
        SysSerial.Text = $"Serial: {s.ProductSn}";
        SysFirmware.Text = $"Firmware: {s.FirmwareVersion}";
        SysUptime.Text = s.Uptime is { } u ? $"Uptime: {TimeSpan.FromSeconds(u):d\\.hh\\:mm\\:ss}" : "Uptime: -";
        SysWifi.Text = s.WlanSignalStrength is { } w ? $"WLAN: {w} dBm" : "WLAN: -";
        SysPhases.Text = $"Phases: {s.PhaseCount}";
        var hasIssues = (s.ActiveErrorCodes?.Count ?? 0) + (s.ActiveWarningCodes?.Count ?? 0) > 0;
        SysErrors.Text = hasIssues
            ? $"Errors: [{string.Join(",", s.ActiveErrorCodes ?? [])}] Warnings: [{string.Join(",", s.ActiveWarningCodes ?? [])}]"
            : "Errors/warnings: none";

        _force1PhaseAllowed = s.Force1PhaseAllowed == true;
        UpdateControlState();
    }

    private void ShowEv(EvInterfaceInfo? ev, SystemInfo? sys)
    {
        if (ev is null) return;
        EvState.Text = $"State: {DescribeCp(ev.CpState)}";
        EvLock.Text = ev.LockState is { } l ? $"Socket: {(l ? "locked" : "unlocked")}" : "Socket: fixed cable";
        EvLimit.Text = $"API limit: {(ev.ChargeCurrentLimit ?? 0) / 1000.0:0.0} A";
        EvActual.Text = $"Actual limit: {(ev.ChargeCurrentLimitActual ?? 0) / 1000.0:0.0} A";
        EvSource.Text = $"Limited by: {ev.ChargeCurrentLimitSource}";

        // Initialise the controls from the charger once per connection so polling doesn't fight the user.
        if (!_limitInitialised)
        {
            _limitInitialised = true;
            var amps = (ev.ChargeCurrentLimit ?? 0) / 1000.0;
            if (amps >= LimitSlider.Minimum) LimitSlider.Value = Math.Min(amps, LimitSlider.Maximum);
            Force1PhaseBox.IsChecked = ev.Force1Phase;
        }
    }

    private void ShowMeter(MeterInfo? m)
    {
        if (m is null) return;
        static string A(int? v) => v is null ? "-" : $"{v / 1000.0:0.00} A";
        static string V(int? v) => v is null ? "-" : $"{v} V";
        static string W(int? v) => v is null ? "-" : $"{v} W";
        I1.Text = A(m.CurrentPhase1); I2.Text = A(m.CurrentPhase2); I3.Text = A(m.CurrentPhase3);
        V1.Text = V(m.VoltagePhase1); V2.Text = V(m.VoltagePhase2); V3.Text = V(m.VoltagePhase3);
        P1.Text = W(m.PowerPhase1); P2.Text = W(m.PowerPhase2); P3.Text = W(m.PowerPhase3);
        MeterTotals.Text = $"Total power: {m.PowerTotal} W    Session: {(m.EnergySession ?? 0) / 1000.0:0.00} kWh    Lifetime: {(m.EnergyTotal ?? 0) / 1000.0:0.0} kWh";
    }

    private static string DescribeCp(string? cp) => cp switch
    {
        "A" or "State A" => "A - No EV connected",
        "B" or "State B" => "B - EV connected, not charging",
        "C" or "State C" => "C - Charging",
        "D" or "State D" => "D - Ventilation requested",
        "E" or "State E" => "E - Error / powered off",
        "F" or "State F" => "F - Charger fault",
        null => "-",
        _ => cp
    };

    // ---------- control ----------

    private void LimitSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SliderValue is not null) SliderValue.Text = $"{LimitSlider.Value:0} A";
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        var milliAmp = (int)Math.Round(LimitSlider.Value) * 1000;
        await WriteAsync(c => c.SetEvInterfaceAsync(milliAmp, null, default), $"Current limit set to {milliAmp / 1000} A.");
    }

    private async void Pause_Click(object sender, RoutedEventArgs e) =>
        await WriteAsync(c => c.SetEvInterfaceAsync(0, null, default), "Charging paused (limit 0 A).");

    private async void Phase_Click(object sender, RoutedEventArgs e)
    {
        var one = Force1PhaseBox.IsChecked == true;
        await WriteAsync(c => c.SetEvInterfaceAsync(null, one, default), one ? "Forced to 1 phase." : "3-phase charging allowed.");
    }

    private async void Authorize_Click(object sender, RoutedEventArgs e)
    {
        var text = RfidBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("Enter an RFID token or name.", true);
            return;
        }
        var isName = RfidIsName.IsChecked == true;
        await WriteAsync(c => c.AuthorizeAsync(isName ? null : text, isName ? text : null, default),
            "Authorization sent - watch the charging state for the result.");
    }

    private async Task WriteAsync(Func<PeblarClient, Task> action, string successMessage)
    {
        if (_client is null) return;
        try
        {
            await action(_client);
            SetStatus(successMessage);
            await Task.Delay(500);   // give the charger a moment to apply the change
            await RefreshAsync();
            SetStatus(successMessage);
        }
        catch (Exception ex)
        {
            SetStatus("Command failed: " + Describe(ex), true);
        }
    }

    private void UpdateControlState()
    {
        var on = _client is not null && _canWrite;
        ControlBox.IsEnabled = on;
        Force1PhaseBox.IsEnabled = _force1PhaseAllowed;
        PhaseButton.IsEnabled = _force1PhaseAllowed;
    }

    // ---------- helpers ----------

    private void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? System.Windows.Media.Brushes.Firebrick : System.Windows.Media.Brushes.Black;
    }

    private static string Describe(Exception ex) => ex switch
    {
        ApiException api => api.Message,
        TaskCanceledException => "Timed out - is the IP correct and the charger reachable?",
        HttpRequestException h => h.Message,
        _ => ex.Message
    };

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
            if (s is null) return;
            HostBox.Text = s.Host;
            TokenBox.Password = s.Token;
        }
        catch { /* ignore a corrupt settings file */ }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings(HostBox.Text.Trim(), TokenBox.Password)));
        }
        catch { /* non-fatal */ }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _timer.Stop();
        _client?.Dispose();
    }
}
