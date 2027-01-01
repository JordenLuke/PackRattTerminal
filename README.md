# PackRatt Terminal

A cross-platform Avalonia (C#) desktop app for the AEA PakRatt 232 / PK-232 TNC.

- Terminal and command mode, with mode buttons and TNC settings read/write with verification
- KISS mode with AX.25 UI frames and APRS messaging
- Serial NMEA GPS support, live fix status and optional APRS position beaconing
- App settings: auto-connect, UI scale, window size

## Morse mode

The active mode button (and KISS) turns blue. The control buttons change to match the mode, with the command shown in the caption.

Manual flow: click MORSE, then Transmit (`X`), type your message, then Stop TX (Ctrl-D). On the PK-232 the TNC can stop listening to the serial port while transmitting, so Stop TX waits 4 s for `cmd:` and otherwise sends a serial BREAK. Then Receive (`R`) returns to receive.

**Emergency Stop** sends a BREAK, waits for `cmd:`, and sends `R` in Morse mode. Use it if the transmitter gets stuck on.

**Auto TX (Morse)** (off by default) automates the flow when you press Send:
1. BREAK to reach `cmd:`
2. `EAS ON` (Echo As Sent: characters are echoed only as they go out over the air)
3. `X`, your text, then Ctrl-D
4. Wait until every character has been echoed and the echo has been idle for 2 s, or `cmd:` appears (falling back to BREAK with a timeout of 15 s + 1.5 s per character)
5. `R` to return to receive

While Auto TX is on, any text typed in Morse mode is transmitted. Start a line with `/` to send it as a TNC command instead, e.g. `/MSPEED 15`. Emergency Stop or Stop TX aborts a send in progress. Auto TX is experimental and has not been tested on the air.

## Run

```
dotnet run
```

Requires the .NET 10 SDK. App-only settings are stored in `%LOCALAPPDATA%\PackRattTerminal\settings.json`.
