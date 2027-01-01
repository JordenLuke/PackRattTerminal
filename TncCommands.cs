using System;
using System.Text.RegularExpressions;

namespace PackRattTerminal;

public enum TncMode { Unknown, Command, Packet, Ascii, Morse, Baudot, Amtor, Navtex }

public enum TncAction { EnterCommandMode, Transmit, Receive, Converse, StopTransmission, EmergencyStop }

public enum TncStepKind
{
    /// <summary>A single control byte (Ctrl-C = 0x03, Ctrl-D = 0x04).</summary>
    Control,
    /// <summary>Text followed by a carriage return.</summary>
    Line,
    /// <summary>Text with no carriage return.</summary>
    Raw,
    /// <summary>Send Ctrl-C (repeated, Attempts times, TimeoutMs apart) until the "cmd:" prompt appears; abort if it never does.</summary>
    CtrlCUntilPrompt,
    /// <summary>Send a serial BREAK (TimeoutMs to wait) and require the "cmd:" prompt; the reliable way out of a stuck transmit.</summary>
    BreakToPrompt,
    /// <summary>Send a control byte and wait for "cmd:"; if the TNC ignores it (the PK-232 stops reading the serial port while keyed in Morse), fall back to a serial BREAK.</summary>
    ControlOrBreak,
    /// <summary>Wait for the "cmd:" prompt; abort the remaining steps if it never appears.</summary>
    WaitCommandPrompt,
}

public readonly record struct TncStep(TncStepKind Kind, string Text = "", byte Code = 0, int TimeoutMs = 0, int Attempts = 0)
{
    public static TncStep Ctrl(byte code) => new(TncStepKind.Control, Code: code);
    public static TncStep Line(string text) => new(TncStepKind.Line, text);
    public static TncStep Raw(string text) => new(TncStepKind.Raw, text);
    public static TncStep WaitPrompt(int timeoutMs = 4000) => new(TncStepKind.WaitCommandPrompt, TimeoutMs: timeoutMs);
    public static TncStep CtrlOrBreak(byte code, int timeoutMs = 4000) => new(TncStepKind.ControlOrBreak, Code: code, TimeoutMs: timeoutMs);
    public static TncStep Break(int timeoutMs = 3000) => new(TncStepKind.BreakToPrompt, TimeoutMs: timeoutMs);
    public static TncStep CtrlCUntilPrompt(int attempts = 5, int timeoutMs = 1500) =>
        new(TncStepKind.CtrlCUntilPrompt, Code: CtrlC, TimeoutMs: timeoutMs, Attempts: attempts);
    private const byte CtrlC = 0x03;
}

/// <summary>Maps a UI action to the serial steps the PK-232 needs in the given operating mode.</summary>
public static class TncCommands
{
    public const byte CtrlC = 0x03;
    public const byte CtrlD = 0x04;

    /// <summary>Button caption showing the actual key/command used in the given mode.</summary>
    public static string Label(TncMode mode, TncAction action)
    {
        bool morse = mode == TncMode.Morse;
        return action switch
        {
            TncAction.EnterCommandMode => "Cmd (Ctrl-C)",
            TncAction.Transmit => morse ? "Transmit (X)" : "Transmit (XMIT)",
            TncAction.Receive => morse ? "Receive (R)" : "Receive (RCVE)",
            TncAction.Converse => morse ? "Converse (X)" : "Converse (K)",
            TncAction.StopTransmission => morse ? "Stop TX (Ctrl-D)" : "Stop TX (Ctrl-C)",
            TncAction.EmergencyStop => "Emergency Stop (BREAK)",
            _ => action.ToString(),
        };
    }

    public static TncStep[] Resolve(TncMode mode, TncAction action)
    {
        bool morse = mode == TncMode.Morse;
        return action switch
        {
            TncAction.EnterCommandMode => new[] { TncStep.Ctrl(CtrlC) },
            // In Morse, X and R are command-mode immediates but the TNC only acts on them with a CR.
            TncAction.Transmit => morse ? new[] { TncStep.Line("X") } : new[] { TncStep.Line("XMIT") },
            TncAction.Receive => morse ? new[] { TncStep.Line("R") } : new[] { TncStep.Line("RCVE") },
            TncAction.Converse => morse ? new[] { TncStep.Line("X") } : new[] { TncStep.Line("K") },
            // Ctrl-D lets the transmit buffer drain first, so it is not an emergency stop.
            TncAction.StopTransmission => morse ? new[] { TncStep.CtrlOrBreak(CtrlD) } : new[] { TncStep.Ctrl(CtrlC) },
            TncAction.EmergencyStop => morse
                ? new[] { TncStep.Break(), TncStep.Line("R") }
                : new[] { TncStep.Break() },
            _ => Array.Empty<TncStep>(),
        };
    }
}

/// <summary>Tracks the mode the user asked for separately from the mode the TNC has confirmed.</summary>
public sealed class TncModeTracker
{
    private static readonly Regex OpmodeRx = new(@"Opmode[ \t]+(?:now[ \t]+)?(?!(?:now|was)\b)(\w+)(?=\s)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private string _tail = "";

    public TncMode Requested { get; private set; } = TncMode.Unknown;
    /// <summary>Operating mode the TNC last reported (never Command; see <see cref="AtCommandPrompt"/>).</summary>
    public TncMode Confirmed { get; private set; } = TncMode.Unknown;
    public bool AtCommandPrompt { get; private set; }

    public event Action? Changed;

    public static TncMode FromCommand(string command) => command.Trim().ToUpperInvariant() switch
    {
        "PACKET" => TncMode.Packet,
        "ASCII" => TncMode.Ascii,
        "MORSE" => TncMode.Morse,
        "BAUDOT" => TncMode.Baudot,
        "AMTOR" => TncMode.Amtor,
        "NAVTEX" => TncMode.Navtex,
        _ => TncMode.Unknown,
    };

    public static TncMode FromReply(string name)
    {
        name = name.ToUpperInvariant();
        foreach (var (prefix, mode) in new[]
                 { ("PAC", TncMode.Packet), ("ASC", TncMode.Ascii), ("MOR", TncMode.Morse),
                   ("BAU", TncMode.Baudot), ("AMT", TncMode.Amtor), ("NAV", TncMode.Navtex) })
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return mode;
        return TncMode.Unknown;
    }

    /// <summary>Confirmed mode, falling back to the last one the user asked for.</summary>
    public TncMode Effective => Confirmed != TncMode.Unknown ? Confirmed : Requested;

    public void Request(TncMode mode) { Requested = mode; Changed?.Invoke(); }

    /// <summary>Feed received TNC text; updates the confirmed mode and prompt state.</summary>
    public void Feed(string text)
    {
        _tail = (_tail + text);
        if (_tail.Length > 200) _tail = _tail[^200..];
        bool changed = false;
        var matches = OpmodeRx.Matches(_tail);
        if (matches.Count > 0)
        {
            var m = FromReply(matches[^1].Groups[1].Value);
            if (m != TncMode.Unknown && m != Confirmed) { Confirmed = m; changed = true; }
            _tail = _tail[(matches[^1].Index + matches[^1].Length)..];
        }
        bool prompt = _tail.Contains("cmd:");
        if (prompt != AtCommandPrompt) { AtCommandPrompt = prompt; changed = true; }
        if (changed) Changed?.Invoke();
    }

    /// <summary>Called when bytes are sent that may leave the command prompt.</summary>
    public void LeftPrompt()
    {
        _tail = "";
        if (AtCommandPrompt) { AtCommandPrompt = false; Changed?.Invoke(); }
    }

    public void Reset()
    {
        _tail = "";
        Requested = Confirmed = TncMode.Unknown;
        AtCommandPrompt = false;
        Changed?.Invoke();
    }

    public override string ToString() =>
        $"Mode: {(Confirmed == TncMode.Unknown ? "unconfirmed" : Confirmed.ToString())}" +
        (Requested != TncMode.Unknown && Requested != Confirmed ? $" (requested {Requested})" : "") +
        (AtCommandPrompt ? " [cmd:]" : "");
}
