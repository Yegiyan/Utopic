using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

internal sealed partial class MatchScreen
{
    private LocalPlayer[] players = [];
    private LocalPlayer[] islandPlayers = [];
    private LocalPlayer[] simulationPlayers = [];
    private LocalPlayer[] simulationIslands = [];
    private readonly BuildWheel[] extraWheels = new BuildWheel[GameBindings.PlayerCount - 1];
    public bool UsingKeyboardCursor => players[0].KeyboardActive;
    public bool BuildWheelOpen => Array.Exists(players, player => player.Wheel.IsOpen);
    private bool observerDetails;
    private Rectangle WheelBounds => new(4, 4, layoutWidth - 8, Height - 8);

    private void StartPlayers(MatchOptions options, ReplaySetup setup)
    {
        observerDetails = false;
        players = new LocalPlayer[options.InputCount];
        islandPlayers = new LocalPlayer[islands.Length];
        if (players.Length == 0)
        {
            // Bot-only local matches use the standard spectator controls.
            buildWheel?.Close();
            players = [new LocalPlayer(this, -1, buildWheel, null, MatchOptions.Keyboard)];
            return;
        }
        int next = 0;
        for (int i = 0; i < GameBindings.PlayerCount; i++)
        {
            if (!options.UsesControls(i)) continue;
            int island = Array.FindIndex(setup.Seats, seat => seat.Player == i);
            var wheel = i == 0 || pixel == null ? buildWheel : extraWheels[i - 1] ??= new BuildWheel(atlas, pixel, smallFont);
            wheel?.Close();
            var player = new LocalPlayer(this, island, wheel, options.Multiplayer ? i : null, options.Device(i));
            players[next++] = player;
            if (island >= 0) islandPlayers[island] = player;
            if (wheel != null && !options.AllowMouseInput) player.BeginKeyboardCursor(Vector2.Zero);
        }
    }

    public void BeginControllerCursor() => players[0].BeginKeyboardCursor(Vector2.Zero);

    public void CancelBuildDrag()
    {
        foreach (var player in players) player.CancelBuildDrag();
    }

    public bool CancelOpenWheels()
    {
        bool closed = false;
        foreach (var player in players)
            if (player.Wheel.IsOpen) closed |= player.CloseBuildWheel();
        return closed;
    }

    public void ReadInput(GameBindings bindings, KeyboardState keyboard, KeyboardState previous,
        MouseState mouse, MouseState lastMouse, Vector2 pointer, bool allowMouse, PadBindings controls,
        PadInput pad, PadInput lastPad, PadInput[] pads, PadInput[] lastPads)
    {
        foreach (var player in players)
        {
            int slot = player.Device;
            int profile = player.Column ?? 0;
            PadInput current = slot >= 0 ? pads[slot] : player.UseSharedPad ? pad : default;
            PadInput last = slot >= 0 ? lastPads[slot] : player.UseSharedPad ? lastPad : default;
            player.ReadInput(bindings, slot < 0 ? keyboard : default, slot < 0 ? previous : default,
                mouse, lastMouse, pointer, allowMouse, new GameplayPad(current, controls, profile),
                new GameplayPad(last, controls, profile));
        }
    }

    public void UpdatePointers(TimeSpan elapsed, TimeSpan now)
    {
        if (Finished) return;
        foreach (var player in players) player.UpdatePointer(elapsed, now);
    }

    public void SetPointers(Vector2? mouse, KeyboardState keyboard, GameBindings bindings, PadBindings controls,
        PadInput pad, PadInput[] pads, bool active)
    {
        observerDetails = false;
        foreach (var player in players)
        {
            player.Pointer = mouse.HasValue && player.KeyboardActive ? player.Cursor : mouse;
            player.Details = active && (player.Device >= 0
                ? controls.Held(pads[player.Device].Down, PadAction.Details, player.Column.Value)
                : bindings.Held(keyboard, GameAction.Details, player.Column, player.Device == MatchOptions.AnyInput) ||
                    (player.UseSharedPad && controls.Held(pad.Down, PadAction.Details, player.Column ?? 0)));
            if (player.Island < 0 && player.Details) observerDetails = true;
        }
        if (Finished && Array.Exists(players, player => player.Details)) players[0].Details = true;
    }

    public void DrawPointers(SpriteBatch batch, TimeSpan now, float renderScale)
    {
        if (Finished) return;
        foreach (var player in players)
        {
            player.DrawDockTooltip(batch);
            player.DrawBuildWheel(batch, now, renderScale);
        }
        foreach (var player in players)
            if (player.KeyboardActive && player.Pointer is Vector2 cursor)
                player.DrawKeyboardCursor(batch, cursor, renderScale);
    }

    // Each player owns the entire interaction, from pressing select through committing a purchase.
    private sealed class LocalPlayer(MatchScreen match, int island, BuildWheel wheel, int? column, int device)
    {
        public int Device { get; } = device;
        public bool UseSharedPad => Column == null || Device == MatchOptions.AnyInput;
        public int Island { get; } = island;
        public int? Column { get; } = column;
        public BuildWheel Wheel { get; } = wheel;
        public Settlement.Boat SelectedBoat;
        public Vector2 Cursor;
        public Vector2? Pointer;
        public bool Details;
        public bool KeyboardActive { get; private set; }
        public TimeSpan DockFlashStarted { get; private set; }
        private Settlement settlement => match.settlements[Island];
        private bool Observing => Island < 0;
        private Point? buildDragStart;
        private Rectangle buildSelection;
        private Vector2 movement;
        private float speedScale;
        private Point step;
        private bool down, wasDown, cancelWheel;
        private Vector2 mousePointer;
        private Vector2? previousBoatPosition;

        public void ReadInput(GameBindings bindings, KeyboardState keyboard, KeyboardState previous,
            MouseState mouse, MouseState lastMouse, Vector2 pointer, bool allowMouse, GameplayPad pad, GameplayPad lastPad)
        {
            bool Held(GameAction action) => bindings.Held(keyboard, action, Column, Device == MatchOptions.AnyInput);
            bool WasHeld(GameAction action) => bindings.Held(previous, action, Column, Device == MatchOptions.AnyInput);
            int Press(GameAction action) => Held(action) && !WasHeld(action) ? 1 : 0;
            int Axis(GameAction positive, GameAction negative) => (Held(positive) ? 1 : 0) - (Held(negative) ? 1 : 0);
            step = new Point(Press(GameAction.Right) - Press(GameAction.Left), Press(GameAction.Down) - Press(GameAction.Up));
            movement = new Vector2(Axis(GameAction.Right, GameAction.Left), Axis(GameAction.Down, GameAction.Up));
            speedScale = Held(GameAction.HalfSpeed) || pad.Slow ? 0.5f : 1f;
            if (pad.Movement != Vector2.Zero)
            {
                movement = pad.Movement;
                speedScale *= movement.Length();
            }
            down = Held(GameAction.Select) || pad.Select;
            wasDown = WasHeld(GameAction.Select) || lastPad.Select;
            if (lastPad.Select && lastPad.Slot != pad.Slot) CancelBuildDrag();
            previousBoatPosition = SelectedBoat?.Position;
            bool select = down && !wasDown;
            bool rightClicked = allowMouse && mouse.RightButton == ButtonState.Pressed && lastMouse.RightButton == ButtonState.Released;
            bool Pressed(Keys key) => keyboard.IsKeyDown(key) && previous.IsKeyUp(key);
            bool padCancel = pad.Cancel && !lastPad.Cancel;
            cancelWheel = rightClicked || padCancel || (Wheel.IsOpen && Press(GameAction.Pause) != 0);
            bool clearChoice = Wheel.IsOpen && Column is null or 0 && Pressed(Keys.D0);
            bool keyboardRequested = pad.Movement != Vector2.Zero || pad.Select ||
                (SelectedBoat == null && (step != Point.Zero || select || clearChoice));
            bool usingMouse = allowMouse && (mouse.LeftButton == ButtonState.Pressed || lastMouse.LeftButton == ButtonState.Pressed ||
                rightClicked || (!keyboardRequested && mouse.Position != lastMouse.Position));
            if (usingMouse && KeyboardActive)
            {
                KeyboardActive = false;
                CancelBuildDrag();
            }
            if (rightClicked || select || padCancel) SelectedBoat = null;
            if (!usingMouse && keyboardRequested && !KeyboardActive) BeginKeyboardCursor(pointer);
            if (KeyboardActive && clearChoice) Wheel.ClearKeyboardChoice();
            if (KeyboardActive && Wheel.IsOpen)
            {
                // Digital inputs step like arrow keys. The stick points directly at a choice.
                if (pad.Step != Point.Zero)
                    step = new Point(pad.Step.X == lastPad.Step.X ? 0 : pad.Step.X,
                        pad.Step.Y == lastPad.Step.Y ? 0 : pad.Step.Y);
                Point aim = pad.WheelDirection;
                if (aim != Point.Zero)
                {
                    Wheel.ClearKeyboardChoice();
                    step = aim;
                }
            }
            if (!KeyboardActive)
            {
                mousePointer = pointer;
                down = mouse.LeftButton == ButtonState.Pressed;
                wasDown = lastMouse.LeftButton == ButtonState.Pressed;
            }
        }

        public void Steer(float seconds) => match.SteerBoat(Island, SelectedBoat, movement, seconds * speedScale);

        public Helm CurrentHelm => SelectedBoat == null ? default :
            new Helm(settlement.Boats.IndexOf(SelectedBoat) + 1, movement, speedScale);

        private Order? pendingOrder;

        public Command TakeCommand(bool active)
        {
            bool moving = active && SelectedBoat != null && movement.LengthSquared() >= 1e-10f;
            // Share only whole map pixels. A selected boat already has a synchronized position.
            Vector2 pointer = KeyboardActive ? Cursor : mousePointer;
            Point? cursor = active && SelectedBoat == null && match.sea.Contains(pointer) ? pointer.ToPoint() : null;
            var command = new Command(Island, active ? SelectedBoat?.Id ?? 0 : 0,
                moving ? movement : Vector2.Zero, moving ? Math.Min(speedScale, 1) : 0, pendingOrder, cursor);
            pendingOrder = null;
            return command;
        }

        public void SetNetworkInput(Command command)
        {
            Pointer = command.Cursor?.ToVector2();
            SelectedBoat = command.Boat == 0 ? null : settlement.Boats.Find(b => b.Id == command.Boat);
            movement = command.Movement;
            speedScale = command.Speed;
        }

        public void RestoreHelm(Helm helm)
        {
            SelectedBoat = helm.Boat > 0 && helm.Boat <= settlement.Boats.Count ? settlement.Boats[helm.Boat - 1] : null;
            movement = helm.Movement;
            speedScale = helm.Speed;
        }

        public void UpdatePointer(TimeSpan elapsed, TimeSpan now)
        {
            if (cancelWheel)
            {
                CloseBuildWheel();
                return;
            }
            if (KeyboardActive)
            {
                if (previousBoatPosition is Vector2 position)
                {
                    Cursor = SelectedBoat?.Position ?? position;
                    return;
                }
                if (Wheel.IsOpen)
                {
                    if (step != Point.Zero) Wheel.MoveKeyboardChoice(step);
                }
                else
                {
                    if (movement != Vector2.Zero)
                        Cursor += Vector2.Normalize(movement) * (CursorSpeed * speedScale * (float)elapsed.TotalSeconds);
                    Rectangle map = match.sea;
                    Cursor = Vector2.Clamp(Cursor, map.Location.ToVector2(), new Vector2(map.Right - 1, map.Bottom - 1));
                }
            }

            Vector2 pointer = KeyboardActive ? Cursor : mousePointer;
            if (down && !wasDown) ClickIsland(pointer, now);
            else if (down) DragIsland(pointer);
            else if (wasDown) ReleaseIsland(pointer, now);
        }

        public void BeginKeyboardCursor(Vector2 pointer)
        {
            KeyboardActive = true;
            Wheel.ClearKeyboardChoice();
            if (Wheel.IsOpen && Wheel.Target is Point tile)
                Cursor = match.IslandCellCenter(Wheel.RebelIsland ?? Island, tile);
            else if (match.sea.Contains(pointer)) Cursor = pointer;
            else Cursor = Observing ? match.sea.Center.ToVector2() : match.IslandSpawnCenter(Island);
        }

        private Vector2 BuildWheelAnchor => Wheel.RebelIsland is int target && Wheel.Target is Point cell
            ? match.IslandCellCenter(target, cell)
            : match.origins[Island] +
                (buildSelection.Location.ToVector2() + buildSelection.Size.ToVector2() / 2) * match.TileSize;
        public bool IsSelectingBuildCells => buildDragStart.HasValue || (Wheel.IsOpen && !Wheel.RebelIsland.HasValue);
        private IEnumerable<Point> SelectedBuildCells() =>
            settlement.AvailableBuildCells(buildSelection, buildDragStart ?? Wheel.Target);

        public UnitKind? BuildPreview(TimeSpan now) =>
            Pointer is Vector2 cursor && Wheel.IsOpen && !Wheel.RebelIsland.HasValue
                ? Wheel.HoveredChoice(cursor, BuildWheelAnchor, match.WheelBounds, now, KeyboardActive)
                : null;

        public IEnumerable<(Point Cell, bool Affordable)> BuildCellPreview(UnitKind? preview)
        {
            // Crops set the minimum cost until the player points at a build option.
            int affordable = preview is UnitKind kind && Settlement.IsBoat(kind)
                ? int.MaxValue
                : Settlement.AffordableCount(preview ?? UnitKind.Crop, settlement.Gold);
            foreach (Point cell in SelectedBuildCells())
                yield return (cell, affordable-- > 0);
        }

        public bool CloseBuildWheel()
        {
            if (!Wheel.Close() && !buildDragStart.HasValue) return false;
            CancelBuildDrag();
            match.playSound?.Invoke(GameSound.Button);
            return true;
        }

        public void CancelBuildDrag() => buildDragStart = null;

        private void ClickIsland(Vector2 pointer, TimeSpan now)
        {
            if (Observing || match.Finished) return;
            if (KeyboardActive && Wheel.IsOpen && Wheel.Target is Point keyboardTarget)
            {
                Wheel.ConfirmKeyboardChoice(now, kind => Purchase(keyboardTarget, kind));
                return;
            }
            bool inSea = match.sea.Contains(pointer);
            bool overChoice = Wheel.IsOpen && Wheel.HoveredChoice(pointer, BuildWheelAnchor, match.WheelBounds, now).HasValue;
            if (inSea && !overChoice && (SelectBoat(pointer) || TryOpenRebelWheel(pointer, now))) return;
            if (Wheel.Target is { } target &&
                Wheel.Click(pointer, BuildWheelAnchor, match.WheelBounds, now,
                    kind => Purchase(target, kind))) return;
            if (!inSea) return;

            if (match.TryGetIslandCell(Island, pointer, out Point cell))
            {
                buildDragStart = cell;
                buildSelection = new Rectangle(cell.X, cell.Y, 1, 1);
                DockFlashStarted = now;
                match.playSound?.Invoke(GameSound.Button);
            }
        }

        private bool TryOpenRebelWheel(Vector2 pointer, TimeSpan now)
        {
            for (int i = 0; i < match.islands.Length; i++)
            {
                if (i == Island || match.settlements[i].Inactive || !match.TryGetIslandCell(i, pointer, out Point cell)) continue;
                Wheel.Open(cell, now, i);
                match.playSound?.Invoke(GameSound.Button);
                return true;
            }
            return false;
        }

        private void DragIsland(Vector2 pointer)
        {
            if (match.Finished || buildDragStart is not Point start) return;

            bool[,] grid = match.islands[Island].Buildable;
            Point end = match.GridCellAt(Island, pointer);
            end.X = Math.Clamp(end.X, 0, grid.GetLength(0) - 1);
            end.Y = Math.Clamp(end.Y, 0, grid.GetLength(1) - 1);
            buildSelection = new Rectangle(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                Math.Abs(end.X - start.X) + 1, Math.Abs(end.Y - start.Y) + 1);
        }

        private void ReleaseIsland(Vector2 pointer, TimeSpan now)
        {
            if (buildDragStart is not Point start) return;

            DragIsland(pointer);
            CancelBuildDrag();
            if (!match.Finished)
                Wheel.Open(start, now);
        }

        public void DrawBuildWheel(SpriteBatch batch, TimeSpan now, float renderScale)
        {
            if (!Wheel.Target.HasValue) return;
            int count = Wheel.RebelIsland.HasValue ? 1 : SelectedBuildCells().Count();
            Wheel.Draw(batch, BuildWheelAnchor, match.WheelBounds, Pointer, now, Island, count, settlement.Gold,
                renderScale, KeyboardActive);
        }

        public void DrawKeyboardCursor(SpriteBatch batch, Vector2 cursor, float renderScale)
        {
            if (match.Finished || SelectedBoat != null || Wheel.HasKeyboardChoice) return;
            match.DrawCursor(batch, cursor, Observing ? Color.White : IslandColor(Island), renderScale);
        }

        public void DrawDockTooltip(SpriteBatch batch)
        {
            if (Pointer is not Vector2 cursor) return;
            int island = DockAt(cursor, match.dockAreas);
            if (island < 0 || (island != Island && !Details && !Observing)) return;

            string label = island == Island && Column == null ? "YOUR HARBOR" : $"{match.settlements[island].Name}'S HARBOR";
            const int padding = 5, offset = 10;
            Vector2 textSize = match.smallFont.MeasureString(label);
            int width = (int)MathF.Ceiling(textSize.X) + 2 * padding;
            int height = (int)MathF.Ceiling(textSize.Y) + 2 * padding;
            int x = Math.Clamp((int)cursor.X + offset, match.sea.Left, match.sea.Right - width);
            int y = (int)cursor.Y - height - offset;
            if (y < match.sea.Top) y = (int)cursor.Y + offset;
            batch.Draw(match.pixel, new Rectangle(x, y, width, height), Background * 0.92f);
            batch.DrawString(match.smallFont, label, new Vector2(x + padding, y + padding), Color.White);
        }

        private string Purchase(Point cell, UnitKind kind)
        {
            var order = new Order(match.Recording.Frames - 1, Island, Wheel.RebelIsland ?? Island, cell, buildSelection, kind);
            if (match.Networked)
            {
                pendingOrder = order;
                return null;
            }
            string error = match.ApplyOrder(order);
            if (error == null) match.Recording.Orders.Add(order);
            return error;
        }

        private bool SelectBoat(Vector2 pointer)
        {
            var boat = settlement.Boats.FindLast(b => match.BoatBounds(b.Position, 2).Contains(pointer));
            if (boat == null) return false;

            SelectedBoat = boat;
            Wheel.Close();
            match.playSound?.Invoke(GameSound.Button);
            return true;
        }
    }
}
