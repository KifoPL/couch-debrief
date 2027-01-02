# Couch Debrief

Your AI coach, roasting your replays from the couch.

![Six coaches on one couch on couchdebrief.com: John comments on a loss and answers a question, then Vanessa takes over and answers another](docs/launch/coach-loop.gif)

**[Download for Windows](https://github.com/KifoPL/couch-debrief/releases/latest/download/CouchDebrief-win-Setup.exe)** · [couchdebrief.com](https://couchdebrief.com)

Couch Debrief sits in the Windows tray, waits for Rocket League to start, and picks up every replay you save.
Each game gets a short debrief from your coach. Pick one of six in Settings, each with a voice of its own: **John** (honest and funny), **Marzipan** (soft and kind), **Jason** (calm and quiet), **Vanessa** (sassy and a diva), **Yuki** (acts like she doesn't care) or **Tm8** (your average teammate). Rename them to whatever you like; the surname, Debrief, stays. Your own pronouns are optional.

Status: early. The watcher, tray, replay analysis and dashboard work; with the coach set up (a ChatGPT or Copilot plan, or an API key), your coach has a take on each game you save, and you can ask them about your games. Any take can be copied or saved as a picture. The window opens on this conversation; your numbers for 7 days, 30 days or all time are behind the *Dashboard* button, or right beside the conversation when the window is wide (you can turn that off in Settings).

## How it works

1. Asks on first run whether to start with Windows; it then waits in the tray (toggle in Settings).
2. Sleeps until `RocketLeague.exe` is running. Works for Steam and Epic installs, no launch options needed.
3. When a new `.replay` lands in `Documents\My Games\Rocket League\TAGame\Demos`, it parses it with
   [rrrocket](https://github.com/nickbabcock/rrrocket) and computes the stats.
   With the save reminder on, you hear a sound on the score screen when you forgot to save (see below).
4. Your coach turns the stats into a couple of blunt, useful lines, in a new bubble with the score and your team's colour: one thing to fix with
   the number behind it, or that you played well.
5. Each game is measured against your usual game with the same result (wins against your wins, losses against your losses).
   When Rocket League closes, your coach sums up the session against that baseline.
6. Open "goals against" on a game to see each one: when it went in, where you and your teammate were, and your boost. No AI needed.
   *Show me* opens the replay in Rocket League a few seconds before that goal (see below).

Bring your own API key, sign in with ChatGPT or GitHub to use your own plan, or (later) subscribe to use ours.

### What the AI costs

The app is free. What your coach says comes from the AI you pick, and it uses your ChatGPT Plus or Pro plan, your GitHub Copilot
allowance, or the API key you pay your provider for. Each take and each question is one request.

### Questions to your coach

Ask about the games you saved: this session, your last week, one match, the goals against. Your coach answers in the language you
ask in, and you see the answer while the AI writes it. They get stats and no video, so they can't say who scored, what rank anyone
is or how a shot looked. When they don't know, they say so.

### The 15-game goal

Pick one thing to improve, for example shot accuracy or time on zero boost. The app suggests one once you have 10 games to compare
with. After 15 more saved games it tells you: improved, worse or no change. If the difference could easily be luck, it says no
change. Very short games and games a teammate left don't count.

### Safety and FPS

The app injects nothing and does not read the game's memory. It checks whether Rocket League is running and reads the replays the game
already saved, which takes a few seconds each. While the game runs, the coach holds still to leave the CPU to the game, and the app
never opens a window over it. The save reminder and *Show me* are off until you say yes; the two sections below say what they
change in the game's `TAStatsAPI.ini`.

### Save reminder

Off until you say yes in the app's window or turn on *Remind me to save the replay* in Settings. After an online match with
no saved replay, you hear a short sound and your coach says so in the app's window, for example on a second monitor. The app
never opens that window or takes the focus from the game: with the window closed to the tray you only hear the sound. The sound
and its volume are in Settings. The reminder goes when you save or leave.

To know when a match ends, the app uses Rocket League's own Stats API, on this PC only. The API is off by default, so the app
changes one value, `PacketSendRate`, in the game's `TAStatsAPI.ini` (`Documents\My Games\Rocket League\TAGame\Config`),
adds the port if it is missing, and keeps the rest of the file. Restart Rocket League after that. Turning the reminder off puts the old value back, unless *Show me* needs it.

### Show me

*Show me* next to a goal against asks the running game to open that replay and jump to a few seconds before the goal, and brings the
game to the front. It uses the same Stats API as the save reminder, so with the reminder off it first asks to change the same value;
a switch in Settings takes that back. It is off during a match, and also when the app started after the game and cannot tell yet: it
works again once a match has ended. Games read by an older version get the link after the app has read their replays again, which it
does while Rocket League is closed. When a replay file does not say which match it holds, the replay opens at its start, without the
jump.

### ChatGPT

Pick **ChatGPT** under *Your plan* in Settings and press **Continue with ChatGPT**: your browser opens auth.openai.com,
you sign in and allow Couch Debrief, and the browser hands back to the app on `127.0.0.1` (Sign in with ChatGPT for
open-source apps: PKCE, no client secret, no key pasted here). Every take then goes to OpenAI's Responses API with
your plan paying for it, not stored on OpenAI's side, on the first model your account lists. If you turned plan usage
off, Settings offers to turn it on or to use an API key instead; when your plan's limit is reached, the coach says so
and links to *Manage usage*. It never switches to your API key by itself. The tokens are stored encrypted for your
Windows account, like an API key. Sign out removes them from this PC; to disconnect the app too, use ChatGPT's settings.

### GitHub Copilot

Pick **GitHub Copilot** in Settings and press **Download · 112 MB**: GitHub's Copilot runtime is not part of Couch
Debrief, so the app fetches it once, straight from GitHub's own release, and checks it against a SHA-256 pinned in the
source. It takes 287 MB in `%LOCALAPPDATA%\CouchDebrief`; *Remove* in Settings gives that back. If you are
already signed in and GitHub Copilot is your current pick, it downloads by itself, unless you cancelled or removed it
before. You stay signed in.

Then sign in with GitHub: Couch Debrief shows a code, you enter it at
github.com/login/device and approve the Couch Debrief GitHub App (device flow, no password or key pasted here).
The coach then talks through the official Copilot SDK (`Microsoft.Copilot.SDK`), model `auto`, with no tools, and
every take counts against your own Copilot allowance. The token is stored encrypted for your Windows account, like
an API key. Sign out removes it from this PC; to revoke the app's access too, use GitHub's *Settings → Applications*.

## Download

Get it from the [Releases page](https://github.com/KifoPL/couch-debrief/releases):

- `CouchDebrief-win-Setup.exe` (56 MB) installs it for your Windows account (no admin), with a Start menu entry and an
  uninstaller in Apps & features. It checks for a newer release on start and offers "Update and restart".
- `CouchDebrief-win-Portable.zip` (49 MB) is the same app to unzip anywhere and run `Couch Debrief.exe`.

Both are self-contained (no .NET install needed) and not code-signed yet,
so SmartScreen warns on first run: click **More info**, then **Run anyway**. Free signing through SignPath Foundation is planned ([docs/signing.md](docs/signing.md)).

Every push to `develop` also updates the **dev** pre-release with `CouchDebrief-dev-Setup.exe` and
`CouchDebrief-dev-Portable.zip`. Dev builds update to newer dev builds only; stable installs never see them.

Releases follow git flow (see [CONTRIBUTING](CONTRIBUTING.md#branches-and-releases)): a `vX.Y.Z` tag on `main`
makes CI publish that version, and its notes go into [the changelog](docs/changelog.md). Locally,
`dotnet tool restore` and `dotnet cake --target=Package` pack the same files into `artifacts/releases`.

## Code signing policy

Releases are not code-signed yet. We are applying to the SignPath Foundation; once accepted, stable releases will be
signed under this policy: free code signing provided by [SignPath.io](https://signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

- **What gets signed:** only stable releases that CI builds from this repository, each approved by hand. Third-party
  files in the package, such as rrrocket, are not signed as ours.
- **Committers and reviewers:** [KifoPL](https://github.com/KifoPL)
- **Approvers:** [KifoPL](https://github.com/KifoPL)

### Privacy

- Replays never leave your PC, and there is no account and no analytics, in the app or on couchdebrief.com.
- The app contacts GitHub on start to check for a newer release. Besides the AI you pick, it contacts nobody else.
- If you pick GitHub Copilot, the app downloads the Copilot runtime from GitHub (`github.com/github/copilot-cli`), again
  when an update of Couch Debrief needs a newer one. Nobody else gets that download.
- With the coach on, stats from your games go to the AI you picked, under its own privacy policy:
  [OpenAI](https://openai.com/policies/privacy-policy/) for ChatGPT,
  [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) for Copilot, or
  the provider of your API key. With the coach off, no game data is sent.
- When you ask the coach a question, the question, your last four questions with their answers, and stats from your
  games go to the same AI. The app adds no player names and no file names. If you set your pronouns, they go with it so the
  coach gets them right. Nothing is sent before you press Enter or the
  arrow. The app keeps your last 200 answered questions with their answers on this PC, so the conversation is still there
  after a restart; the AI only gets the ones from the current session.

## Build

Needs the .NET 10 SDK.

```
dotnet build
dotnet test
dotnet run --project src/CouchDebrief.App
```

Or the whole pipeline (build, test, Windows installer and zip in `artifacts/releases`), the same one CI runs:

```
dotnet tool restore
dotnet cake --target=Package
```

The first build downloads rrrocket from its GitHub release into `obj/`. The GitHub Copilot runtime is never part of a
build: the Cake build fails if a file of it lands in the output or the packages. Its version, size and SHA-256 are
pinned in `CopilotInstaller.cs` and change together with the `Microsoft.Copilot.SDK` version.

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

MIT, see [LICENSE](LICENSE). rrrocket is MIT too (license shipped next to it). The GitHub Copilot runtime is not
part of the app: players who pick Copilot get it from GitHub under the
[GitHub Copilot CLI License](https://github.com/github/copilot-cli/blob/main/LICENSE.md), and its license file stays with it.
Everything else the app ships or builds on is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Contributing

Issues and pull requests are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md).

## Screenshots

Rendered headlessly by the test suite (`SCREENSHOT_DIR=out dotnet test`).

![John's take on the last game](docs/screenshots/coach-take.png)
![John sums up the session when the game closes](docs/screenshots/session-summary.png)
![John answers a question about the goals against](docs/screenshots/ask-john.png)
![Dashboard](docs/screenshots/dashboard.png)
![Settings](docs/screenshots/settings.png)
![The six coaches in Settings](docs/screenshots/settings-coach.png)
