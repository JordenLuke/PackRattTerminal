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
        _mode.Changed += () => Dispatcher.UIThread.Post(() => ModeStatus.Text = _mode.ToString());
        _link.TextReceived += t => Dispatcher.UIThread.Post(() => _mode.Feed(t));
        ModeStatus.Text = _mode.ToString();

        CmdModeBtn.Click += (_, _) => _ = RunAction(TncAction.EnterCommandMode);
        ConverseBtn.Click += (_, _) => _ = RunAction(TncAction.Converse);
        RcveBtn.Click += (_, _) => _ = RunAction(TncAction.Receive);
        XmitBtn.Click += (_, _) => _ = RunAction(TncAction.Transmit);
        StopTxBtn.Click += (_, _) => _ = RunAction(TncAction.StopTransmission);
        EmergencyBtn.Click += (_, _) => _ = RunAction(TncAction.EmergencyStop);
    }

    private async Task RunAction(TncAction action)
    {
        if (_link.KissMode) { StatusText.Text = "In KISS mode - turn KISS off for commands"; return; }
        if (!_link.IsOpen) { StatusText.Text = "Not connected"; return; }
        if (_actionRunning) return;
        _actionRunning = true;
        try
        {
            foreach (var step in TncCommands.Resolve(_mode.Confirmed, action))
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
