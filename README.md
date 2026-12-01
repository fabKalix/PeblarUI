# Peblar Charger (WPF)

A small Windows desktop app that reads from and sends commands to a Peblar EV charger using the
[Peblar local REST API](https://developer.peblar.com/local-rest-api/openapi.yaml).

## Requirements

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (the project targets `net10.0-windows`)
- A Peblar charger on the same network, with firmware 1.6 or later

## Charger setup

1. Open the charger's web interface and go to the advanced settings page.
2. Enable the **local REST API**.
3. Choose the access mode:
   - **ReadOnly**: the app can only read data.
   - **ReadWrite**: the app can also change the current limit, phase setting and authorize sessions.
4. Copy the 64-character **API token** from the same page.

## Run

```powershell
dotnet run --project PeblarApp.csproj
```

Or build it and start the executable from `bin\Debug\net10.0-windows\`:

```powershell
dotnet build
```

Enter the charger's IP address (or host name) and the API token, then click **Connect**.

## Features

| Area | What it does | API endpoint |
|------|--------------|--------------|
| Connection | Checks the API version and access mode | `GET /health` |
| Charger | Product number, serial, firmware, uptime, WLAN signal, phases, active errors and warnings | `GET /system` |
| Charging status | Control Pilot state, socket lock, API limit, actual limit, limiting source | `GET /evinterface` |
| Meter | Current, voltage and power per phase, total power, session and lifetime energy | `GET /meter` |
| Current limit | Slider (6-32 A) and **Apply limit** | `PATCH /evinterface` |
| Pause charging | Sets the limit to 0 A | `PATCH /evinterface` |
| Force 1 phase | Only enabled if the charger supports it | `PATCH /evinterface` |
| RFID authorization | Starts or stops a session using a token or name from the charger's local list | `POST /authorization/charge-session` |

Data refreshes every 3 seconds. Control actions are disabled when the charger reports ReadOnly mode.

## Notes

- **Current limits:** 11 kW chargers accept 6-16 A, and 22 kW chargers accept 6-32 A. The slider goes up to 32 A, so
  on an 11 kW charger the charger may reject values above 16 A.
- **Pausing:** the charger asks that charging is not paused more than 3 times per 10 minutes, to protect the
  relays. The app does not enforce this.
- **Rate limit:** the API allows 5 requests per second, shared across all clients. The app retries with a short
  backoff on HTTP 429.
- **Saved settings:** the IP address and token are stored in plain text in `%AppData%\PeblarApp\settings.json`.
  Delete that file to clear them.
- **Local network only:** the API uses plain HTTP, so only use it on a network you trust.

## Project layout

| File | Purpose |
|------|---------|
| `PeblarClient.cs` | HTTP client for the API (auth header, JSON, 429 retry, error messages) |
| `Models.cs` | Response models for health, system, EV interface and meter |
| `MainWindow.xaml` / `.xaml.cs` | UI, polling timer, and control handlers |
| `App.xaml` / `.xaml.cs` | Application entry point and shared styles |
