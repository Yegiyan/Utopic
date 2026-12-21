using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

internal readonly struct PadInput
{
    private static readonly Buttons[] Digital =
    [
        Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back,
        Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick,
        Buttons.DPadLeft, Buttons.DPadRight, Buttons.DPadUp, Buttons.DPadDown
    ];
    private static readonly Buttons[] Directions =
    [
        Buttons.LeftThumbstickUp, Buttons.LeftThumbstickDown, Buttons.LeftThumbstickLeft, Buttons.LeftThumbstickRight,
        Buttons.RightThumbstickUp, Buttons.RightThumbstickDown, Buttons.RightThumbstickLeft, Buttons.RightThumbstickRight
    ];
    public static readonly Buttons[] Supported = [.. Digital, Buttons.LeftTrigger, Buttons.RightTrigger, .. Directions];

    public readonly Buttons DigitalDown, Down;
    private readonly Vector2 left, right, menuMovement;
    public readonly int? Slot;
    public bool Start => (Down & Buttons.Start) != 0;
    public bool Back => (Down & Buttons.Back) != 0;
    public int TriggerAdjustment => Direction(Down, Buttons.LeftTrigger, Buttons.RightTrigger);
    public int TabPressedSince(PadInput previous) =>
        Direction(Down & ~previous.Down, Buttons.LeftTrigger, Buttons.RightTrigger);

    public int MenuAdjustment(bool faceButtons, bool triggers)
    {
        Buttons decrease = Buttons.LeftShoulder, increase = Buttons.RightShoulder;
        if (faceButtons) { decrease |= Buttons.B; increase |= Buttons.A; }
        if (triggers) { decrease |= Buttons.LeftTrigger; increase |= Buttons.RightTrigger; }
        return Direction(Down, decrease, increase);
    }

    private static int Direction(Buttons buttons, Buttons negative, Buttons positive) =>
        ((buttons & positive) != 0 ? 1 : 0) - ((buttons & negative) != 0 ? 1 : 0);

    public PadInput(GamePadState state, int slot = 0)
    {
        Slot = state.IsConnected ? slot : null;
        foreach (Buttons button in Digital)
            if (state.IsButtonDown(button)) DigitalDown |= button;
        if (state.Triggers.Left > 0.4f) DigitalDown |= Buttons.LeftTrigger;
        if (state.Triggers.Right > 0.4f) DigitalDown |= Buttons.RightTrigger;
        left = Stick(state.ThumbSticks.Left);
        right = Stick(state.ThumbSticks.Right);
        Down = DigitalDown;
        foreach (Buttons direction in Directions)
            if (Tilt(direction) > 0.55f) Down |= direction;

        // Menu navigation always works, even while changing the gameplay bindings.
        int Held(Buttons button) => state.IsButtonDown(button) ? 1 : 0;
        menuMovement = new Vector2(Held(Buttons.DPadRight) - Held(Buttons.DPadLeft),
            Held(Buttons.DPadDown) - Held(Buttons.DPadUp));
        if (menuMovement == Vector2.Zero) menuMovement = left;
    }

    private static Vector2 Stick(Vector2 stick)
    {
        // Use a radial dead zone so a worn stick won't take over the mouse cursor.
        const float deadZone = 0.23f;
        float length = stick.Length();
        if (length <= deadZone) return Vector2.Zero;
        return new Vector2(stick.X, -stick.Y) / length * Math.Min(1, (length - deadZone) / (1 - deadZone));
    }

    public float Tilt(Buttons button) => button switch
    {
        Buttons.LeftThumbstickUp => -left.Y, Buttons.LeftThumbstickDown => left.Y,
        Buttons.LeftThumbstickLeft => -left.X, Buttons.LeftThumbstickRight => left.X,
        Buttons.RightThumbstickUp => -right.Y, Buttons.RightThumbstickDown => right.Y,
        Buttons.RightThumbstickLeft => -right.X, Buttons.RightThumbstickRight => right.X,
        _ => 0
    };

    public Buttons PressedSince(PadInput previous)
    {
        Buttons pressed = Down & ~previous.Down;
        foreach (Buttons button in Supported)
            if ((pressed & button) != 0) return button;
        return Buttons.None;
    }

    public bool Active => left != Vector2.Zero || right != Vector2.Zero || Down != Buttons.None;

    public static PadInput Poll(int? previousSlot, PadInput[] slots)
    {
        // Menus use one active pad. Local matches need every slot on the same frame.
        PadInput current = default;
        for (int i = 0; i < slots.Length; i++)
        {
            GamePadState state = GamePad.GetState(i, GamePadDeadZone.None);
            slots[i] = state.IsConnected ? new PadInput(state, i) : default;
            if (!current.Active && (slots[i].Active || i == previousSlot)) current = slots[i];
        }
        return current;
    }

    public bool MenuHeld(Keys key)
    {
        // Use the dominant axis so a diagonal tilt moves focus only once.
        bool horizontal = Math.Abs(menuMovement.X) > Math.Abs(menuMovement.Y);
        return key switch
        {
            Keys.Enter => (Down & Buttons.A) != 0,
            Keys.Escape => (Down & Buttons.B) != 0,
            Keys.Left => horizontal && menuMovement.X < -0.4f,
            Keys.Right => horizontal && menuMovement.X > 0.4f,
            Keys.Up => !horizontal && menuMovement.Y < -0.4f,
            Keys.Down => !horizontal && menuMovement.Y > 0.4f,
            _ => false
        };
    }
}

internal readonly struct GameplayPad
{
    public readonly Vector2 Movement;
    public readonly Point Step;
    public readonly bool Select, Cancel, Slow;
    public readonly int? Slot;

    public GameplayPad(PadInput pad, PadBindings bindings, int player = 0)
    {
        Slot = pad.Slot;
        Select = bindings.Held(pad.Down, PadAction.Select, player);
        Cancel = bindings.Held(pad.Down, PadAction.Cancel, player) || bindings.Held(pad.Down, PadAction.Pause, player);
        Slow = bindings.Held(pad.Down, PadAction.HalfSpeed, player);
        int Held(PadAction action) => bindings.Held(pad.DigitalDown, action, player) ? 1 : 0;
        Step = new Point(Held(PadAction.Right) - Held(PadAction.Left), Held(PadAction.Down) - Held(PadAction.Up));
        float Tilt(PadAction action) => Math.Max(0, bindings.Tilt(pad, action, player));
        Movement = Step != Point.Zero ? Vector2.Normalize(Step.ToVector2()) :
            new Vector2(Tilt(PadAction.Right) - Tilt(PadAction.Left), Tilt(PadAction.Down) - Tilt(PadAction.Up));
        if (Movement.LengthSquared() > 1) Movement = Vector2.Normalize(Movement);
    }

    public Point WheelDirection
    {
        get
        {
            if (Step != Point.Zero || Movement.LengthSquared() < 0.16f) return Point.Zero;
            // Divide the stick into eight equal sectors. Keep the choice on release.
            Vector2 direction = Vector2.Normalize(Movement);
            const float boundary = 0.38268343f; // sin(22.5 degrees)
            return new Point(Math.Abs(direction.X) > boundary ? Math.Sign(direction.X) : 0,
                Math.Abs(direction.Y) > boundary ? Math.Sign(direction.Y) : 0);
        }
    }
}
