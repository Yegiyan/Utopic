# Utopic

Utopic is a real-time island strategy game for one to four players, inspired by *Utopia* (1981) for the Intellivision.

You start your term as governor with 1,000 people and, by default, 100 gold. A factory brings in steady income but raises mortality. A fishing boat can feed your island and earn gold, provided you can steer it past the pirates and get it home before a hurricane hits.

Each round, your island earns points for food, housing, economic output, schools, and hospitals. **The highest total score at the end of the term wins.**

## Screenshots

| ![Utopic main menu](https://i.imgur.com/7NBhOyi.png) | ![Utopic match setup menu](https://i.imgur.com/SDIqBHE.png) |
| :---: | :---: |
| **Main Menu** | **Match Setup** |
| ![Utopic network waiting lobby](https://i.imgur.com/RLFj0GX.png) | ![Utopic gameplay](https://i.imgur.com/sn7cAW0.png) |
| **Network Lobby** | **Gameplay** |

## Ways to play

- **Local play** — Take on a bot, share a keyboard with a friend, or add gamepads for up to four players on one screen.
- **Network play** — Choose **Host Online** for automatic port forwarding on compatible UPnP routers, or **Host LAN** for local play. Guests join by invite. Players, bots, and observers share four slots. See the [network play guide](NETWORK.md) for setup and troubleshooting.
- **Custom matches** — Play on the classic islands or reuse a seed to revisit a generated map. Adjust the length of your term, choose bot strategies, and try rules like **Bountiful Seas** for double fishing income or **Hurricane Season** for more frequent hurricanes.
- **Match history** — Watch a replay or compare round-by-round graphs to see when the lead changed hands.

## Update the game

Standalone builds check [GitHub Releases](https://github.com/Yegiyan/Utopic/releases/latest) once at startup. If a newer build is available for your system, choose **Update to …** below **Exit** on the main menu. Select the button again or press Esc to cancel the download. You can still play offline.

Utopic checks the download size and SHA-256 digest, closes, and restarts with the new version. Keep the game in a folder you can write to.

Each update saves the old executable in `Saved Games\Utopic\Backup` under your user profile. Backups include the version and date in the filename. Utopic also moves any earlier `.utopic-previous` backup there on startup. To restore a version, close the game and copy the desired backup to your game folder as `Utopic.exe` on Windows or `Utopic` on Linux and macOS. Settings and replays stay in Saved Games.

## Run from source

Utopic uses C# and MonoGame with the Vulkan graphics backend. You'll need the .NET 9 SDK and a Vulkan-capable graphics driver.

```sh
git clone https://github.com/Yegiyan/Utopic.git
cd Utopic
dotnet tool restore
dotnet run --project Utopic.csproj
```

If you've already cloned the repository, run the last two commands from the folder containing `Utopic.csproj`.

## Default controls

| Action | Player 1 | Player 2 | Gamepad |
| --- | --- | --- | --- |
| Move or steer | W A S D | Arrow keys | Left stick or D-pad |
| Select, buy, or release a boat | Space | Enter | A |
| Show map details | Hold Left Ctrl | Hold Right Ctrl | Hold RB or Y |
| Move at half speed | Hold Left Alt | Hold Right Alt | Hold LT or LB |
| Cancel | Esc | Backspace | B |
| Pause or open the match menu | Esc | Backspace | Start or Back |

With the mouse, click land to build, drag across tiles to build in bulk, or click a boat to steer it. Right-click to release the boat. In network play, opening the match menu leaves the clock running.

## Credits

Created by [Hike](https://github.com/Yegiyan) and [Codex](https://github.com/codex), OpenAI's coding agent.

Based on *Utopia* (1981) from Intellivision Productions, Inc.

- **Graphics and design** — Don Daglow
- **Sound** — Russ Lieblick
- **Special thanks** to Geoff Ramsey and Burnie Burns for inspiring this project.
