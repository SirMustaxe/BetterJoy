using System;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.DualShock4;

namespace BetterJoyForCemu.Controller;

public class OutputControllerDualShock4
{
    public delegate void DualShock4FeedbackReceivedEventHandler(DualShock4FeedbackReceivedEventArgs e);

    private readonly IDualShock4Controller _controller;
    private OutputControllerDualShock4InputState _currentState;
    private bool _connected;

    public event DualShock4FeedbackReceivedEventHandler FeedbackReceived;

    public OutputControllerDualShock4()
    {
        _controller = Program.emClient.CreateDualShock4Controller();
        Init();
    }

    public OutputControllerDualShock4(ushort vendor_id, ushort product_id)
    {
        _controller = Program.emClient.CreateDualShock4Controller(vendor_id, product_id);
        Init();
    }

    private void Init()
    {
        _controller.AutoSubmitReport = false;
        _controller.FeedbackReceived += FeedbackReceivedRcv;
    }

    private void FeedbackReceivedRcv(object _sender, DualShock4FeedbackReceivedEventArgs e)
    {
        FeedbackReceived?.Invoke(e);
    }

    public void Connect()
    {
        if (_connected) return;
        _controller.Connect();
        _connected = true;
    }

    public void Disconnect()
    {
        if (!_connected) return;
        _connected = false;
        try
        {
            _controller.FeedbackReceived -= FeedbackReceivedRcv;
            _controller.Disconnect();
        }
        catch (Exception ex)
        {
            // Virtual pad already gone (ViGEmBus restarted/unplugged): nothing left to release.
            BetterJoyForCemu.AppLog.Warn("ViGEm", "Disconnect of virtual controller failed", ex, toUi: false);
        }
    }

    public bool UpdateInput(OutputControllerDualShock4InputState new_state)
    {
        if (!_connected || _currentState.IsEqual(new_state))
        {
            return false;
        }
        DoUpdateInput(new_state);
        return true;
    }

    private void DoUpdateInput(OutputControllerDualShock4InputState new_state)
    {
        _controller.SetButtonState(DualShock4Button.Triangle, new_state.triangle);
        _controller.SetButtonState(DualShock4Button.Circle, new_state.circle);
        _controller.SetButtonState(DualShock4Button.Cross, new_state.cross);
        _controller.SetButtonState(DualShock4Button.Square, new_state.square);
        _controller.SetButtonState(DualShock4Button.ShoulderLeft, new_state.shoulder_left);
        _controller.SetButtonState(DualShock4Button.ShoulderRight, new_state.shoulder_right);
        _controller.SetButtonState(DualShock4Button.TriggerLeft, new_state.trigger_left);
        _controller.SetButtonState(DualShock4Button.TriggerRight, new_state.trigger_right);
        _controller.SetButtonState(DualShock4Button.ThumbLeft, new_state.thumb_left);
        _controller.SetButtonState(DualShock4Button.ThumbRight, new_state.thumb_right);
        _controller.SetButtonState(DualShock4Button.Share, new_state.share);
        _controller.SetButtonState(DualShock4Button.Options, new_state.options);
        _controller.SetButtonState(DualShock4SpecialButton.Ps, new_state.ps);
        _controller.SetButtonState(DualShock4SpecialButton.Touchpad, new_state.touchpad);
        _controller.SetDPadDirection(MapDPadDirection(new_state.dPad));
        _controller.SetAxisValue(DualShock4Axis.LeftThumbX, new_state.thumb_left_x);
        _controller.SetAxisValue(DualShock4Axis.LeftThumbY, new_state.thumb_left_y);
        _controller.SetAxisValue(DualShock4Axis.RightThumbX, new_state.thumb_right_x);
        _controller.SetAxisValue(DualShock4Axis.RightThumbY, new_state.thumb_right_y);
        _controller.SetSliderValue(DualShock4Slider.LeftTrigger, new_state.trigger_left_value);
        _controller.SetSliderValue(DualShock4Slider.RightTrigger, new_state.trigger_right_value);
        _controller.SubmitReport();
        _currentState = new_state;
    }

    private static DualShock4DPadDirection MapDPadDirection(DpadDirection dPad) => dPad switch
    {
        DpadDirection.None => DualShock4DPadDirection.None,
        DpadDirection.North => DualShock4DPadDirection.North,
        DpadDirection.Northeast => DualShock4DPadDirection.Northeast,
        DpadDirection.East => DualShock4DPadDirection.East,
        DpadDirection.Southeast => DualShock4DPadDirection.Southeast,
        DpadDirection.South => DualShock4DPadDirection.South,
        DpadDirection.Southwest => DualShock4DPadDirection.Southwest,
        DpadDirection.West => DualShock4DPadDirection.West,
        DpadDirection.Northwest => DualShock4DPadDirection.Northwest,
        _ => DualShock4DPadDirection.None
    };
}
