using System.Text;
using PakRattTerminal;

public class TncCommandsTests
{
    [Fact]
    public void Morse_transmit_and_receive_use_single_letters_with_cr()
    {
        Assert.Equal(new[] { TncStep.Line("X") }, TncCommands.Resolve(TncMode.Morse, TncAction.Transmit));
        Assert.Equal(new[] { TncStep.Line("X") }, TncCommands.Resolve(TncMode.Morse, TncAction.Converse));
        Assert.Equal(new[] { TncStep.Line("R") }, TncCommands.Resolve(TncMode.Morse, TncAction.Receive));
    }

    [Theory]
    [InlineData(TncMode.Packet)]
    [InlineData(TncMode.Ascii)]
    [InlineData(TncMode.Unknown)]
    public void Other_modes_keep_existing_commands(TncMode mode)
    {
        Assert.Equal(new[] { TncStep.Line("XMIT") }, TncCommands.Resolve(mode, TncAction.Transmit));
        Assert.Equal(new[] { TncStep.Line("RCVE") }, TncCommands.Resolve(mode, TncAction.Receive));
        Assert.Equal(new[] { TncStep.Line("K") }, TncCommands.Resolve(mode, TncAction.Converse));
    }

    [Fact]
    public void Morse_stop_is_ctrl_d_with_break_fallback()
    {
        var step = Assert.Single(TncCommands.Resolve(TncMode.Morse, TncAction.StopTransmission));
        Assert.Equal(TncStepKind.ControlOrBreak, step.Kind);
        Assert.Equal(0x04, step.Code);
        // PakRattLink.SendControl encodes via Latin1: the control char must stay a single raw byte.
        Assert.Equal(new byte[] { 0x04 }, Encoding.Latin1.GetBytes(((char)step.Code).ToString()));
    }

    [Fact]
    public void Morse_emergency_stop_sends_break_then_R()
    {
        var steps = TncCommands.Resolve(TncMode.Morse, TncAction.EmergencyStop);
        Assert.Equal(2, steps.Length);
        Assert.Equal(TncStepKind.BreakToPrompt, steps[0].Kind);
        Assert.Equal(TncStep.Line("R"), steps[1]);
    }

    [Fact]
    public void Enter_command_mode_is_ctrl_c()
    {
        Assert.Equal(new[] { TncStep.Ctrl(0x03) }, TncCommands.Resolve(TncMode.Morse, TncAction.EnterCommandMode));
    }
}

public class TncModeTrackerTests
{
    [Fact]
    public void Requesting_a_mode_does_not_confirm_it()
    {
        var t = new TncModeTracker();
        t.Request(TncMode.Morse);
        Assert.Equal(TncMode.Morse, t.Requested);
        Assert.Equal(TncMode.Unknown, t.Confirmed);
    }

    [Fact]
    public void Confirms_mode_from_opmode_reply_even_when_split_across_chunks()
    {
        var t = new TncModeTracker();
        t.Feed("Opmode   was PAcket    \r\nOpmode   no");
        t.Feed("w MOrse     \r\ncmd:");
        Assert.Equal(TncMode.Morse, t.Confirmed);
        Assert.True(t.AtCommandPrompt);
    }

    [Fact]
    public void Leaving_prompt_clears_prompt_state_but_keeps_mode()
    {
        var t = new TncModeTracker();
        t.Feed("Opmode now MOrse\r\ncmd:");
        t.LeftPrompt();
        Assert.False(t.AtCommandPrompt);
        Assert.Equal(TncMode.Morse, t.Confirmed);
    }

    [Fact]
    public void Opmode_query_reply_without_now_is_parsed()
    {
        var t = new TncModeTracker();
        t.Feed("Opmode    MOrse      RCVE 20\r\ncmd:");
        Assert.Equal(TncMode.Morse, t.Confirmed);
    }

    [Fact]
    public void Opmode_query_echo_is_not_mistaken_for_a_reply()
    {
        var t = new TncModeTracker();
        t.Feed("OPMODE\r\nOpmode    MOrse      RCVE 20\r\ncmd:");
        Assert.Equal(TncMode.Morse, t.Confirmed);
    }

    [Fact]
    public void Mode_change_reply_is_parsed_when_fed_one_byte_at_a_time()
    {
        var t = new TncModeTracker();
        foreach (var ch in "Opmode   was MOrse     \r\nOpmode   now PAcket    \r\ncmd:") t.Feed(ch.ToString());
        Assert.Equal(TncMode.Packet, t.Confirmed);
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        var t = new TncModeTracker();
        t.Request(TncMode.Packet);
        t.Feed("Opmode now PAcket\r\ncmd:");
        t.Reset();
        Assert.Equal(TncMode.Unknown, t.Confirmed);
        Assert.Equal(TncMode.Unknown, t.Requested);
    }
}
