# PackRatt Terminal

A cross-platform Avalonia (C#) desktop app for the AEA PakRatt 232 / PK-232 TNC.

- Terminal and command mode, with mode buttons and TNC settings read/write with verification
- KISS mode with AX.25 UI frames and APRS messaging
- Serial NMEA GPS support, live fix status and optional APRS position beaconing
- App settings: auto-connect, UI scale, window size

## Run

```
dotnet run
```

Requires the .NET 10 SDK. App-only settings are stored in `%LOCALAPPDATA%\PackRattTerminal\settings.json`.
