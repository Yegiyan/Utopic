using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

public partial class Utopic : Game
{
    internal const string GameVersion = "2.0";

    private readonly GraphicsDeviceManager graphics;
    private SpriteBatch spriteBatch;
    private RenderTarget2D sceneTarget;
    private Color? titleBarColor;
    private bool centerOnStartup = OperatingSystem.IsWindows();
    private bool restoreFullscreen;
    private bool hasDrawn;
    private readonly GameSettings settings = GameSettings.Load();
    private bool volumeChanged;
    private RasterizerState mapScissor;
    private ClassicMap classicMap;
    private MatchScreen matchScreen;
    private MatchScreen lastMatchScreen;
    private MainMenu mainMenu;
    private GameAudio audio;
    private readonly MatchOptions localOptions = new(multiplayer: true);
    private readonly MatchOptions hostOptions = new(networkSetup: true);
    private MatchOptions matchOptions => configuringHost ? hostOptions : localOptions;
    private MatchResults matchResults;
    private Screen screen = Screen.Menu;
    private TimeSpan matchTime;
    private static readonly int[] SpeedSteps = [1, 2, 5, 10, 50];
    private int speedIndex = -1;
    private int DevSpeed => speedIndex < 0 ? 0 : SpeedSteps[speedIndex];
    private TimeSpan lastMatchTime;
    private TimeSpan matchFinishFade;
    private static readonly TimeSpan MatchFinishFadeDuration = TimeSpan.FromSeconds(5);
    private MenuAction guidePage = MenuAction.General;
    private int selected;
    private bool showKeyboardFocus;
    private int draggedSlider = -1;
    private int editedField = -1;
    private PadKeyboard padKeyboard;
    private int textCaret;
    private int textAnchor;
    private bool draggingText;
    private long caretBlinkStart;
    private const int MaxSeedLength = 16;
    private (int Index, int Direction, bool Mouse)? heldStepper;
    private (int Index, int Direction, TimeSpan Until)? triggerHighlight;
    private TimeSpan nextStep;
    private static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromMilliseconds(65);
    private KeyboardState previousKeyboard;
    private MouseState previousMouse;
    private PadInput pad, previousPad;
    private PadInput[] pads = new PadInput[GamePad.MaximumGamePadCount];
    private PadInput[] lastPads = new PadInput[GamePad.MaximumGamePadCount];
    private bool UsingKeyboardCursor => screen == Screen.Match && matchScreen.UsingKeyboardCursor && !matchScreen.Finished;

    public Utopic()
    {
        // DesktopVK can crash on its first clear if the window starts fullscreen.
        restoreFullscreen = settings.Fullscreen;
        graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = settings.WindowSize.X,
            PreferredBackBufferHeight = settings.WindowSize.Y,
            HardwareModeSwitch = false
        };
        Content.Dispose();
        Content = new EmbeddedContentManager(Services);
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "Utopic";
        Window.TextInput += OnTextInput;
    }

    protected override void LoadContent()
    {
        spriteBatch = new SpriteBatch(GraphicsDevice);
        mapScissor = new RasterizerState { ScissorTestEnable = true, CullMode = CullMode.None };
        var atlas = Content.Load<Texture2D>("assets/sprites");
        var largeFont = Content.Load<SpriteFont>("HudLarge");
        var smallFont = Content.Load<SpriteFont>("HudSmall");
        audio = new GameAudio(Content);
        settings.ApplyAudio(audio);
        classicMap = new ClassicMap();
        matchScreen = CreateMatchScreen();
        mainMenu = new MainMenu(atlas, classicMap, largeFont, smallFont, GraphicsDevice, settings);
    }

    private MatchScreen CreateMatchScreen(bool replay = false) => new(Content.Load<Texture2D>("assets/sprites"), classicMap,
        Content.Load<SpriteFont>("HudLarge"), Content.Load<SpriteFont>("HudSmall"),
        Content.Load<SpriteFont>("HudLabel"), GraphicsDevice, replay ? ReplaySound : audio.Play);

    protected override void UnloadContent()
    {
        network?.Dispose();
        // Give any outstanding UPnP cleanup a chance to finish before process exit.
        if (!InternetHosting.Stopped.IsCompleted)
            InternetHosting.Stopped.Wait(TimeSpan.FromSeconds(3));
        if (volumeChanged) SaveSettings();
        Window.TextInput -= OnTextInput;
        sceneTarget?.Dispose();
        mainMenu?.Dispose();
        matchScreen?.Dispose();
        lastMatchScreen?.Dispose();
        audio?.Dispose();
        spriteBatch?.Dispose();
        mapScissor?.Dispose();
        base.UnloadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        if (mainMenu.Updates.ReadyToRestart())
        {
            Exit();
            return;
        }

        // Wait for a windowed frame to finish before switching the native display.
        if (restoreFullscreen && hasDrawn && IsActive)
        {
            restoreFullscreen = false;
            if (!graphics.IsFullScreen) graphics.ToggleFullScreen();
        }

        // Wait for the native window and its final startup size before positioning it once.
        if (centerOnStartup && IsActive)
        {
            nint window = GetActiveWindow();
            if (window != 0)
            {
                centerOnStartup = false;
                if (!graphics.IsFullScreen) DisplayResolution.CenterWindow(window);
            }
        }

        (pads, lastPads) = (lastPads, pads);
        UpdateFrame(gameTime, IsActive, Keyboard.GetState(), Mouse.GetState(), PadInput.Poll(previousPad.Slot, pads));
        bool mouseVisible = !IsActive || !UsingKeyboardCursor;
        if (IsMouseVisible != mouseVisible) IsMouseVisible = mouseVisible;
        base.Update(gameTime);
    }

    private void UpdateFrame(GameTime gameTime, bool active, KeyboardState keyboard, MouseState mouse, PadInput input)
    {
        bool readingMatchInput = active && screen == Screen.Match;
        pad = input;
        bool gamePadBackPressed = screen != Screen.Match && pad.Back && !previousPad.Back;
        bool startPressed = pad.Start && !previousPad.Start;
        bool hadMenuFocus = showKeyboardFocus;
        if (active && pad.Active) showKeyboardFocus = true;
        if (MainMenu.UsesMenuControls(screen))
            mainMenu.AdvanceMenu(gameTime.ElapsedGameTime, active &&
                (mouse != previousMouse || keyboard != previousKeyboard || pad.Active), MainMenu.IsDetailPage(screen));

        if (screen == Screen.MatchResults)
            matchResults.Advance(gameTime.ElapsedGameTime);

        if (screen == Screen.Match && network == null)
            matchScreen.UpdateRebelFlashes(gameTime.ElapsedGameTime);

        if (!active || (heldStepper is { Mouse: true } && mouse.LeftButton == ButtonState.Released))
            heldStepper = null;
        if (!active || mouse.LeftButton == ButtonState.Released)
        {
            if (active && screen == Screen.Settings && draggedSlider >= 0)
                audio.Play(GameSound.Button);
            draggedSlider = -1;
            draggingText = false;
        }

        if (screen == Screen.Match && matchScreen.Finished)
        {
            matchFinishFade += gameTime.ElapsedGameTime;
            if (matchFinishFade >= MatchFinishFadeDuration)
                ShowCompletedMatch();
        }
        else if (active && mainMenu.CapturingInput)
        {
            bool clicked = mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released;
            if (clicked || (keyboard.IsKeyDown(Keys.Escape) && previousKeyboard.IsKeyUp(Keys.Escape)))
                mainMenu.EndBinding();
            else if (mainMenu.EditingController)
            {
                Buttons button = pad.PressedSince(previousPad);
                if (button != Buttons.None)
                {
                    mainMenu.BindButton(button);
                    audio.Play(GameSound.Button);
                }
                else mainMenu.AdvanceCapture(gameTime.ElapsedGameTime);
            }
            else if (gamePadBackPressed || Pressed(keyboard, Keys.Escape))
                mainMenu.EndBinding();
            else
            {
                foreach (Keys key in keyboard.GetPressedKeys())
                {
                    if (previousKeyboard.IsKeyDown(key) || key == Keys.None) continue;
                    mainMenu.EndBinding(key);
                    audio.Play(GameSound.Button);
                    break;
                }
            }
        }
        else if (active)
        {
            if (screen == Screen.Match ? ActionPressed(keyboard, GameAction.Fullscreen) || PadPressed(PadAction.Fullscreen)
                : Pressed(keyboard, Keys.F11))
            {
                ToggleFullscreen();
                audio.Play(GameSound.Button);
            }

            // While a wheel is open, each player handles their own cancel key.
            bool menuCancel = screen != Screen.Match && MenuPressed(Keys.Escape);
            bool backPressed = screen == Screen.Match
                ? !matchScreen.BuildWheelOpen && (PadPressed(PadAction.Pause) || ActionPressed(keyboard, GameAction.Pause))
                : KeyboardPressed(keyboard, Keys.Escape) || menuCancel;
            if (screen == Screen.Match && network == null && matchOptions.Multiplayer && ControllerDisconnected())
            {
                matchScreen.CancelBuildDrag();
                Show(Screen.Paused);
                showKeyboardFocus = true;
            }
            else if (gamePadBackPressed || backPressed || (startPressed && screen == Screen.Paused))
            {
                if (screen == Screen.Setup && mainMenu.PlayerListOpen) mainMenu.ClosePlayerList();
                // B can confirm Back only if it was already highlighted before this press.
                else if (menuCancel && !gamePadBackPressed && editedField < 0 && SetupBackIndex is int back &&
                    (!hadMenuFocus || selected != back))
                {
                    selected = back;
                    heldStepper = null;
                    draggedSlider = -1;
                    audio.Play(GameSound.Button);
                }
                else HandleBack(gamePadBackPressed);
            }
            else if (startPressed && screen == Screen.Setup && editedField < 0 && !mainMenu.PlayerListOpen)
            {
                selected = MainMenu.StartIndex;
                ActivateSetupAction();
            }
            else
            {
                Vector2 pointer = GetLayoutPointer(mouse, out int width);
                if (screen == Screen.Match)
                    UpdateMatch(gameTime.ElapsedGameTime, keyboard, mouse, pointer, width);
                else
                    UpdateMenu(keyboard, mouse, width, pointer, gameTime.TotalGameTime);
            }
        }
        else if (screen == Screen.Match)
        {
            matchScreen.CancelBuildDrag();
            if (network == null) AdvanceMatch(gameTime.ElapsedGameTime, 0);
        }

        if (network != null) UpdateNetwork(readingMatchInput);
        if (screen == Screen.Match)
        {
            if (network == null) matchScreen.UpdateGoldCounters(gameTime.ElapsedGameTime);
            if (matchScreen.Finished && recordedSetup != null)
            {
                // Commit the result immediately, even if the game closes during the fade.
                matchResults = new MatchResults();
                var header = matchScreen.LoadResults(matchResults, recordedSetup);
                history.Add(header, matchScreen.Recording);
                recordedSetup = null;
            }
        }

        // Save once when a slider drag or held adjustment finishes.
        if (volumeChanged && (screen != Screen.Settings || draggedSlider < 0 && heldStepper == null))
            SaveSettings();

        // Keep short taps visible, but never carry a held trigger onto a different control.
        if (triggerHighlight is { } highlight && (!active || !showKeyboardFocus || selected != highlight.Index ||
            gameTime.TotalGameTime >= highlight.Until && pad.TriggerAdjustment != highlight.Direction))
            triggerHighlight = null;

        previousKeyboard = keyboard;
        previousMouse = mouse;
        previousPad = pad;
    }

    private void ShowCompletedMatch()
    {
        CloseNetwork();
        var nextMatchScreen = CreateMatchScreen();
        lastMatchScreen?.Dispose();
        lastMatchScreen = matchScreen;
        lastMatchTime = matchTime;
        matchScreen = nextMatchScreen;
        historySelection = -1;
        Show(Screen.MatchResults);
    }

    private int? SetupBackIndex => screen switch
    {
        Screen.Setup => MainMenu.BackIndex,
        Screen.BotOptions => MainMenu.BotBackIndex(matchOptions),
        Screen.Mutators => matchOptions.Mutators.Length,
        Screen.Network => MainMenu.NetworkBack,
        _ => null
    };

    private void HandleBack(bool gamePadBackPressed)
    {
        if (mainMenu.ResolutionOpen)
        {
            mainMenu.CloseResolutions();
            audio.Play(GameSound.Button);
            return;
        }
        switch (screen)
        {
            case Screen.Setup when editedField >= 0:
            case Screen.Network when editedField >= 0:
            case Screen.BotOptions when editedField >= 0:
                EndTextEdit();
                showKeyboardFocus = true;
                break;
            case Screen.Menu:
                if (mainMenu.Updates.Busy)
                    mainMenu.Updates.Cancel();
                else if (gamePadBackPressed)
                    Exit();
                return;
            case Screen.Mutators:
            case Screen.BotOptions:
                ReturnToSetup();
                return;
            case Screen.Match when matchScreen.CancelOpenWheels():
                return;
            case Screen.Match:
                matchScreen.CancelBuildDrag();
                Show(Screen.Paused);
                break;
            case Screen.Paused:
                Show(Screen.Match);
                break;
            case Screen.FinalMap:
                Show(Screen.MatchResults);
                break;
            case Screen.MatchResults when !gamePadBackPressed && matchResults.IsAnimating:
                matchResults.ShowCompleted();
                break;
            case Screen.MatchResults when historySelection >= 0:
            case Screen.Replay:
                ReturnToHistory();
                break;
            case Screen.MatchHistory when confirmingDelete:
                CancelHistoryDelete();
                break;
            case Screen.MatchHistory when showHistoryMutators:
                showHistoryMutators = false;
                break;
            case Screen.Lobby:
                LeaveLobby();
                break;
            case Screen.Setup when configuringHost:
                OpenNetworkMenu();
                break;
            case Screen.Network:
            case Screen.Setup:
                Show(Screen.Play);
                break;
            case Screen.Play:
            case Screen.About:
            case Screen.Settings:
            case Screen.HowToPlay:
            case Screen.MatchResults:
                Show(mainMenu.MenuRoot);
                break;
            default:
                Show(Screen.Menu);
                break;
        }
        audio.Play(GameSound.Button);
    }

    private void UpdateDevControls(KeyboardState keyboard)
    {
        if (ActionPressed(keyboard, GameAction.DevMode) || PadPressed(PadAction.DevMode))
            speedIndex = speedIndex < 0 ? 0 : -1;
        if (speedIndex < 0 || matchScreen.BuildWheelOpen) return;

        int change = (ActionPressed(keyboard, GameAction.SpeedUp) || PadPressed(PadAction.SpeedUp) ? 1 : 0)
            - (ActionPressed(keyboard, GameAction.SpeedDown) || PadPressed(PadAction.SpeedDown) ? 1 : 0);
        speedIndex = Math.Clamp(speedIndex + change, 0, SpeedSteps.Length - 1);
    }

    private void UpdateMatch(TimeSpan elapsed, KeyboardState keyboard, MouseState mouse, Vector2 pointer, int width)
    {
        if (network == null) UpdateDevControls(keyboard);
        matchScreen.ReadInput(Bindings, keyboard, previousKeyboard, mouse, previousMouse, pointer,
            network?.Room.AllowMouseInput ?? matchOptions.AllowMouseInput, ControllerBindings, pad, previousPad, pads, lastPads);
        if (network == null) AdvanceMatch(elapsed, width);
        if (width > 0) matchScreen.UpdatePointers(elapsed, matchTime);
        else matchScreen.CancelBuildDrag();
    }

    private void AdvanceMatch(TimeSpan elapsed, int width)
    {
        matchTime += elapsed;
        // Keep UI timing real-time and preserve normal collision and AI steps.
        int steps = Math.Max(1, DevSpeed);
        matchScreen.RecordStep(elapsed, width, steps);
        for (int i = 0; i < steps && !matchScreen.Finished; i++)
            matchScreen.Update(elapsed, width);
    }

    private void UpdateMenu(KeyboardState keyboard, MouseState mouse, int width, Vector2 pointer, TimeSpan now)
    {
        bool clicked = mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released;
        bool moved = mouse.Position != previousMouse.Position;
        if (moved || clicked) showKeyboardFocus = false;
        if (clicked) heldStepper = null;
        if (mainMenu.Updates.Busy)
        {
            // Stay on the home screen until the player cancels or the game restarts.
            if (Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space) ||
                clicked && mainMenu.HitTest(screen, width, pointer) == selected)
                mainMenu.Updates.Cancel();
            return;
        }
        if (screen == Screen.MatchHistory)
        {
            UpdateHistory(keyboard, width, pointer, clicked);
            return;
        }
        if (screen == Screen.Replay)
        {
            UpdateReplay(keyboard, width, pointer, clicked);
            return;
        }
        if (editedField >= 0 && UpdateTextEdit(keyboard, width, pointer, clicked, ref moved)) return;
        if (screen is Screen.Network or Screen.Lobby)
        {
            UpdateNetworkMenu(keyboard, width, pointer, clicked, moved);
            return;
        }
        if (screen == Screen.Setup)
        {
            UpdateSetup(keyboard, width, pointer, clicked, moved, now);
            return;
        }
        if (screen == Screen.BotOptions)
        {
            UpdateBotOptions(keyboard, width, pointer, clicked, moved, now);
            return;
        }
        if (screen == Screen.Mutators)
        {
            UpdateMutators(keyboard, width, pointer, clicked, moved);
            return;
        }

        if (screen == Screen.MatchResults && matchResults.ButtonsOpacity <= 0) return;
        if (screen == mainMenu.MenuRoot && mainMenu.MenuButtonsHidden) return;

        ReadOnlySpan<MenuAction> actions = mainMenu.Actions(screen);
        int tab = pad.TabPressedSince(previousPad);
        if (screen == Screen.Settings && tab != 0)
        {
            mainMenu.CloseResolutions();
            heldStepper = null;
            draggedSlider = -1;
            selected = mainMenu.CycleSettingsTab(tab);
            showKeyboardFocus = true;
            Activate(actions[selected]);
            return;
        }
        if (mainMenu.ResolutionOpen)
        {
            bool overOption = (moved || clicked) && mainMenu.HoverResolution(width, pointer);
            if (clicked && !overOption)
            {
                mainMenu.CloseResolutions();
                if (mainMenu.HitTest(screen, width, pointer) == selected) return;
            }
            else
            {
                int step = MenuDirection(keyboard);
                if (step == 0 && pad.TriggerAdjustment != previousPad.TriggerAdjustment)
                    step = pad.TriggerAdjustment;
                if (step != 0) mainMenu.MoveResolution(step);
                if (clicked || Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space))
                {
                    ApplyResolution(mainMenu.HighlightedResolution);
                    mainMenu.CloseResolutions();
                    audio.Play(GameSound.Button);
                }
                return;
            }
        }
        if (screen == Screen.Settings && draggedSlider >= 0 && MainMenu.VolumeControl(actions[draggedSlider]) is { } dragged)
        {
            if (width > 0)
                SetVolume(dragged.Channel, mainMenu.VolumeAt(width, draggedSlider, pointer.X));
            return;
        }

        int hovered = mainMenu.HitTest(screen, width, pointer);
        if (hovered >= 0 && clicked)
        {
            selected = hovered;
            if (MainMenu.VolumeControl(actions[hovered]) is { } control)
            {
                if (mainMenu.IsVolumeTrackHovered(width, hovered, pointer))
                {
                    draggedSlider = hovered;
                    SetVolume(control.Channel, mainMenu.VolumeAt(width, hovered, pointer.X));
                }
            }
            else
                Activate(actions[hovered]);
            return;
        }

        if (hovered >= 0 && moved)
            selected = hovered;

        if (actions[selected] is MenuAction.Keyboard or MenuAction.Controller or MenuAction.ControlPlayer)
        {
            int direction = Pressed(keyboard, Keys.Left, Keys.A) ? -1 : Pressed(keyboard, Keys.Right, Keys.D) ? 1 : 0;
            if (direction != 0)
            {
                selected = mainMenu.CycleControlTab(selected, direction);
                showKeyboardFocus = true;
                Activate(actions[selected]);
                return;
            }
        }
        if (actions[selected] == MenuAction.BindKey)
        {
            int slot = selected - mainMenu.FirstBindingIndex;
            if (mainMenu.EditingController &&
                (Pressed(keyboard, Keys.Delete) || pad.PressedSince(previousPad) == Buttons.X))
            {
                mainMenu.BeginBinding(selected);
                mainMenu.BindButton(Buttons.None);
                return;
            }
            if (!mainMenu.EditingController && Pressed(keyboard, Keys.Delete))
            {
                mainMenu.BeginBinding(selected);
                mainMenu.EndBinding(Keys.None);
                return;
            }
            if (Pressed(keyboard, Keys.Left, Keys.A) || Pressed(keyboard, Keys.Right, Keys.D))
            {
                selected += slot % 2 == 0 ? 1 : -1;
                showKeyboardFocus = true;
                return;
            }
        }
        if (screen == Screen.MatchResults && PadStep.X != 0)
        {
            // The results buttons form one row, with Back to the left of the metrics.
            selected = (selected + PadStep.X + actions.Length) % actions.Length;
            showKeyboardFocus = true;
            if (actions[selected] is not (MenuAction.Back or MenuAction.ViewMap)) Activate(actions[selected]);
            return;
        }
        if (actions[selected] is MenuAction.Video or MenuAction.Audio or MenuAction.Controls ||
            screen is Screen.HowToPlay or Screen.MatchResults && actions[selected] is not (MenuAction.Back or MenuAction.ViewMap))
        {
            int direction = Pressed(keyboard, Keys.Left, Keys.A) ? -1 : Pressed(keyboard, Keys.Right, Keys.D) ? 1 : 0;
            if (direction != 0)
            {
                int pageCount = screen == Screen.HowToPlay ? actions.Length - 1 : 3;
                selected = (selected + pageCount + direction) % pageCount;
                showKeyboardFocus = true;
                Activate(actions[selected]);
                return;
            }
        }
        MoveSelection(keyboard, actions.Length, width);
        if (MainMenu.VolumeControl(actions[selected]) is { } focusedVolume)
            UpdateStepper(keyboard, now, focusedVolume.Channel);
        else if (Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space))
            Activate(actions[selected]);
    }

    private Vector2 GetLayoutPointer(MouseState mouse, out int width)
    {
        DisplayLayout layout = GetLayout();
        width = layout.Width;
        return GetLayoutPointer(mouse, layout);
    }

    private Vector2 GetLayoutPointer(MouseState mouse, DisplayLayout layout)
    {
        Rectangle client = Window.ClientBounds;
        if (layout.Scale <= 0 || client.Width <= 0 || client.Height <= 0)
            return new Vector2(-1000, -1000);

        var display = GraphicsDevice.PresentationParameters;
        float px = (float)mouse.X * display.BackBufferWidth / client.Width;
        float py = (float)mouse.Y * display.BackBufferHeight / client.Height;
        return layout.ToLayout(new Vector2(px, py));
    }

    private bool UpdateTextEdit(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, ref bool moved)
    {
        if (draggingText)
        {
            if (width > 0)
            {
                textCaret = mainMenu.TextCaretAt(screen, width, editedField, EditedText, pointer.X);
                caretBlinkStart = Stopwatch.GetTimestamp();
            }
            return true;
        }

        if (clicked)
        {
            if (padKeyboard == null) return false;
            var panel = MainMenu.PadKeyboardBounds(screen, width, editedField, matchOptions, padKeyboard);
            padKeyboard = null;
            return panel.Contains(pointer); // Consume clicks over controls hidden by the panel.
        }

        if (!pad.Slot.HasValue || (keyboard != previousKeyboard && keyboard != default))
            padKeyboard = null;
        else if (padKeyboard != null)
        {
            UpdatePadKeyboard();
            return true;
        }
        else if (MenuPressed(Keys.Enter) || PadStep != Point.Zero)
        {
            padKeyboard = new PadKeyboard(screen, editedField);
            showKeyboardFocus = true;
            return true;
        }

        if (KeyboardPressed(keyboard, Keys.Enter) || KeyboardPressed(keyboard, Keys.Tab))
            FinishTextEdit(KeyboardPressed(keyboard, Keys.Tab));
        else if (KeyboardPressed(keyboard, Keys.Up) || KeyboardPressed(keyboard, Keys.Down))
        {
            EndTextEdit();
            moved = false;
            return false;
        }
        else UpdateTextCaret(keyboard);
        return true;
    }

    private void ClickTextField(KeyboardState keyboard, int width, Vector2 pointer)
    {
        bool extend = editedField == selected && ShiftHeld(keyboard);
        if (editedField != selected) BeginTextEdit(selected);
        textCaret = mainMenu.TextCaretAt(screen, width, editedField, EditedText, pointer.X);
        if (!extend) textAnchor = textCaret;
        caretBlinkStart = Stopwatch.GetTimestamp();
        draggingText = true;
    }

    private void UpdateSetup(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, bool moved, TimeSpan now)
    {
        if (draggedSlider >= 0)
        {
            if (width > 0 && !matchOptions.UsesClassicIslands)
                matchOptions.IslandShape.SetPosition(draggedSlider, MainMenu.SliderPosition(width, draggedSlider, pointer.X));
            return;
        }

        if (mainMenu.PlayerListOpen)
        {
            int step = MenuDirection(keyboard);
            if (step != 0) showKeyboardFocus = true;
            mainMenu.UpdatePlayerList(width, pointer, moved, clicked, step,
                Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space), matchOptions);
            if (!mainMenu.PlayerListOpen) audio.Play(GameSound.Button);
            return;
        }

        var (hovered, direction) = MainMenu.HitTestSetup(width, pointer, matchOptions);
        if (heldStepper is { Mouse: true } && heldStepper != (hovered, direction, true))
            heldStepper = null;

        if (hovered >= 0 && (moved || clicked))
            selected = hovered;

        if (hovered >= 0 && clicked)
        {
            if (selected == MainMenu.SeedIndex || selected == MainMenu.PlayerNameIndex || MainMenu.LocalName(selected))
            {
                ClickTextField(keyboard, width, pointer);
                audio.Play(GameSound.Button);
                return;
            }

            EndTextEdit();
            if (selected >= MainMenu.FirstLocalField)
                ChangeLocalInput(direction);
            else if (selected < MatchOptions.Count)
            {
                if (direction != 0)
                    BeginStep(direction, now, mouse: true);
            }
            else if (selected < MatchOptions.TotalCount)
            {
                int slider = selected - MatchOptions.Count;
                if (MainMenu.IsSliderTrackHovered(width, slider, pointer))
                {
                    draggedSlider = slider;
                    matchOptions.IslandShape.SetPosition(slider, MainMenu.SliderPosition(width, slider, pointer.X));
                    audio.Play(GameSound.Button);
                }
            }
            else
                ActivateSetupAction();
            return;
        }

        if (clicked)
            EndTextEdit();

        if (heldStepper is { Mouse: true })
        {
            RepeatStep(now);
            return;
        }

        MoveSelection(keyboard, MainMenu.StartIndex + 1, width);
        if (selected >= MainMenu.FirstLocalField)
        {
            bool confirm = KeyboardConfirm(keyboard) || MenuPressed(Keys.Enter) &&
                (MainMenu.LocalFace(selected) || MainMenu.LocalName(selected) || MainMenu.LocalDropdown(selected));
            int change = AdjustmentPressed(keyboard);
            if (MainMenu.LocalName(selected))
            {
                if (confirm) BeginTextEdit(selected);
            }
            else if (change != 0)
            {
                ChangeLocalInput(change);
                HighlightTriggerStep(change, now);
            }
            else if (confirm) ChangeLocalInput(1);
        }
        else if (selected < MatchOptions.TotalCount)
            UpdateStepper(keyboard, now);
        else if (Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space) ||
            selected == MainMenu.MouseInputIndex && AdjustmentPressed(keyboard) != 0)
            ActivateSetupAction();
    }

    private void ChangeLocalInput(int direction)
    {
        int player = MainMenu.LocalPlayerIndex(selected);
        if (MainMenu.LocalFace(selected))
        {
            matchOptions.CycleRole(player, direction);
            int slot = matchOptions.Device(player);
            if (slot >= 0 && !pads[slot].Slot.HasValue)
            {
                int connected = Array.FindIndex(pads, pad => pad.Slot is int id && matchOptions.DeviceAvailable(player, id));
                if (connected >= 0) matchOptions.SetDevice(player, connected);
            }
        }
        else if (MainMenu.LocalDropdown(selected))
            mainMenu.OpenPlayerList(player, matchOptions, pads);
        else matchOptions.CycleIsland(player, direction);
        audio.Play(GameSound.Button);
    }

    private void ActivateSetupAction()
    {
        if (selected == MainMenu.StartIndex && mainMenu.InputProblem(matchOptions, pads) != null)
        {
            audio.Play(GameSound.Error);
            return;
        }
        if (selected == MainMenu.MouseInputIndex)
            matchOptions.AllowMouseInput = !matchOptions.AllowMouseInput;
        else if (selected == MainMenu.MutatorsIndex)
        {
            bool keyboardFocus = showKeyboardFocus;
            Show(Screen.Mutators);
            showKeyboardFocus = keyboardFocus;
        }
        else if (selected == MainMenu.SeedIndex || selected == MainMenu.PlayerNameIndex)
            BeginTextEdit(selected);
        else if (selected == MainMenu.GenerateIndex)
            matchOptions.GenerateIslands();
        else if (selected >= MainMenu.ClassicIndex && selected < MainMenu.BackIndex)
        {
            matchOptions.ActivateClassicButton(selected - MainMenu.ClassicIndex);
            selected = matchOptions.ClassicButtonCount > 0 ? MainMenu.ClassicIndex : MainMenu.GenerateIndex;
        }
        else if (selected == MainMenu.BotOptionsIndex)
            Show(Screen.BotOptions);
        else if (configuringHost && selected == MainMenu.BackIndex)
            OpenNetworkMenu();
        else if (configuringHost)
            OpenLobby();
        else
            Show(selected == MainMenu.BackIndex ? Screen.Play : Screen.Match);
        audio.Play(GameSound.Button);
    }

    private void UpdateMutators(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, bool moved)
    {
        int back = matchOptions.Mutators.Length;
        int hovered = MainMenu.HitTestMutators(width, pointer, back);
        if (hovered >= 0 && (clicked || moved)) selected = hovered;
        if (clicked && hovered < 0) return;
        const int split = MatchOptions.HelpfulCount;
        if (!clicked)
        {
            int before = selected;
            if (Pressed(keyboard, Keys.Left, Keys.A) && selected >= split && selected < back)
                selected -= split;
            else if (Pressed(keyboard, Keys.Right, Keys.D) && selected < split)
                selected = Math.Min(back - 1, split + selected);
            else if (Pressed(keyboard, Keys.Up, Keys.W))
                selected = selected == 0 || selected == split ? back : selected - 1;
            else if (Pressed(keyboard, Keys.Down, Keys.S))
                selected = selected == split - 1 ? back : (selected + 1) % (back + 1);
            if (before != selected) showKeyboardFocus = true;
        }

        bool activate = clicked || Pressed(keyboard, Keys.Enter) || Pressed(keyboard, Keys.Space);
        if (selected == back)
        {
            if (activate) ReturnToSetup();
            return;
        }

        MatchOptions.Mutator mutator = matchOptions.Mutators[selected];
        if (!activate) return;
        mutator.Enabled = !mutator.Enabled;
        audio.Play(GameSound.Button);
    }

    private void UpdateBotOptions(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, bool moved, TimeSpan now)
    {
        var (row, direction) = MainMenu.HitTestBots(width, pointer, matchOptions);
        if (row >= 0 && (moved || clicked)) selected = row;
        int back = MainMenu.BotBackIndex(matchOptions);
        if (clicked)
        {
            if (!MainMenu.IsBotSeed(row, matchOptions)) EndTextEdit();
            if (row < 0) return;
        }
        else
        {
            MoveSelection(keyboard, back + 1, width);
            if (selected == back || MainMenu.IsBotSeed(selected, matchOptions))
            {
                if (!KeyboardConfirm(keyboard) && !MenuPressed(Keys.Enter)) return;
            }
            else
            {
                direction = AdjustmentPressed(keyboard);
                if (direction == 0 && KeyboardConfirm(keyboard)) direction = 1;
                if (direction == 0) return;
                HighlightTriggerStep(direction, now);
            }
        }
        if (selected == back)
        {
            ReturnToSetup();
            return;
        }
        if (MainMenu.IsBotSeed(selected, matchOptions))
        {
            if (clicked) ClickTextField(keyboard, width, pointer);
            else BeginTextEdit(selected);
        }
        else if (selected == MainMenu.BotPaceIndex(matchOptions)) matchOptions.CyclePace(direction);
        else matchOptions.CycleStrategy(matchOptions.BotIsland(selected / MainMenu.BotFieldsPerRow(matchOptions)), direction);
        audio.Play(GameSound.Button);
    }

    private void ReturnToSetup()
    {
        int origin = screen == Screen.Mutators ? MainMenu.MutatorsIndex : MainMenu.BotOptionsIndex;
        Show(Screen.Setup);
        selected = origin;
        showKeyboardFocus = true;
        audio.Play(GameSound.Button);
    }

    private int EditedPlayer => MainMenu.LocalName(editedField) ? MainMenu.LocalPlayerIndex(editedField) : 0;
    private int EditedBotIsland => matchOptions.BotIsland(editedField / MainMenu.BotFieldsPerRow(matchOptions));
    private string EditedText => screen == Screen.Network ? NetworkText(editedField) :
        screen == Screen.BotOptions ? matchOptions.BotSeed(EditedBotIsland) :
        editedField == MainMenu.SeedIndex ? matchOptions.Seed : matchOptions.PlayerName(EditedPlayer);
    private bool TextCaretVisible => draggingText ||
        Stopwatch.GetElapsedTime(caretBlinkStart).TotalMilliseconds % 1000 < 500;

    private void BeginTextEdit(int field)
    {
        editedField = field;
        padKeyboard = MenuPressed(Keys.Enter) ? new PadKeyboard(screen, field) : null;
        if (screen == Screen.Setup && field == MainMenu.SeedIndex)
            matchOptions.BeginMapSeedEdit();
        textCaret = textAnchor = EditedText.Length;
        caretBlinkStart = Stopwatch.GetTimestamp();
    }

    private void EndTextEdit()
    {
        editedField = -1;
        draggingText = false;
        padKeyboard = null;
    }

    private void FinishTextEdit(bool tab = false)
    {
        selected = screen == Screen.Network ? NextNetworkField(tab) :
            screen == Screen.BotOptions ? editedField + MainMenu.BotFieldsPerRow(matchOptions) :
            MainMenu.LocalName(editedField) ? MainMenu.NextSetupIndex(editedField, 1, matchOptions) :
            editedField == MainMenu.SeedIndex && tab ? MainMenu.GenerateIndex : MainMenu.StartIndex;
        EndTextEdit();
        showKeyboardFocus = true;
    }

    private void UpdatePadKeyboard()
    {
        showKeyboardFocus = true;
        if (PadStep != Point.Zero) padKeyboard.Move(PadStep);
        Buttons pressed = pad.Down & ~previousPad.Down;
        string key = (pressed & Buttons.Start) != 0 ? PadKeyboard.Done :
            (pressed & Buttons.X) != 0 ? PadKeyboard.Delete :
            (pressed & Buttons.A) != 0 ? padKeyboard.Selected : null;
        if (key == null) return;

        int start = Math.Min(textCaret, textAnchor), end = Math.Max(textCaret, textAnchor);
        switch (key)
        {
            case PadKeyboard.Done: FinishTextEdit(); break;
            case PadKeyboard.Shift: padKeyboard.ToggleCase(); break;
            case PadKeyboard.Clear: ReplaceText(0, EditedText.Length, ""); break;
            case PadKeyboard.Delete: Backspace(start, end); break;
            default: InsertText(key == PadKeyboard.Space ? " " : key, start, end); break;
        }
        audio.Play(GameSound.Button);
    }

    private void UpdateTextCaret(KeyboardState keyboard)
    {
        string text = EditedText;
        int start = Math.Min(textCaret, textAnchor);
        int end = Math.Max(textCaret, textAnchor);
        if (ClipboardModifierHeld(keyboard))
        {
            if (Pressed(keyboard, Keys.A))
            {
                textAnchor = 0;
                textCaret = text.Length;
                caretBlinkStart = Stopwatch.GetTimestamp();
            }
            else if (Pressed(keyboard, Keys.C) && start != end)
                ClipboardText.Write(text[start..end]);
            else if (Pressed(keyboard, Keys.X) && start != end && ClipboardText.Write(text[start..end]))
                ReplaceText(start, end, "");
            else if (Pressed(keyboard, Keys.V) && ClipboardText.Read() is string pasted)
                InsertText(pasted, start, end);
            return;
        }

        bool extend = ShiftHeld(keyboard);
        if (Pressed(keyboard, Keys.Delete))
        {
            if (start == end) end = Math.Min(text.Length, end + 1);
            ReplaceText(start, end, "");
            return;
        }

        if (Pressed(keyboard, Keys.Left))
            textCaret = !extend && start != end ? start : Math.Max(0, textCaret - 1);
        else if (Pressed(keyboard, Keys.Right))
            textCaret = !extend && start != end ? end : Math.Min(text.Length, textCaret + 1);
        else if (Pressed(keyboard, Keys.Home))
            textCaret = 0;
        else if (Pressed(keyboard, Keys.End))
            textCaret = text.Length;
        else
            return;

        if (!extend) textAnchor = textCaret;
        caretBlinkStart = Stopwatch.GetTimestamp();
    }

    private static bool ShiftHeld(KeyboardState keyboard) =>
        keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);

    private static bool ControlHeld(KeyboardState keyboard) =>
        keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);

    private static bool ClipboardModifierHeld(KeyboardState keyboard) =>
        ControlHeld(keyboard) ||
        (OperatingSystem.IsMacOS() && (keyboard.IsKeyDown(Keys.LeftWindows) || keyboard.IsKeyDown(Keys.RightWindows)));

    private void InsertText(string text, int start, int end)
    {
        if (screen == Screen.Network && editedField != MainMenu.NetworkName && PasteInvite(text)) return;
        bool botSeed = screen == Screen.BotOptions;
        int limit = screen == Screen.Network ? NetworkTextLimit(editedField) :
            botSeed ? 3 : editedField == MainMenu.SeedIndex ? MaxSeedLength : MatchOptions.MaxPlayerNameLength;
        int capacity = limit - EditedText.Length + end - start;
        Span<char> characters = stackalloc char[limit];
        int length = 0;
        foreach (char character in text)
        {
            if (length == capacity) break;
            bool allowed = screen == Screen.Network && editedField == MainMenu.NetworkCode ? NetworkInvite.IsCodeCharacter(character)
                : botSeed ? char.IsAsciiDigit(character)
                : editedField == MainMenu.SeedIndex ? char.IsAsciiLetterOrDigit(character) || character is '-' or '_'
                : character is >= ' ' and <= '~';
            if (allowed) characters[length++] = character;
        }
        if (length > 0) ReplaceText(start, end, new string(characters[..length]));
    }

    private void ReplaceText(int start, int end, string text)
    {
        string updated = EditedText.Remove(start, end - start).Insert(start, text);
        if (screen == Screen.Network)
            SetNetworkText(editedField, updated);
        else if (screen == Screen.BotOptions)
            matchOptions.SetBotSeed(EditedBotIsland, updated);
        else if (editedField == MainMenu.SeedIndex)
            matchOptions.Seed = updated;
        else
            matchOptions.SetPlayerName(EditedPlayer, updated);
        textAnchor = textCaret = start + text.Length;
        caretBlinkStart = Stopwatch.GetTimestamp();
    }

    private void OnTextInput(object sender, TextInputEventArgs input)
    {
        if (!IsActive || editedField < 0 || ClipboardModifierHeld(Keyboard.GetState()))
            return;

        padKeyboard = null;
        int start = Math.Min(textCaret, textAnchor);
        int end = Math.Max(textCaret, textAnchor);
        char character = input.Character;
        if (character == '\b') Backspace(start, end);
        else
            InsertText(character.ToString(), start, end);
    }

    private void Backspace(int start, int end)
    {
        if (start == end) start = Math.Max(0, start - 1);
        ReplaceText(start, end, "");
    }

    private void UpdateStepper(KeyboardState keyboard, TimeSpan now, AudioChannel? volume = null)
    {
        int change = AdjustmentPressed(keyboard);
        if (change != 0)
            BeginStep(change, now, volume);
        else if (heldStepper is { } held && IsStepHeld(keyboard, held.Direction, volume.HasValue))
            RepeatStep(now, volume);
        else
            heldStepper = null;
    }

    private bool TryStep(int direction, AudioChannel? volume)
    {
        if (volume is { } channel)
            return SetVolume(channel, audio[channel] + 5 * direction);
        if (!(direction > 0 ? matchOptions.CanIncrease(selected) : matchOptions.CanDecrease(selected)))
            return false;
        matchOptions.Adjust(selected, direction);
        return true;
    }

    private void HighlightTriggerStep(int direction, TimeSpan now)
    {
        if (pad.TriggerAdjustment == direction && previousPad.TriggerAdjustment != direction)
            triggerHighlight = (selected, direction, now + TimeSpan.FromMilliseconds(120));
    }

    private void BeginStep(int direction, TimeSpan now, AudioChannel? volume = null, bool mouse = false)
    {
        heldStepper = null;
        if (!TryStep(direction, volume)) return;
        if (!mouse) HighlightTriggerStep(direction, now);
        audio.Play(GameSound.Button);
        heldStepper = (selected, direction, mouse);
        nextStep = now + HoldDelay;
    }

    private void RepeatStep(TimeSpan now, AudioChannel? volume = null)
    {
        if (heldStepper is not { } held)
            return;

        while (now >= nextStep)
        {
            if (!TryStep(held.Direction, volume))
            {
                heldStepper = null;
                return;
            }

            nextStep += RepeatInterval;
        }
    }

    private Point PadStep => new(
        MenuPressed(Keys.Left) ? -1 : MenuPressed(Keys.Right) ? 1 : 0,
        MenuPressed(Keys.Up) ? -1 : MenuPressed(Keys.Down) ? 1 : 0);

    private int MenuDirection(KeyboardState keyboard)
    {
        if (Pressed(keyboard, Keys.Up, Keys.W)) return -1;
        if (Pressed(keyboard, Keys.Down, Keys.S)) return 1;
        return 0;
    }

    private void MoveSelection(KeyboardState keyboard, int count, int width)
    {
        int direction = MenuDirection(keyboard);
        Point step = PadStep;
        if (direction != 0 || step.X != 0 || AdjustmentPressed(keyboard) != 0)
            showKeyboardFocus = true;

        if (heldStepper is { } held && (direction != 0 || step.X != 0 || held.Index != selected))
            heldStepper = null;
        if (step != Point.Zero)
        {
            selected = screen switch
            {
                Screen.Setup => MainMenu.MoveSetupFocus(width, selected, step.X, step.Y, matchOptions),
                Screen.BotOptions => MainMenu.MoveBotFocus(width, selected, step.X, step.Y, matchOptions),
                Screen.Settings when step.Y != 0 => mainMenu.MoveSettingsFocus(selected, step.Y),
                Screen.HowToPlay when step.Y != 0 => selected == count - 1 ? MainMenu.GuidePageIndex(guidePage) : count - 1,
                Screen.MatchResults => selected,
                _ => (selected + count + step.Y) % count
            };
            return;
        }
        if (direction == 0) return;

        if (screen == Screen.Settings && mainMenu.SettingsPage == MenuAction.Controls)
        {
            selected = mainMenu.NextControl(selected, direction);
            return;
        }
        selected = screen == Screen.Setup
            ? MainMenu.NextSetupIndex(selected, direction, matchOptions)
            : (selected + count + direction) % count;
    }

    private bool KeyboardPressed(KeyboardState keyboard, Keys key) =>
        GameBindings.IsDown(keyboard, key) && !GameBindings.IsDown(previousKeyboard, key);

    private bool KeyboardConfirm(KeyboardState keyboard) =>
        KeyboardPressed(keyboard, Keys.Enter) || KeyboardPressed(keyboard, Keys.Space);

    private bool MenuPressed(Keys key) => pad.MenuHeld(key) && !previousPad.MenuHeld(key);

    private bool Pressed(KeyboardState keyboard, Keys key) => KeyboardPressed(keyboard, key) || MenuPressed(key);

    private bool Pressed(KeyboardState keyboard, Keys key, Keys alternate) =>
        Pressed(keyboard, key) || Pressed(keyboard, alternate);

    private GameBindings Bindings => mainMenu.Bindings;
    private PadBindings ControllerBindings => mainMenu.ControllerBindings;

    private bool ControllerDisconnected()
    {
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            int slot = matchOptions.Device(p);
            if (slot >= 0 && lastPads[slot].Slot.HasValue && !pads[slot].Slot.HasValue) return true;
        }
        return false;
    }

    private bool PadPressed(PadAction action)
    {
        if (network != null)
            return ControllerBindings.Held(pad.Down, action, 0) && !ControllerBindings.Held(previousPad.Down, action, 0);
        if (!matchOptions.Multiplayer || matchOptions.Observing)
            return ControllerBindings.Held(pad.Down, action) && !ControllerBindings.Held(previousPad.Down, action);
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            int slot = matchOptions.Device(p);
            if (slot == MatchOptions.AnyInput)
                return ControllerBindings.Held(pad.Down, action, p) && !ControllerBindings.Held(previousPad.Down, action, p);
            if (slot >= 0 && ControllerBindings.Held(pads[slot].Down, action, p) &&
                !ControllerBindings.Held(lastPads[slot].Down, action, p)) return true;
        }
        return false;
    }

    private bool ActionPressed(KeyboardState keyboard, GameAction action)
    {
        if (network != null)
            return Bindings.Held(keyboard, action, 0, true) && !Bindings.Held(previousKeyboard, action, 0, true);
        if (!matchOptions.Multiplayer || matchOptions.Observing)
            return Bindings.Held(keyboard, action) && !Bindings.Held(previousKeyboard, action);
        for (int p = 0; p < GameBindings.PlayerCount; p++)
        {
            int device = matchOptions.Device(p);
            if (device is MatchOptions.Keyboard or MatchOptions.AnyInput &&
                Bindings.Held(keyboard, action, p, device == MatchOptions.AnyInput) &&
                !Bindings.Held(previousKeyboard, action, p, device == MatchOptions.AnyInput)) return true;
        }
        return false;
    }

    private int PadAdjustment(PadInput input) =>
        screen == Screen.Lobby ? input.LobbyAdjustment : input.TriggerAdjustment;

    private int AdjustmentPressed(KeyboardState keyboard)
    {
        if (KeyboardPressed(keyboard, Keys.Left) || KeyboardPressed(keyboard, Keys.A)) return -1;
        if (KeyboardPressed(keyboard, Keys.Right) || KeyboardPressed(keyboard, Keys.D)) return 1;
        int change = PadAdjustment(pad);
        return change != PadAdjustment(previousPad) ? change : 0;
    }

    private bool IsStepHeld(KeyboardState keyboard, int direction, bool volume) =>
        PadAdjustment(pad) == direction || !volume && (direction < 0
            ? keyboard.IsKeyDown(Keys.Left) || keyboard.IsKeyDown(Keys.A)
            : keyboard.IsKeyDown(Keys.Right) || keyboard.IsKeyDown(Keys.D));

    private void Show(Screen next)
    {
        if (next == Screen.Menu) historySelection = -1;
        bool returningToPause = next == Screen.Paused && MainMenu.IsDetailPage(screen);
        mainMenu.ChangeMenuScreen(screen, next);
        if (screen == Screen.Match && next != Screen.Match)
            audio.StopAll(next == Screen.MatchResults ? GameSound.GameOver : null);
        else if (screen is Screen.MatchResults or Screen.Replay)
            audio.StopAll(GameSound.Button);
        heldStepper = null;
        triggerHighlight = null;
        draggedSlider = -1;
        EndTextEdit();
        if (next == Screen.Match && screen != Screen.Paused && network == null)
        {
            matchTime = TimeSpan.Zero;
            speedIndex = -1;
            matchFinishFade = TimeSpan.Zero;
            Vector2 startPointer = GetLayoutPointer(Mouse.GetState(), out int width);
            if (!matchOptions.AllowMouseInput) startPointer = Vector2.Zero;
            recordedSetup = matchOptions.CaptureSetup(width);
            matchScreen.Start(matchOptions, recordedSetup, startPointer);
            if (matchOptions.InputCount == 1 && pad.Active) matchScreen.BeginControllerCursor();
        }
        screen = next;
        selected = returningToPause ? mainMenu.DetailIndex :
            next == Screen.Setup && matchOptions.Multiplayer ? MainMenu.FirstLocalField : 0;
        showKeyboardFocus = pad.Active || (returningToPause && showKeyboardFocus);
    }

    private void Activate(MenuAction action)
    {
        audio.Play(GameSound.Button);
        switch (action)
        {
            case MenuAction.Play: Show(Screen.Play); break;
            case MenuAction.LocalPlay: Show(Screen.Setup); break;
            case MenuAction.NetworkPlay: OpenNetworkMenu(); break;
            case MenuAction.Resume: Show(Screen.Match); break;
            case MenuAction.HowToPlay:
                guidePage = MenuAction.General;
                Show(Screen.HowToPlay);
                break;
            case MenuAction.General:
            case MenuAction.Units:
            case MenuAction.Weather:
            case MenuAction.Gamepad:
                guidePage = action;
                break;
            case MenuAction.About: Show(Screen.About); break;
            case MenuAction.Settings:
                mainMenu.RefreshNativeResolution();
                mainMenu.SettingsPage = MenuAction.Video;
                Show(Screen.Settings);
                break;
            case MenuAction.Video:
            case MenuAction.Audio:
            case MenuAction.Controls:
                mainMenu.SettingsPage = action;
                break;
            case MenuAction.Keyboard:
            case MenuAction.Controller:
                mainMenu.SetBindingDevice(action == MenuAction.Controller);
                break;
            case MenuAction.ControlPlayer: mainMenu.SetBindingPlayer(selected); break;
            case MenuAction.BindKey: mainMenu.BeginBinding(selected); break;
            case MenuAction.ResetKeys: mainMenu.ResetBindings(); break;
            case MenuAction.Resolution: mainMenu.OpenResolutions(graphics.IsFullScreen); break;
            case MenuAction.RebelColors:
                settings.RebelColors = !settings.RebelColors;
                SaveSettings();
                break;
            case MenuAction.IsometricIslands:
                settings.IsometricIslands = !settings.IsometricIslands;
                SaveSettings();
                break;
            case MenuAction.MatchHistory: ShowHistory(0); break;
            case MenuAction.ResultsScore:
            case MenuAction.ResultsGold:
            case MenuAction.ResultsCensus:
                matchResults.SelectMetric((ResultsMetric)(action - MenuAction.ResultsScore));
                break;
            case MenuAction.ViewMap:
                if (lastMatchScreen == null) StartReplay(seekEnd: true);
                else Show(Screen.FinalMap);
                break;
            case MenuAction.ReturnToResults: Show(Screen.MatchResults); break;
            case MenuAction.Exit: Exit(); break;
            case MenuAction.Update: mainMenu.Updates.Begin(); break;
            case MenuAction.Fullscreen: ToggleFullscreen(); break;
            case MenuAction.Back:
                if (screen == Screen.MatchResults && historySelection >= 0) ReturnToHistory();
                else Show(mainMenu.MenuRoot);
                break;
            case MenuAction.LeaveMatch when network is { IsHost: true }:
                network.EndMatch(matchScreen);
                break;
            case MenuAction.LeaveMatch when network != null:
                recordedSetup = null;
                OpenNetworkMenu("YOU LEFT THE MATCH");
                break;
            case MenuAction.LeaveMatch:
                if (!matchScreen.HasCompletedRound)
                {
                    recordedSetup = null;
                    matchScreen.Dispose();
                    matchScreen = CreateMatchScreen();
                    Show(Screen.Setup);
                    break;
                }
                Show(Screen.Match);
                matchScreen.Finish();
                break;
        }
    }

    private bool SetVolume(AudioChannel channel, int value)
    {
        int before = audio[channel];
        audio[channel] = value;
        if (audio[channel] == before) return false;
        volumeChanged = true;
        return true;
    }

    private void SaveSettings()
    {
        mainMenu.SettingsSaveFailed = !settings.Save(audio);
        volumeChanged = false;
    }

    private void ApplyResolution(Point size)
    {
        if (graphics.IsFullScreen)
            settings.FullscreenResolution = size;
        else
        {
            graphics.PreferredBackBufferWidth = size.X;
            graphics.PreferredBackBufferHeight = size.Y;
            graphics.ApplyChanges();
            settings.WindowSize = size;
        }
        SaveSettings();
    }

    private DisplayLayout GetLayout()
    {
        var display = GraphicsDevice.PresentationParameters;
        if (network != null && (screen == Screen.Match || mainMenu.MenuRoot == Screen.Paused))
            return DisplayLayout.Fit(new Point(display.BackBufferWidth, display.BackBufferHeight),
                new Point(Lobby.Width, MatchScreen.Height));
        if (screen == Screen.Replay)
            return DisplayLayout.Fit(new Point(display.BackBufferWidth, display.BackBufferHeight),
                new Point(lastMatchScreen.LayoutWidth, MatchScreen.Height));
        return DisplayLayout.Fit(new Point(display.BackBufferWidth, display.BackBufferHeight),
            graphics.IsFullScreen ? settings.FullscreenResolution : null);
    }

    private void ToggleFullscreen()
    {
        restoreFullscreen = false;
        mainMenu.CloseResolutions();
        if (!graphics.IsFullScreen)
        {
            Rectangle windowSize = Window.ClientBounds;
            settings.WindowSize = windowSize.Size;
            graphics.PreferredBackBufferWidth = windowSize.Width;
            graphics.PreferredBackBufferHeight = windowSize.Height;
        }

        graphics.ToggleFullScreen();
        settings.Fullscreen = graphics.IsFullScreen;
        SaveSettings();
    }

    private void BeginScene(DisplayLayout layout)
    {
        bool direct = layout.Output == GraphicsDevice.Viewport.Bounds && layout.SceneSize == layout.Output.Size;
        if (sceneTarget != null && (direct || sceneTarget.Bounds.Size != layout.SceneSize))
        {
            sceneTarget.Dispose();
            sceneTarget = null;
        }
        if (direct) return;
        sceneTarget ??= new RenderTarget2D(GraphicsDevice, layout.SceneSize.X, layout.SceneSize.Y);
        GraphicsDevice.SetRenderTarget(sceneTarget);
    }

    [DllImport("user32.dll")]
    private static extern nint GetActiveWindow();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private void UpdateTitleBar(Color color)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        if (graphics.IsFullScreen)
        {
            titleBarColor = null;
            return;
        }
        if (!IsActive || titleBarColor == color) return;

        // Use the game thread's native HWND rather than the graphics backend's handle.
        nint window = GetActiveWindow();
        if (window == 0) return;
        const int DwmCaptionColor = 35, DwmTextColor = 36;
        int caption = color.R | (color.G << 8) | (color.B << 16);
        int white = 0xFFFFFF;
        DwmSetWindowAttribute(window, DwmCaptionColor, ref caption, sizeof(int));
        if (titleBarColor == null)
            DwmSetWindowAttribute(window, DwmTextColor, ref white, sizeof(int));
        titleBarColor = color;
    }

    protected override void Draw(GameTime gameTime)
    {
        DisplayLayout layout = GetLayout();
        if (layout.Scale <= 0) return;
        mainMenu.Layout = layout;
        BeginScene(layout);
        bool paused = mainMenu.MenuRoot == Screen.Paused;
        bool homeScene = (!paused && MainMenu.UsesMenuControls(screen)) ||
            screen is Screen.Setup or Screen.BotOptions or Screen.Mutators or Screen.MatchHistory or Screen.Network or Screen.Lobby;
        Color background = homeScene ? MainMenu.HomeWater : screen switch
        {
            Screen.MatchResults => Color.Black,
            _ => MatchScreen.Background
        };
        GraphicsDevice.Clear(background);
        float fade = screen == Screen.Match ? (float)(matchFinishFade / MatchFinishFadeDuration) : 0;
        UpdateTitleBar(Color.Lerp(background, Color.Black, fade));
        int width = layout.Width;
        Vector2? layoutPointer = IsActive ? GetLayoutPointer(Mouse.GetState(), layout) : null;
        if (paused || screen is Screen.Match or Screen.FinalMap or Screen.Replay)
            DrawMatch(layout, screen == Screen.Match && !matchScreen.Finished ? layoutPointer : null);

        if (fade > 0)
        {
            spriteBatch.Begin();
            matchScreen.DrawFinishFade(spriteBatch, GraphicsDevice.Viewport.Bounds, fade);
            spriteBatch.End();
        }

        if (screen != Screen.Match)
        {
            Rectangle previousScissor = GraphicsDevice.ScissorRectangle;
            if (homeScene)
                BeginClippedBatch(MainMenu.HomePanel(width), layout);
            else
                spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: layout.Transform);
            int focus = IsActive && showKeyboardFocus ? selected : -1;
            int pressedDirection = triggerHighlight is { } highlight && highlight.Index == focus ? highlight.Direction : 0;
            Vector2 pointer = focus < 0 && layoutPointer.HasValue ? layoutPointer.Value : new Vector2(-1000);
            if (screen == Screen.Network)
                mainMenu.DrawNetwork(spriteBatch, width, pointer, focus, editedField, textCaret, textAnchor,
                    IsActive && TextCaretVisible, (float)gameTime.TotalGameTime.TotalSeconds, hostOptions.PlayerName(0),
                    networkAddress, networkCode, networkStatus);
            else if (screen == Screen.Lobby)
                mainMenu.DrawLobby(spriteBatch, matchScreen, width, pointer, focus, (float)gameTime.TotalGameTime.TotalSeconds,
                    network, networkStatus);
            else if (screen == Screen.Setup)
            {
                mainMenu.DrawSetup(spriteBatch, matchScreen, width, pointer, focus, pressedDirection, matchOptions, editedField, textCaret,
                    textAnchor, IsActive && TextCaretVisible, (float)gameTime.TotalGameTime.TotalSeconds, pads, hostOnline);
            }
            else if (screen == Screen.Mutators)
                mainMenu.DrawMutators(spriteBatch, width, pointer, focus, matchOptions, (float)gameTime.TotalGameTime.TotalSeconds);
            else if (screen == Screen.BotOptions)
                mainMenu.DrawBotOptions(spriteBatch, width, pointer, focus, pressedDirection, matchOptions, editedField, textCaret,
                    textAnchor, IsActive && TextCaretVisible, (float)gameTime.TotalGameTime.TotalSeconds);
            else if (screen == Screen.MatchHistory)
                mainMenu.DrawHistory(spriteBatch, matchScreen, width, pointer, focus, history, historySelection,
                    confirmingDelete, showHistoryMutators, (float)gameTime.TotalGameTime.TotalSeconds);
            else if (screen == Screen.Replay)
                mainMenu.DrawReplay(spriteBatch, width, pointer, playback.Progress, replayPaused, SpeedSteps[replaySpeed], seeking);
            else if (screen == Screen.MatchResults)
                mainMenu.DrawMatchResults(spriteBatch, width, pointer, focus, matchResults);
            else
                mainMenu.Draw(spriteBatch, screen, pointer, focus, pressedDirection, graphics.IsFullScreen, audio, guidePage, network);
            if (padKeyboard != null)
                mainMenu.DrawPadKeyboard(spriteBatch,
                    MainMenu.PadKeyboardBounds(screen, width, editedField, matchOptions, padKeyboard), padKeyboard);
            spriteBatch.End();
            if (homeScene)
                GraphicsDevice.ScissorRectangle = previousScissor;
        }

        if (sceneTarget != null)
        {
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Clear(Color.Black);
            spriteBatch.Begin(samplerState: SamplerState.PointClamp);
            spriteBatch.Draw(sceneTarget, layout.Output, Color.White);
            spriteBatch.End();
        }
        base.Draw(gameTime);
        hasDrawn = true;
    }

    private void BeginClippedBatch(Rectangle area, DisplayLayout layout)
    {
        GraphicsDevice.ScissorRectangle = layout.ToScene(area);
        spriteBatch.Begin(samplerState: SamplerState.PointClamp, rasterizerState: mapScissor, transformMatrix: layout.Transform);
    }

    private void DrawMatch(DisplayLayout layout, Vector2? pointer)
    {
        Matrix transform = layout.Transform;
        int width = layout.Width;
        float scale = layout.Scale;
        bool finalMap = screen == Screen.FinalMap;
        bool replay = screen == Screen.Replay;
        MatchScreen mapScreen = finalMap || replay ? lastMatchScreen : matchScreen;
        TimeSpan mapTime = replay ? playback.Time : finalMap ? lastMatchTime : matchTime;
        var keyboard = (screen is Screen.Match or Screen.FinalMap) && IsActive ? Keyboard.GetState() : default;
        if (!replay)
            mapScreen.SetPointers(pointer, keyboard, Bindings, ControllerBindings, pad, pads,
                IsActive && (finalMap || screen == Screen.Match));
        spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        int visibleSpeed = screen == Screen.Match && !mapScreen.Finished ? DevSpeed : 0;
        mapScreen.DrawHud(spriteBatch, width, scale,
            roundEndPlaying: audio.IsPlaying(GameSound.RoundEnd), finalMap: finalMap, devSpeed: visibleSpeed,
            speedHint: visibleSpeed > 0 ? Bindings.SpeedHint : "", replay: replay);
        spriteBatch.End();

        Rectangle previousScissor = GraphicsDevice.ScissorRectangle;
        BeginClippedBatch(mapScreen.MapBounds, layout);
        mapScreen.DrawMap(spriteBatch, mapTime, scale, visibleSpeed != 0,
            rebelColors: settings.RebelColors, isometricIslands: settings.IsometricIslands);
        spriteBatch.End();
        GraphicsDevice.ScissorRectangle = previousScissor;

        if (screen != Screen.Match) return;

        // The wheel can extend past the sea onto the HUD.
        spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: transform);
        matchScreen.DrawPointers(spriteBatch, matchTime, scale);
        spriteBatch.End();
    }
}
