using System.Windows.Input;
using GumballZ.IPhoneFF.Touch;

namespace GumballZ.IPhoneFF.Keymap;

/// <summary>
/// Engine keymap chuột/phím -> chạm 5 điểm cho Free Fire.
///
/// Quản slot chạm rõ ràng (bridge cho tối đa 5 điểm cùng lúc):
///   0 = joystick WASD, 1 = vuốt camera bằng chuột, 2 = nút bắn (click trái),
///   3 và 4 = bể dùng chung cho ngắm (click phải, giữ) và các nút bấm nhanh.
/// Mất focus / tắt keymap / ngắt bridge đều gọi <see cref="ReleaseAll"/>
/// để không kẹt điểm chạm trên iPhone.
///
/// Engine làm việc ở tọa độ khung ngang như người chơi nhìn; tọa độ gửi đi
/// được đổi qua <see cref="KeymapProfile.Transform"/>.
/// </summary>
public sealed class KeymapEngine
{
    private const int JoystickSlot = 0;
    private const int CameraSlot = 1;
    private const int FireSlot = 2;
    private static readonly int[] ButtonSlots = { 3, 4 };

    private readonly ITouchSink _sink;
    private readonly HashSet<Key> _moveKeys = new();
    private readonly HashSet<int> _activeSlots = new();
    private readonly Dictionary<string, int> _heldButtons = new();
    private bool _sprint;
    private bool _joystickDown;
    private bool _cameraDown;
    private double _cameraX;
    private double _cameraY;

    public KeymapEngine(KeymapProfile profile, ITouchSink sink)
    {
        Profile = profile;
        _sink = sink;
        _cameraX = profile.Camera.X;
        _cameraY = profile.Camera.Y;
    }

    public KeymapProfile Profile { get; set; }
    public bool Enabled { get; private set; }

    private static readonly Dictionary<Key, string> TapButtons = new()
    {
        [Key.Space] = "jump",
        [Key.C] = "crouch",
        [Key.Z] = "prone",
        [Key.R] = "reload",
        [Key.F] = "interact",
        [Key.G] = "grenade",
        [Key.D1] = "weapon1",
        [Key.D2] = "weapon2",
        [Key.NumPad1] = "weapon1",
        [Key.NumPad2] = "weapon2",
    };

    public void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        if (!enabled) ReleaseAll();
    }

    /// <summary>Nhả mọi điểm chạm đang giữ. Gọi khi mất focus/tắt/ngắt kết nối.</summary>
    public void ReleaseAll()
    {
        _moveKeys.Clear();
        _heldButtons.Clear();
        _sprint = false;
        _joystickDown = false;
        _cameraDown = false;
        _cameraX = Profile.Camera.X;
        _cameraY = Profile.Camera.Y;
        if (_activeSlots.Count == 0) return;
        var points = _activeSlots
            .Select(slot => Point(slot, "up", Profile.Camera.X, Profile.Camera.Y))
            .ToArray();
        _activeSlots.Clear();
        _sink.Send(points);
    }

    public void KeyDown(Key key, bool isRepeat)
    {
        if (!Enabled || isRepeat) return;
        switch (key)
        {
            case Key.W or Key.A or Key.S or Key.D:
                _moveKeys.Add(key);
                UpdateJoystick();
                break;
            case Key.LeftShift or Key.RightShift:
                _sprint = true;
                UpdateJoystick();
                break;
            default:
                if (TapButtons.TryGetValue(key, out var button)) Tap(button);
                break;
        }
    }

    public void KeyUp(Key key)
    {
        if (!Enabled) return;
        switch (key)
        {
            case Key.W or Key.A or Key.S or Key.D:
                _moveKeys.Remove(key);
                UpdateJoystick();
                break;
            case Key.LeftShift or Key.RightShift:
                _sprint = false;
                UpdateJoystick();
                break;
        }
    }

    private void UpdateJoystick()
    {
        var dx = (_moveKeys.Contains(Key.D) ? 1 : 0) - (_moveKeys.Contains(Key.A) ? 1 : 0);
        var dy = (_moveKeys.Contains(Key.S) ? 1 : 0) - (_moveKeys.Contains(Key.W) ? 1 : 0);
        var joy = Profile.Joystick;
        if (dx == 0 && dy == 0)
        {
            if (!_joystickDown) return;
            _joystickDown = false;
            _activeSlots.Remove(JoystickSlot);
            _sink.Send(new[] { Point(JoystickSlot, "up", joy.X, joy.Y) });
            return;
        }

        var length = Math.Sqrt(dx * dx + dy * dy);
        var magnitude = _sprint ? joy.SprintMultiplier : 1.0;
        var x = joy.X + dx / length * joy.RadiusX * magnitude;
        var y = joy.Y + dy / length * joy.RadiusY * magnitude;
        var action = _joystickDown ? "move" : "down";
        _joystickDown = true;
        _activeSlots.Add(JoystickSlot);
        _sink.Send(new[] { Point(JoystickSlot, action, x, y) });
    }

    /// <summary>Di chuột khi đang khóa chuột: vuốt camera.</summary>
    public void MouseDelta(double deltaX, double deltaY)
    {
        if (!Enabled || (deltaX == 0 && deltaY == 0)) return;
        var cam = Profile.Camera;
        if (!_cameraDown)
        {
            _cameraX = cam.X;
            _cameraY = cam.Y;
            _cameraDown = true;
            _activeSlots.Add(CameraSlot);
            _sink.Send(new[] { Point(CameraSlot, "down", _cameraX, _cameraY) });
        }

        _cameraX += deltaX * Profile.MouseSensitivity;
        _cameraY += deltaY * Profile.MouseSensitivity;

        if (_cameraX < cam.MinX || _cameraX > cam.MaxX ||
            _cameraY < cam.MinY || _cameraY > cam.MaxY)
        {
            // Chạm mép vùng vuốt: nhả rồi chạm lại ở tâm để vuốt tiếp.
            // Hai khung riêng vì một khung không được trùng pointerId.
            _sink.Send(new[] { Point(CameraSlot, "up", _cameraX, _cameraY) });
            _cameraX = cam.X;
            _cameraY = cam.Y;
            _sink.Send(new[] { Point(CameraSlot, "down", _cameraX, _cameraY) });
            return;
        }
        _sink.Send(new[] { Point(CameraSlot, "move", _cameraX, _cameraY) });
    }

    public void MouseButtonDown(bool left)
    {
        if (!Enabled) return;
        if (left) HoldButton("fire", FireSlot);
        else HoldButton("scope", slot: null);
    }

    public void MouseButtonUp(bool left) => ReleaseButton(left ? "fire" : "scope");

    private void HoldButton(string name, int? slot)
    {
        if (_heldButtons.ContainsKey(name)) return;
        if (!Profile.Buttons.TryGetValue(name, out var pos)) return;
        var assigned = slot ?? ButtonSlots.FirstOrDefault(s => !_activeSlots.Contains(s), -1);
        if (assigned < 0) return; // Hết slot: bỏ qua thay vì cướp điểm đang giữ.
        _heldButtons[name] = assigned;
        _activeSlots.Add(assigned);
        _sink.Send(new[] { Point(assigned, "down", pos.X, pos.Y) });
    }

    private void ReleaseButton(string name)
    {
        if (!_heldButtons.Remove(name, out var slot)) return;
        _activeSlots.Remove(slot);
        var pos = Profile.Buttons[name];
        _sink.Send(new[] { Point(slot, "up", pos.X, pos.Y) });
    }

    /// <summary>Bấm nhanh một nút (nhảy, nạp đạn, đổi súng...): chạm rồi nhả sau ~90ms.</summary>
    public void Tap(string name)
    {
        if (!Enabled || _heldButtons.ContainsKey(name)) return;
        if (!Profile.Buttons.TryGetValue(name, out var pos)) return;
        var slot = ButtonSlots.FirstOrDefault(s => !_activeSlots.Contains(s), -1);
        if (slot < 0) return;
        _heldButtons[name] = slot;
        _activeSlots.Add(slot);
        _sink.Send(new[] { Point(slot, "down", pos.X, pos.Y) });
        _ = Task.Run(async () =>
        {
            await Task.Delay(90);
            ReleaseButton(name);
        });
    }

    /// <summary>Chạm thử một điểm bất kỳ (dùng khi hiệu chỉnh/kiểm tra hướng xoay).</summary>
    public void TestTap(double viewX, double viewY)
    {
        var slot = ButtonSlots.FirstOrDefault(s => !_activeSlots.Contains(s), -1);
        if (slot < 0) return;
        _activeSlots.Add(slot);
        _sink.Send(new[] { Point(slot, "down", viewX, viewY) });
        _ = Task.Run(async () =>
        {
            await Task.Delay(120);
            _activeSlots.Remove(slot);
            _sink.Send(new[] { Point(slot, "up", viewX, viewY) });
        });
    }

    private BridgeTouchPoint Point(int slot, string action, double viewX, double viewY)
    {
        var (x, y) = Profile.Transform(
            Math.Clamp(viewX, 0.0, 1.0), Math.Clamp(viewY, 0.0, 1.0));
        return new BridgeTouchPoint(slot, action, x, y);
    }
}
