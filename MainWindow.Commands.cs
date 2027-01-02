using System;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;

namespace PackRattTerminal;

public partial class MainWindow
{
    private readonly TncModeTracker _mode = new();
    private bool _actionRunning;

    private void InitModeTracking()
    {
        _mode.Changed += () => Dispatcher.UIThread.Post(UpdateModeUi);
        _link.TextReceived += t => Dispatcher.UIThread.Post(() => _mode.Feed(t));
        UpdateModeUi();

        CmdModeBtn.Click += (_, _) => _ = RunAction(TncAction.EnterCommandMode);
        ConverseBtn.Click += (_, _) => _ = RunAction(TncAction.Converse);
        RcveBtn.Click += (_, _) => _ = RunAction(TncAction.Receive);
        XmitBtn.Click += (_, _) => _ = RunAction(TncAction.Transmit);
        StopTxBtn.Click += (_, _) => _ = RunAction(TncAction.StopTransmission);
        EmergencyBtn.Click += (_, _) =>
        {
            if (_link.KissMode) { Append("» Emergency Stop - leaving KISS\n"); _ = ExitKissAsync().ContinueWith(t => { if (t.Result) Avalonia.Threading.Dispatcher.UIThread.Post(() => SetKissUi(false)); }); }
            else _ = RunAction(TncAction.EmergencyStop);
        };
    }

    private static readonly IBrush ActiveBrush = new SolidColorBrush(Color.Parse("#1E6FD9"));

    private void SetActive(Avalonia.Controls.Button b, bool active)
    {
        if (active) { b.Background = ActiveBrush; b.Foreground = Brushes.White; }
        else { b.ClearValue(Avalonia.Controls.Button.BackgroundProperty); b.ClearValue(Avalonia.Controls.Button.ForegroundProperty); }
    }

    /// <summary>Refreshes the mode label, blue "active" highlighting and per-mode control button captions.</summary>
    private void UpdateModeUi()
    {
        ModeStatus.Text = _mode.ToString();
        var mode = _mode.Effective;
        bool kiss = _link.KissMode;
        foreach (var c in ModePanel.Children)
            if (c is Avalonia.Controls.Button b)
                SetActive(b, c == KissToggle ? kiss : !kiss && b.Tag is TncMode m && m == mode);
        CmdModeBtn.Content = TncCommands.Label(mode, TncAction.EnterCommandMode);
        ConverseBtn.Content = TncCommands.Label(mode, TncAction.Converse);
        ConverseBtn.IsVisible = mode != TncMode.Morse;
        AutoMorseCheck.IsVisible = mode == TncMode.Morse && !kiss;
        RcveBtn.Content = TncCommands.Label(mode, TncAction.Receive);
        XmitBtn.Content = TncCommands.Label(mode, TncAction.Transmit);
        StopTxBtn.Content = TncCommands.Label(mode, TncAction.StopTransmission);
        StopTxBtn.IsVisible = mode == TncMode.Morse; // elsewhere it would be the same Ctrl-C as the command-mode button
        EmergencyBtn.Content = TncCommands.Label(mode, TncAction.EmergencyStop);
    }

    private bool _morseSending;
    private volatile bool _morseAbort;

    private async Task<bool> CmdAndWait(string line, int timeoutMs = 4000)
    {
        _mode.LeftPrompt();
        Append("» " + line + "\n");
        return await Task.Run(() =>
        {
            _link.SendLine(line);
            return _link.WaitFor("cmd:", timeoutMs);
        });
    }

    /// <summary>
    /// Morse auto-send: EAS on, key with X, send text, Ctrl-D, wait until the TNC has echoed every character
    /// (EAS echoes only as characters go on the air), drop to cmd: and send R to return to receive.
    /// </summary>
    private async Task SendMorseMessage(string text)
    {
        if (!_link.IsOpen || _link.KissMode) return;
        _morseSending = true;
        _morseAbort = false;
        var echo = new System.Text.StringBuilder();
        long lastRx = Environment.TickCount64;
        bool capturing = false;
        Action<string> onRx = t => { if (capturing) lock (echo) { echo.Append(t); lastRx = Environment.TickCount64; } };
        _link.TextReceived += onRx;
        try
        {
            Append($"[Morse auto-send: {text}]\n", Brushes.Cyan);
            if (!await Task.Run(() => _link.SendBreakAndWait("cmd:", 3000)))
            { Append("[No cmd: prompt - Morse send cancelled]\n", Brushes.OrangeRed); return; }
            if (!await CmdAndWait("EAS ON")) { Append("[EAS ON failed - cancelled]\n", Brushes.OrangeRed); return; }

            _mode.LeftPrompt();
            Append("» X\n");
            _link.SendLine("X");
            await Task.Delay(800);
            lock (echo) echo.Clear();
            capturing = true;
            lastRx = Environment.TickCount64;

            Append("» " + text + "  ^D\n");
            _link.SendRaw(text);
            _link.SendControl(TncCommands.CtrlD);

            int expected = 0;
            foreach (var ch in text) if (!char.IsWhiteSpace(ch)) expected++;
            long start = Environment.TickCount64;
            long maxMs = 15000 + text.Length * 1500L;
            bool prompt = false;
            while (!_morseAbort && Environment.TickCount64 - start < maxMs)
            {
                string s; long idle;
                lock (echo) { s = echo.ToString(); idle = Environment.TickCount64 - lastRx; }
                if (s.Contains("cmd:")) { prompt = true; break; }
                int got = 0;
                foreach (var ch in s) if (!char.IsWhiteSpace(ch)) got++;
                if (got >= expected && idle > 2000) break;
                await Task.Delay(100);
            }
            capturing = false;
            if (_morseAbort) { Append("[Morse send aborted]\n", Brushes.OrangeRed); return; }

            if (!prompt)
            {
                Append("[Last character sent - releasing transmitter with BREAK]\n", Brushes.Orange);
                if (!await Task.Run(() => _link.SendBreakAndWait("cmd:", 3000)))
                { Append("[No cmd: prompt after BREAK]\n", Brushes.OrangeRed); return; }
            }
            if (!await CmdAndWait("R")) Append("[No cmd: after R]\n", Brushes.OrangeRed);
            else Append("[Morse send complete - receiving]\n", Brushes.LightGreen);
        }
        finally
        {
            capturing = false;
            _link.TextReceived -= onRx;
            _morseSending = false;
        }
    }

    private async Task RunAction(TncAction action)
    {
        if (_link.KissMode) { StatusText.Text = "In KISS mode - turn KISS off for commands"; return; }
        if (action is TncAction.EmergencyStop or TncAction.StopTransmission) _morseAbort = true;
        if (!_link.IsOpen) { StatusText.Text = "Not connected"; return; }
        if (_actionRunning) return;
        _actionRunning = true;
        try
        {
            foreach (var step in TncCommands.Resolve(_mode.Effective, action))
            {
                switch (step.Kind)
                {
                    case TncStepKind.Control:
                        Append($"» ^{(char)('@' + step.Code)} ({action})\n");
                        _mode.LeftPrompt();
                        _link.SendControl(step.Code);
                        break;
                    case TncStepKind.Line:
                        Append("» " + step.Text + "\n");
                        _mode.LeftPrompt();
                        _link.SendLine(step.Text);
                        break;
                    case TncStepKind.Raw:
                        Append("» " + step.Text + "\n");
                        _mode.LeftPrompt();
                        _link.SendRaw(step.Text);
                        break;
                    case TncStepKind.CtrlCUntilPrompt:
                        bool got = false;
                        _mode.LeftPrompt();
                        for (int i = 1; i <= step.Attempts && !got; i++)
                        {
                            Append($"» ^C ({action}, try {i}/{step.Attempts})\n");
                            got = await Task.Run(() => _link.SendControlAndWait(step.Code, "cmd:", step.TimeoutMs));
                        }
                        if (!got)
                        {
                            Append("[No cmd: prompt from TNC after repeated Ctrl-C - " + action + " not completed]\n", Brushes.OrangeRed);
                            return;
                        }
                        break;
                    case TncStepKind.BreakToPrompt:
                        _mode.LeftPrompt();
                        Append($"» BREAK ({action})\n");
                        if (!await Task.Run(() => _link.SendBreakAndWait("cmd:", step.TimeoutMs)))
                        {
                            Append("[No cmd: prompt after BREAK - " + action + " not completed]\n", Brushes.OrangeRed);
                            return;
                        }
                        break;
                    case TncStepKind.ControlOrBreak:
                        _mode.LeftPrompt();
                        Append($"» ^{(char)('@' + step.Code)} ({action})\n");
                        if (await Task.Run(() => _link.SendControlAndWait(step.Code, "cmd:", step.TimeoutMs))) break;
                        Append("[TNC ignored the control key while keyed - sending BREAK]\n", Brushes.Orange);
                        if (!await Task.Run(() => _link.SendBreakAndWait("cmd:", 3000)))
                        {
                            Append("[No cmd: prompt after BREAK - " + action + " not completed]\n", Brushes.OrangeRed);
                            return;
                        }
                        break;
                    case TncStepKind.WaitCommandPrompt:
                        bool ok = await Task.Run(() => _link.WaitFor("cmd:", step.TimeoutMs));
                        if (!ok)
                        {
                            Append("[No cmd: prompt from TNC - " + action + " not completed]\n", Brushes.OrangeRed);
                            return;
                        }
                        break;
                }
            }
        }
        finally { _actionRunning = false; }
    }
}
