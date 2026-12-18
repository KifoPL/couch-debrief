# Couch Debrief

Your AI coach, roasting your replays from the couch.

Couch Debrief sits in the Windows tray, waits for Rocket League to start, and picks up every replay you save.
Each game gets a short debrief from your coach, **John Debrief** (rename him to whatever you like, the surname stays).

Status: early. The watcher, tray, replay analysis and dashboard work; with an AI key, John has a take on each game you save.

## How it works

1. Starts with Windows, minimized to the tray (toggle in settings).
2. Sleeps until `RocketLeague.exe` is running. Works for Steam and Epic installs, no launch options needed.
3. When a new `.replay` lands in `Documents\My Games\Rocket League\TAGame\Demos`, it parses it with
   [rrrocket](https://github.com/nickbabcock/rrrocket) and computes the stats.
4. Your coach turns the stats into a couple of blunt, useful lines.
5. Each game is measured against your usual game with the same result (wins against your wins, losses against your losses).
   When Rocket League closes, John sums up the session against that baseline.

Bring your own API key, or (later) subscribe to use ours.

## Download

Every push to `main` is built by CI and published as the **dev** pre-release on the Releases page:
a zip with `CouchDebrief.exe` (self-contained, no .NET install needed) and `tools\rrrocket.exe`.
It is not code-signed yet, so SmartScreen warns on first run.

## Build

Needs the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet run --project src/CouchDebrief.App
```

Or the whole pipeline (build, test, Windows zip in `artifacts/`), the same one CI runs:

```
dotnet tool restore
dotnet cake --target=Package
```

The first build downloads rrrocket from its GitHub release into `obj/`.

The replay metrics are checked against the output of the original Python script. Those tests need real
replays, which are not in git: set `RL_REPLAY_DIR` to a folder that holds them plus a `parity/` folder with the script output (see `PythonParityTests.cs`; and, outside Windows, have
`rrrocket` on `PATH`). Without that they are skipped.

## Layout

| Project | What it holds |
| --- | --- |
| `CouchDebrief.App` | Avalonia UI, tray icon, start-with-Windows |
| `CouchDebrief.Core` | Game-agnostic bits: process + replay folder watcher, settings |
| `CouchDebrief.RocketLeague` | Everything Rocket League: replay folder, rrrocket, metrics |

Another game later means another project next to `CouchDebrief.RocketLeague`, not a rewrite.

## Not affiliated

Couch Debrief is a fan project, not affiliated with or endorsed by Psyonix or Epic Games.
Rocket League is a trademark of Psyonix LLC.

## License

MIT, see [LICENSE](LICENSE). rrrocket is MIT too (license shipped next to it).
Everything else the app ships or builds on is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

Issues and pull requests are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md).

## Screenshots

Rendered headlessly by the test suite (`SCREENSHOT_DIR=out dotnet test`).

![Dashboard](docs/screenshots/dashboard.png)
![John's take on the last game](docs/screenshots/coach-take.png)
![John sums up the session when the game closes](docs/screenshots/session-summary.png)
![Settings](docs/screenshots/settings.png)
