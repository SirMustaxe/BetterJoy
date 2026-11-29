using System;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace BetterJoyForCemu.Controller;

public class OutputControllerXbox360
{
    public delegate void Xbox360FeedbackReceivedEventHandler(Xbox360FeedbackReceivedEventArgs e);

    private readonly IXbox360Controller _xboxController;
    private OutputControllerXbox360InputState _currentState;
    private bool _connected;

    public event Xbox360FeedbackReceivedEventHandler FeedbackReceived;

    public OutputControllerXbox360()
    {
        _xboxController = Program.emClient.CreateXbox360Controller();
        Init();
    }

    public OutputControllerXbox360(ushort vendor_id, ushort product_id)
    {
        _xboxController = Program.emClient.CreateXbox360Controller(vendor_id, product_id);
        Init();
    }

    private void Init()
    {
        _xboxController.FeedbackReceived += FeedbackReceivedRcv;
        _xboxController.AutoSubmitReport = false;
    }

    private void FeedbackReceivedRcv(object _sender, Xbox360FeedbackReceivedEventArgs e)
    {
        FeedbackReceived?.Invoke(e);
    }

    public bool UpdateInput(OutputControllerXbox360InputState new_state)
    {
        if (!_connected || _currentState.IsEqual(new_state))
        {
            return false;
        }
        DoUpdateInput(new_state);
        return true;
    }

    public void Connect()
    {
        if (_connected) return;
        _xboxController.Connect();
        _connected = true;
        DoUpdateInput(default);
    }

    public void Disconnect()
    {
        if (!_connected) return;
        _connected = false;
        try
        {
            _xboxController.FeedbackReceived -= FeedbackReceivedRcv;
            _xboxController.Disconnect();
        }
        catch (Exception ex)
        {
            // Virtual pad already gone (ViGEmBus restarted/unplugged): nothing left to release.
            BetterJoyForCemu.AppLog.Warn("ViGEm", "Disconnect of virtual controller failed", ex, toUi: false);
        }
    }

    private void DoUpdateInput(OutputControllerXbox360InputState new_state)
    {
        _xboxController.SetButtonState(Xbox360Button.LeftThumb, new_state.thumb_stick_left);
        _xboxController.SetButtonState(Xbox360Button.RightThumb, new_state.thumb_stick_right);
        _xboxController.SetButtonState(Xbox360Button.Y, new_state.y);
        _xboxController.SetButtonState(Xbox360Button.X, new_state.x);
        _xboxController.SetButtonState(Xbox360Button.B, new_state.b);
        _xboxController.SetButtonState(Xbox360Button.A, new_state.a);
        _xboxController.SetButtonState(Xbox360Button.Start, new_state.start);
        _xboxController.SetButtonState(Xbox360Button.Back, new_state.back);
        _xboxController.SetButtonState(Xbox360Button.Guide, new_state.guide);
        _xboxController.SetButtonState(Xbox360Button.Up, new_state.dpad_up);
        _xboxController.SetButtonState(Xbox360Button.Right, new_state.dpad_right);
        _xboxController.SetButtonState(Xbox360Button.Down, new_state.dpad_down);
        _xboxController.SetButtonState(Xbox360Button.Left, new_state.dpad_left);
        _xboxController.SetButtonState(Xbox360Button.LeftShoulder, new_state.shoulder_left);
        _xboxController.SetButtonState(Xbox360Button.RightShoulder, new_state.shoulder_right);
        _xboxController.SetAxisValue(Xbox360Axis.LeftThumbX, new_state.axis_left_x);
        _xboxController.SetAxisValue(Xbox360Axis.LeftThumbY, new_state.axis_left_y);
        _xboxController.SetAxisValue(Xbox360Axis.RightThumbX, new_state.axis_right_x);
        _xboxController.SetAxisValue(Xbox360Axis.RightThumbY, new_state.axis_right_y);
        _xboxController.SetSliderValue(Xbox360Slider.LeftTrigger, new_state.trigger_left);
        _xboxController.SetSliderValue(Xbox360Slider.RightTrigger, new_state.trigger_right);
        _xboxController.SubmitReport();
        _currentState = new_state;
    }
}
