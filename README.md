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

## Publish a standalone game

For 64-bit Windows, run the following command from the project folder.

```sh
dotnet publish Utopic.csproj -c Release -r win-x64 -o bin/publish/win-x64
```

Distribute just `bin/publish/win-x64/Utopic.exe`. For Linux or macOS, replace `win-x64` in both places with the target runtime, such as `linux-x64`, `linux-arm64`, `osx-arm64` or `osx-x64`. The executable on those platforms is named `Utopic`.

MonoGame builds the files in `Content/` from source. The game reads the compiled sprites, fonts, and sounds directly from the executable, so players don't need a separate `Content` folder. Settings and replays still use the existing Saved Games folder.

### Publish an in-game update

1. Set `GameVersion` in `Source/App/Utopic.cs` **before publishing**. Match the GitHub tag, for example `2.0 RC` for `v2.0RC`, then `2.0` for `v2.0`. The final version sorts after its release candidates.
2. Publish each platform as a single file. Attach the Windows x64 build as `Utopic.exe` or `Utopic-win-x64.exe`. For other runtimes use `Utopic-<runtime>`, such as `Utopic-linux-x64` or `Utopic-osx-arm64`. Windows builds use the `.exe` extension.
3. Publish the GitHub release as **Latest**. The updater skips drafts, GitHub prereleases, archives, and assets without a SHA-256 digest. Players with a build that predates the updater need to download a standalone build once.

Source runs skip the update check. Run the offline update tests with `dotnet run --project Tests/UpdateTests.csproj`.

## Your first round

Choose **Play → Local Play → Start Match** to face a bot with the default settings. A term lasts 20 rounds of 60 seconds each.

1. **Plant two crops.** Select an empty tile on your island to open the build wheel. Choose **Crops** and repeat on a second tile. At 3 gold each, the two plots feed your starting population for 6 gold. Replant as they expire.
2. **Build housing.** Spend 60 gold to house 500 people. You'll have 34 gold left.
3. **Launch a fishing boat.** Spend 25 gold, select the boat, and steer it toward a school of fish. Watch for pirates and head back to the harbor when a hurricane approaches.

Open **How to Play** in the game for building costs, weather effects, and boat controls.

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
