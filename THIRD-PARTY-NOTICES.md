# Third-party notices

Couch Debrief is MIT licensed (see [LICENSE](LICENSE)). It ships or builds on the following work.

## Bundled in the download

| Component | License | Where |
| --- | --- | --- |
| [rrrocket](https://github.com/nickbabcock/rrrocket) by Nick Babcock | MIT | `tools\rrrocket.exe`, license in `tools\rrrocket-LICENSE.txt` |
| [Fredoka](https://github.com/hafontia/Fredoka-One) font, The Fredoka Project Authors | SIL Open Font License 1.1 | `src/CouchDebrief.App/Assets/fonts/OFL.txt`, also used on couchdebrief.com |
| [.NET runtime](https://github.com/dotnet/runtime), .NET Foundation and Contributors | MIT | compiled into `CouchDebrief.exe` (Native AOT) |

rrrocket is not stored in this repository. The build downloads the release named in
`src/CouchDebrief.RocketLeague/CouchDebrief.RocketLeague.csproj` and ships its license next to it.

## Downloaded by the player, not in the download

| Component | License | Where |
| --- | --- | --- |
| GitHub Copilot runtime, from GitHub's own [copilot-cli release](https://github.com/github/copilot-cli/releases) | GitHub Copilot CLI License | `%LOCALAPPDATA%\CouchDebrief\copilot-runtime\`, license in its `LICENSE.md` |

Couch Debrief does not host, change or repackage it. The app fetches it from GitHub only for players who pick GitHub Copilot.

## NuGet packages

Compiled into `CouchDebrief.exe`; their licenses travel with the packages.

| Package | License |
| --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent2 | MIT |
| Avalonia.Fonts.Inter (Inter font) | MIT (package), SIL Open Font License 1.1 (font) |
| SkiaSharp, HarfBuzzSharp (via Avalonia) | MIT |
| Svg.Controls.Skia.Avalonia | MIT |
| CommunityToolkit.Mvvm | MIT |
| Microsoft.Copilot.SDK | MIT |
| Velopack (installer and updates) | MIT |
| System.Security.Cryptography.ProtectedData | MIT |

## Trademarks

Couch Debrief is a fan project, not affiliated with or endorsed by Psyonix or Epic Games.
Rocket League is a trademark of Psyonix LLC. Other names are trademarks of their owners.
