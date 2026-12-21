using System;
using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Utopic;

public partial class Utopic
{
    private NetworkSession network;
    private bool configuringHost, hostOnline;
    private string networkAddress = "", networkCode = "", networkStatus = "";
    private long copiedAt;

    private void OpenNetworkMenu(string status = "")
    {
        CloseNetwork();
        networkStatus = status;
        Show(Screen.Network);
        selected = string.IsNullOrWhiteSpace(hostOptions.PlayerName(0)) ? MainMenu.NetworkName : MainMenu.HostOnline;
    }

    private void CloseNetwork()
    {
        network?.Dispose();
        network = null;
        configuringHost = false;
        copiedAt = 0;
    }

    private void LeaveLobby()
    {
        bool host = network.IsHost;
        CloseNetwork();
        if (host)
        {
            configuringHost = true;
            Show(Screen.Setup);
            selected = MainMenu.StartIndex;
        }
        else OpenNetworkMenu();
    }

    private void OpenLobby()
    {
        try
        {
            network = new NetworkSession(hostOptions, online: hostOnline);
            networkStatus = "";
            Show(Screen.Lobby);
            selected = hostOnline ? MainMenu.CopyOnline : MainMenu.CopyLan;
        }
        catch (Exception e) when (NetworkPeer.ConnectionError(e))
        {
            OpenNetworkMenu(e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? $"TCP PORT {NetworkInvite.DefaultPort} IS ALREADY IN USE" : "COULD NOT OPEN LOBBY - CHECK NETWORK ACCESS");
            audio.Play(GameSound.Error);
        }
    }

    private string NetworkText(int field) => field switch
    {
        MainMenu.NetworkAddress => networkAddress,
        MainMenu.NetworkCode => networkCode,
        _ => hostOptions.PlayerName(0)
    };

    private static int NetworkTextLimit(int field) => field switch
    {
        MainMenu.NetworkAddress => NetworkInvite.MaxAddressLength,
        MainMenu.NetworkCode => NetworkInvite.LegacyCodeLength,
        _ => MatchOptions.MaxPlayerNameLength
    };

    private int NextNetworkField(bool tab) =>
        editedField == MainMenu.NetworkAddress && !tab &&
        NetworkInvite.TryParse(networkAddress, networkCode, out _) ? MainMenu.JoinGame : editedField + 1;

    private void SetNetworkText(int field, string text)
    {
        networkStatus = "";
        if (field == MainMenu.NetworkAddress) networkAddress = text;
        else if (field == MainMenu.NetworkCode) networkCode = text;
        else hostOptions.SetPlayerName(0, text);
    }

    private bool PasteInvite(string text)
    {
        int split = text.IndexOf('#');
        if (split < 1 || !NetworkInvite.TryParse(text[..split], text[(split + 1)..], out _)) return false;
        networkAddress = text[..split].Trim();
        networkCode = text[(split + 1)..].Trim();
        networkStatus = "";
        if (editedField >= 0) textAnchor = textCaret = EditedText.Length;
        caretBlinkStart = Stopwatch.GetTimestamp();
        return true;
    }

    private void UpdateNetworkMenu(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, bool moved)
    {
        if (network != null)
        {
            UpdateLobby(keyboard, width, pointer, clicked, moved);
            return;
        }
        if (ClipboardModifierHeld(keyboard) && KeyboardPressed(keyboard, Keys.V) &&
            ClipboardText.Read() is string text && PasteInvite(text))
        {
            selected = MainMenu.JoinGame;
            showKeyboardFocus = true;
            audio.Play(GameSound.Button);
            return;
        }
        int hovered = MainMenu.HitNetwork(width, pointer);
        if (hovered >= 0 && (clicked || moved)) selected = hovered;
        if (clicked && hovered < 0) { EndTextEdit(); return; }
        if (!clicked)
        {
            if (selected is MainMenu.HostOnline or MainMenu.HostLan &&
                (PadStep.X != 0 || AdjustmentPressed(keyboard) != 0))
            {
                selected = selected == MainMenu.HostOnline ? MainMenu.HostLan : MainMenu.HostOnline;
                showKeyboardFocus = true;
            }
            else MoveSelection(keyboard, MainMenu.NetworkBack + 1, width);
            if (!Pressed(keyboard, Keys.Enter) && !Pressed(keyboard, Keys.Space)) return;
        }

        if (selected is MainMenu.NetworkName or MainMenu.NetworkAddress or MainMenu.NetworkCode)
        {
            if (clicked) ClickTextField(keyboard, width, pointer);
            else BeginTextEdit(selected);
        }
        else if (selected is MainMenu.HostOnline or MainMenu.HostLan)
        {
            hostOnline = selected == MainMenu.HostOnline;
            configuringHost = true;
            Show(Screen.Setup);
        }
        else if (selected == MainMenu.JoinGame)
        {
            EndTextEdit();
            if (!NetworkInvite.TryParse(networkAddress, networkCode, out var invite))
            {
                networkStatus = "ENTER A HOST ADDRESS AND INVITE CODE";
                audio.Play(GameSound.Error);
                return;
            }
            networkStatus = "";
            network = new NetworkSession(invite, hostOptions.PlayerName(0));
            Show(Screen.Lobby);
        }
        else Show(Screen.Play);
        audio.Play(GameSound.Button);
    }

    private int NextLobbyAction(int direction)
    {
        var room = network.Room;
        int count = (network.IsHost ? MainMenu.StartNetworkMatch : MainMenu.RandomChoice) + 1;
        int index = selected;
        while (true)
        {
            index = (index + direction + count) % count;
            if (index == MainMenu.CopyOnline && network.Internet == null) continue;
            if (room.Watching && index is >= MainMenu.FirstIsland and <= MainMenu.RandomChoice) continue;
            if (index is < MainMenu.FirstIsland or >= MainMenu.RandomChoice) return index;
            int island = index - MainMenu.FirstIsland;
            if (room.Available(island) || !network.IsHost && room.Island == island) return index;
        }
    }

    private void UpdateLobby(KeyboardState keyboard, int width, Vector2 pointer, bool clicked, bool moved)
    {
        int hovered = MainMenu.HitLobby(matchScreen, width, network, pointer);
        if (clicked && hovered < 0) return;
        if (hovered >= 0 && (clicked || moved)) selected = hovered;
        if (!clicked)
        {
            Point step = PadStep;
            if (network.Phase == SessionPhase.Lobby && step != Point.Zero)
            {
                showKeyboardFocus = true;
                selected = MainMenu.MoveLobbyFocus(width, selected, step.X, step.Y, network);
            }
            else if (network.Phase == SessionPhase.Lobby)
            {
                int direction = MenuDirection(keyboard);
                if (direction == 0) direction = AdjustmentPressed(keyboard);
                if (direction != 0)
                {
                    showKeyboardFocus = true;
                    selected = NextLobbyAction(direction);
                }
            }
            if (!Pressed(keyboard, Keys.Enter) && !Pressed(keyboard, Keys.Space)) return;
        }

        if (selected == MainMenu.LobbyBack) LeaveLobby();
        else if (network.Phase != SessionPhase.Lobby) return;
        else if (selected == MainMenu.LobbyMouse) network.ToggleMouseInput();
        else if (selected is MainMenu.CopyLan or MainMenu.CopyOnline)
        {
            bool online = selected == MainMenu.CopyOnline;
            string invite = network.Invite(online);
            if (invite == null) { audio.Play(GameSound.Error); return; }
            networkStatus = !ClipboardText.Write(invite) ? "COPY FAILED" :
                online ? "ONLINE INVITE COPIED" : "LAN INVITE COPIED";
            copiedAt = Stopwatch.GetTimestamp();
        }
        else if (selected == MainMenu.StartNetworkMatch)
        {
            if (!network.CanStart) { audio.Play(GameSound.Error); return; }
            network.Start(matchScreen);
        }
        else
        {
            int island = selected == MainMenu.RandomChoice ? Lobby.RandomIsland : selected - MainMenu.FirstIsland;
            network.ChooseIsland(network.Room.Island == island ? Lobby.Unassigned : island);
        }
        audio.Play(GameSound.Button);
    }

    private void UpdateNetwork(bool active)
    {
        if (copiedAt != 0 && Stopwatch.GetElapsedTime(copiedAt).TotalSeconds > 2)
        {
            copiedAt = 0;
            networkStatus = "";
        }
        bool connecting = network.Room == null;
        network.Poll(matchScreen);
        if (network.Phase == SessionPhase.Failed)
        {
            recordedSetup = null;
            mainMenu.EndBinding();
            mainMenu.CloseResolutions();
            OpenNetworkMenu(network.Error);
            audio.Play(GameSound.Error);
            return;
        }
        if (network.Phase == SessionPhase.Lobby)
        {
            int island = selected - MainMenu.FirstIsland;
            if (connecting ||
                selected is >= MainMenu.FirstIsland and < MainMenu.RandomChoice &&
                (network.IsHost || island != network.Room.Island) && !network.Room.Available(island))
            {
                selected = MainMenu.LobbyBack;
                selected = NextLobbyAction(1);
            }
        }
        if (network.Phase is SessionPhase.Connecting or SessionPhase.Lobby or SessionPhase.Loading) return;
        if (screen == Screen.Lobby)
        {
            speedIndex = -1;
            matchFinishFade = TimeSpan.Zero;
            recordedSetup = network.MatchSetup;
            Show(Screen.Match);
            if (pad.Active) matchScreen.BeginControllerCursor();
        }

        // Network menus are local overlays. Keep polling, simulating and recording behind them.
        if (network.Phase == SessionPhase.Playing)
        {
            if (!network.Room.Watching) network.Submit(matchScreen.TakeCommand(active && screen == Screen.Match));
            network.Tick(matchScreen);
        }
        if (network.Phase == SessionPhase.Finished && screen != Screen.Match)
        {
            mainMenu.EndBinding();
            mainMenu.CloseResolutions();
            Show(Screen.Match);
        }
        matchTime = matchScreen.NetworkTime;
    }
}
