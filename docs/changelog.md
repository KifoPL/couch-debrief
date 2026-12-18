# Changelog

What changed in each Couch Debrief release, newest first. Versions follow [SemVer](https://semver.org):
patch for fixes, minor for new features, major for changes that break saved settings, history or how you
use the app. Download any release from the
[Releases page](https://github.com/KifoPL/couch-debrief/releases).

<!-- The release skill adds a section per release below this line: "## [X.Y.Z] - YYYY-MM-DD", a one-line
summary, then "### Added", "### Changed" and "### Fixed" lists in plain words for players. CI publishes that
section as the GitHub release notes. -->

## [0.1.0-alpha.1] - 2026-12-18

The first alpha of Couch Debrief. John waits in the tray for Rocket League, picks up every replay you save and gives
each game a short, honest take. Expect rough edges: this is an early build and things will still change.

### Added
- Sits in the Windows tray, wakes up when Rocket League starts (Steam or Epic) and picks up every replay you save.
- A coach dashboard with your stats for each game (#16).
- John's take on each game, using your own OpenAI, Anthropic, Gemini or custom API key (#19, #29), or your GitHub
  Copilot plan (#41).
- Pick how hard John goes on you: Gentle, Honest or Savage (#21).
- Each game is measured against your usual win or loss, and John sums up the session when Rocket League closes (#27).
- 1v1 and 3v3 next to 2v2 (#40).
- Finds Epic and console players and lets you pick who John coaches (#28).
- Your last session is kept across restarts (#33).
- An animated John in the app header and tray (#37).
- An installer that updates itself, or a portable zip (#42).
