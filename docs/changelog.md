# Changelog

What changed in each Couch Debrief release, newest first. Versions follow [SemVer](https://semver.org):
patch for fixes, minor for new features, major for changes that break saved settings, history or how you
use the app. Download any release from the
[Releases page](https://github.com/KifoPL/couch-debrief/releases).

<!-- The release skill adds a section per release below this line: "## [X.Y.Z] - YYYY-MM-DD", a one-line
summary, then "### Added", "### Changed" and "### Fixed" lists in plain words for players. CI publishes that
section as the GitHub release notes. -->

## [0.6.1] - 2027-01-01

Five of the six coaches sound much more like themselves.

### Changed
- Marzipan is sweeter and always sincere, Jason is more laid-back and says less, Vanessa is the catty most popular
  girl in school, Yuki is huffier, and Tm8 is a cocky charmer who roasts with a grin. John is the same as before (#134).

## [0.6.0] - 2026-12-31

You can talk to your coach now, and there are six of them to pick from.

### Added
- Ask your coach about your games and get an answer in the conversation. Follow-up questions work too (#116).
- Six coaches in Settings: John, Marzipan, Jason, Vanessa, Yuki and Tm8. Each looks, moves and talks in their own
  way (#129).
- The window opens on the conversation, with the dashboard one click away. Each game is labelled with your team's
  colour, the score and overtime (#122).
- Your coach's words appear as the AI writes them (#127).
- See every goal against: when it went in, where you and your teammate were, and your boost. No AI needed (#105).
- "Show me" opens the replay in Rocket League a few seconds before that goal. The app asks before it turns this on
  (#114, #115).
- Pick one thing to improve over your next 15 games. After them the app tells you: improved, worse or no change (#103).
- A reminder to save the replay when an online match ends: a short sound and a band in the coach's window. It is off
  until you say yes (#106, #118).
- Your coach can mention spacing and rotation when a game was far from your usual (#108).
- "Your pronouns" in Settings, if you want the coach to use them (#129).

### Changed
- The coaches replace the tones: Gentle is now Marzipan, Honest is John and Savage is Tm8. Your choice moves over by
  itself, and a name you gave your coach stays (#129).
- Jane and Jules are gone; the new coaches take their place (#129).
- John looks disappointed after a loss with something to fix. He no longer laughs at one (#129).
- Settings has five sections, so things are easier to find (#128).
- Nothing in the window moves while Rocket League runs, to leave the CPU to the game (#118).
- The time between a goal and the next kickoff no longer counts. Your saved games are counted again from the replays
  still on your PC, so some numbers can move (#108).

### Fixed
- Two demolitions by the same car now both count, so the whiffs of new games can be lower (#105).
- A game that lacks a stat is left out of your averages. Before, it counted as 0 (#116).
- A saved API key can no longer end up with the address and model of another AI (#128).
- Two saves at the same moment can no longer lose a game from your history (#103).
- Polish letters in your coach's words and in player names no longer mix two fonts (#116).

## [0.5.1] - 2026-12-28

John only praises you for something that really stood out.

### Changed
- Put every shot on target, 3 or more, and the line under John counts them: "3 of 3 shots on target" (#95).

### Fixed
- "Better" and John's praise now need something that really stood out: at least one fewer missed shot or double
  commit than your usual, or clearly less time on zero boost. A 0 against your usual 0.2 no longer counts (#95).
- John no longer praises you for zero double commits while behind in games where you were hardly ever behind (#95).

## [0.5.0] - 2026-12-25

John only tells you to fix something when something actually went wrong.

### Changed
- Win with good numbers and John says keep it up, with no advice attached (#92).
- Lose because a teammate left early, stood still for 20 seconds or more, or missed far more shots than you, and
  John puts it down to bad luck instead of correcting you (#92).
- After any other loss, John gives advice only about something that went wrong in that game. If nothing did, he
  leaves it at that (#92).
- The session summary follows the same rules (#92).
- "Next game" and "Fix this next" hide for up to 45 minutes after a take with nothing to fix (#92).

### Fixed
- John no longer tells you to work on a stat that was better than your usual (#92).
- With another mode picked on the dashboard, John's advice uses the mode you actually played (#92).
- After a session, John's face in the window matches his face in the tray (#92).

## [0.4.0] - 2026-12-22

John talks like a person now, and the installer is a quarter of its old size.

### Added
- Remove Copilot's files in Settings to get 287 MB back (#82).

### Changed
- The coach's takes are shorter and sound like a person talking, with the odd meme or joke (#87).
- The AI now gets an explanation of each stat, so it's less likely to mix them up (#87).
- GitHub Copilot is a separate download now: pick it in Settings and press Download (112 MB, once, straight from GitHub).
  The installer shrinks from 214 MB to 56 MB. If you are already signed in, you stay signed in, and with Copilot
  as your current pick the download starts by itself, unless you cancelled or removed it before (#82).

### Fixed
- In a narrow window, the change next to your shot accuracy is no longer cut off.

## [0.3.0] - 2026-12-21

Sign in with ChatGPT to let your plan pay for the coach, share any take, and a smoother first run.

### Added
- Sign in with ChatGPT under Settings, Your plan: a Plus or Pro plan pays for the coach, no API key needed (#66).
- Copy a take, or save it as a picture to post, right under it (#78).
- Check for updates, What's new and Report a problem in Settings and the tray menu (#78).
- Browse for the replay folder in Settings, with a warning when the folder you typed doesn't exist (#78).

### Changed
- On first run the app asks whether to start with Windows instead of turning it on by itself (#78).
- While your saved replays are read the first time, the window shows how far it got (#78).
- Closing the window tells you once that Couch Debrief is still running in the tray (#78).
- "Set up the coach" opens Settings right at the coach section, which now comes right after "You" (#78).
- The coach rests on his couch while the window is in the background, and wakes up when you come back (#64).
- Windows high contrast and text size are followed, the smallest text is larger, and screen readers announce the coach's take (#78).

### Fixed
- A damaged saved key or settings file no longer crashes the app; settings are written safely and never overwritten when they can't be read (#78).
- If Rocket League's Demos folder is missing, the app creates it and keeps watching instead of stopping (#78).
- A replay that the reader gets stuck on is given up after a minute instead of hanging (#78).
- Hitting ChatGPT's rate limit no longer signs you out (#78).
- A crash now leaves a crash.log next to your settings to send with a problem report (#78).

## [0.2.0] - 2026-12-20

Pick who coaches you, and Couch Debrief now stays out of Rocket League's way while you play.

### Added
- Pick your coach in Settings: John (he/him), Jane (she/her) or Jules (they/them). The art, tray icon and the coach's
  take all follow your pick, and a name you typed is kept when you switch (#57).

### Changed
- The app uses about a third less memory with its window open (#55).

### Fixed
- Couch Debrief uses almost no CPU while Rocket League runs. The coach only animates while the app's window is in
  front, and replays are processed at low priority (#55).
- Only an installed copy turns on start with Windows, so a test copy can no longer take over the entry (#56).
- Screen readers now read the name of every Settings field (#56).

## [0.1.0-alpha.2] - 2026-12-18

A fix-up alpha: John stops harping on double commits and talks about what actually stood out in your game, and a
leftover copy of the app can no longer mess up your saved stats.

### Changed
- John now gets the dashboard's "Fix this next" stat and whatever stood out most against your usual game, and skips
  stats that were about normal (#49).

### Fixed
- Double commits are only counted when both of you actually go for the ball and it gets played, and one play counts
  once. Your saved games are re-read with the new rule, so the numbers drop to something believable (#49).
- Only one copy of Couch Debrief runs at a time: starting it again brings the open window to the front, and an older
  copy can no longer overwrite newer game history (#51).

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
