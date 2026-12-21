# Network play

Use the same build of Utopic on each computer. A match has up to four slots shared by players, bots and observers. Each person uses a separate computer.

## Host a match

1. Choose **Play → Network Play** and enter your name under **Username**. Choose **Host Online** for guests on other networks or **Host LAN** to play locally without requesting any router changes.
2. Choose the number of **Islands** and select a face to change its role. The host can play, have a bot run their island, or observe without an island. Other slots can also be **Closed**. When every island has a player or bot, additional slots offer **Observer** or **Closed**. The island arrows cycle through numbered islands and **?** for Random.
3. Select **Open Lobby**. If your firewall prompts you, allow Utopic on the network you plan to use. The host listens on TCP port **27861**.
4. Once **Copy Online** becomes available, use it for guests on other networks. Use **Copy LAN** for guests on your network, even in an online lobby. Send each guest their whole invite privately.
5. Everyone can see the **Mouse Input** switch in the lobby. Only the host can change it. It defaults to **ON** in each new lobby. Turning it off limits everyone to keyboard or controller during gameplay. Menus still accept mouse clicks.
6. **Start Match** becomes available when all guests, including observers, have joined and each player has picked a numbered island or **Random**. To change other settings, return to setup and open a new lobby. This creates a new invite.

Reserve at least one guest slot and keep at least one player or bot on the map. Guests fill player slots first, then observer slots. Closing a slot leaves its island open for another player to choose. Unclaimed islands stay inactive during play. Reducing the island count frees the last occupied slots first. Displaced remote players become observers and displaced bots leave their slots closed.

### On the same LAN

Use the **Copy LAN** invite as it is. If the host has several network adapters, check that the address before `#` belongs to the network shared by the players. You can replace it with the correct local IP address. Guest Wi-Fi networks that isolate devices may block connections.

### Over the internet

**Host Online** checks the router in the background when the lobby opens. On a compatible router, Utopic uses UPnP to request a temporary TCP forward to the host and reads it back before enabling **Copy Online**. The invite includes the public IPv4 address, port and the same private lobby code as the LAN invite. No account or relay is involved. Only the host needs to accept incoming connections.

Utopic requests a ten-minute lease, renews it while hosting, and asks the router to remove it when the session closes. If the game exits unexpectedly, the lease can expire on its own. Utopic can reuse an existing forward to this computer and leaves that rule in place. A host with a directly assigned public IPv4 address can skip router discovery.

### If an online invite is unavailable or fails

- **UPnP unavailable or refused** — The router may have UPnP disabled or only support permanent rules. LAN play remains available. Another player can host, or you can set up a manual forward.
- **No public IPv4** — Another router or the internet provider may be sharing the public address. With carrier-grade NAT, forwarding on your own router alone generally won't work. Try another host or a shared private VPN.
- **Port in use** — Utopic leaves conflicting rules alone. Check whether the port already forwards to another computer.
- **UPnP mapped, but guests cannot join** — The router confirmed the rule. Only a connection from another network tests the full path. Check the host's firewall, confirm the guest used **Copy Online**, and use a fresh invite if you reopened the lobby.

For manual forwarding, send external TCP port 27861 to port 27861 at the host's LAN address. Use **Copy LAN**, then replace the address before `#` with the reachable public IP or DNS name and external port, for example `game.example.org:27861#<code>`. Use brackets around an IPv6 address with a port, as in `[2001:db8::1]:27861#<code>`. Remove any manual rule when you no longer need it.

## Join a match

1. Open **Play → Network Play** and enter your name under **Username**.
2. Paste the whole invite into **Host Address** or press Ctrl+V (Command+V on macOS) with no field selected. To enter it manually, put the part before `#` in **Host Address** and the 24 characters after it in **Invite Code**. Codes are case-sensitive. On a controller, use **Aa** to switch case. The default port is 27861.
3. Choose **Join Match**. If your highlighted row says **Observer**, you're ready to watch. Otherwise, select an island on the map or use the numbered buttons. You can also move with the arrow keys or controller and confirm with Enter or A. If the host chose **?** for your slot, **Random** is preselected.
4. Choose **Open** for an available island or **Swap** to take a bot's island. The bot moves to your previous island, or to the first open island if you have no numbered island.
5. Choose **Random** to leave your island undecided. Your row shows **Random** and any previous island becomes available immediately. When the host starts the match, each player who chose Random gets a different island drawn from the remaining open and bot islands. Human players who chose specific islands keep them.
6. You can change your choice until the match starts. Guests can select their current choice again to clear it. If two players pick the same numbered island, the host accepts the first request and the other player can pick again.

The right panel shows the shared map, seed, match rules, island shape, bot settings and every mutator's on/off state. Bot numbers correspond to island numbers. Hover over a mutator to see what it does. A dash marks a setting that does not apply to this match.

Each lobby has a temporary TLS certificate. The invitation code contains its fingerprint prefix and a private join token. Share invites only with intended players. If a code is rejected, ask the host for the current lobby's invite.

## During play

- Use the mouse, your local keyboard controls or a controller. Each opponent's cursor appears in their island color on the map and follows their selected boat. Build wheels stay private. Orders take effect on the host's timeline, so network latency can delay feedback.
- The pause key opens your own **Match Menu**. The clock keeps running while you read the guide or adjust settings. **Resume** returns you to play.
- Guests can choose **Leave Match**. If a guest player leaves or disconnects during loading or play, a balanced bot takes control of their island and its existing fleet and buildings. The original name stays on the island and the panel shows the bot's strategy and seed. Replays record when control changed. Observers can leave without affecting any island.
- Only the host can choose **End Match**. Ending before the first round completes cancels the match. Later endings and normal finishes save results and a replay for each remaining player. Losing the host connection ends the session.
- Leaving the lobby frees a seat. There is no mid-match join or reconnect.
- The host sequences inputs at 60 ticks per second. All computers use the same fixed 1280 × 720 board, map seed, bot seeds and rule set. The game scales the view to fit each display. If a periodic state check fails, the game stops and reports that the match went out of sync.

## Verification

From the project directory, run `dotnet run --project Tests/NetworkTests.csproj` to test UPnP discovery, mapping and cleanup with a simulated gateway, then join a TCP/TLS lobby on loopback. Append `-- --lan` to connect to the machine's own advertised LAN address instead. These tests use temporary game ports and never change the router.

For a separate internet check, have a guest on another network join through the public address. Confirm both sides see the same roster, swap with a bot and start. Verify the clock keeps running while one player opens the menu. Have the guest leave and check the host can continue against the replacement bot.
