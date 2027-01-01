# Product

<!-- impeccable:product-schema 1 -->

## Platform

windows-desktop (Avalonia 12, .NET 10). Not one of impeccable's web/ios/android values: treat as a native desktop app, tray-first.

## Stack

.NET 10, Avalonia 12 (Fluent2 theme), CommunityToolkit.Mvvm. Replay parsing via bundled rrrocket (MIT). AI via one OpenAI-compatible endpoint (base URL + key + model).

## Users

Anyone who plays Rocket League, from total beginners to SSLs going pro. Current focus: everyone up to low Grand Champion; higher ranks get better help as the analysis matures. Mostly 2v2 at first. They glance at the app between matches or right after a session, often alt-tabbed or on a second monitor. They are not sitting down to study.

## Product Purpose

Watch the replays a player already saves and turn them into one concrete thing to fix next game, delivered by a coach with personality. Success (confirmed): the user gets one specific, stat-backed fix when something in the game went wrong, otherwise praise or a word about the teammate and never an invented correction, and over a week sees the stat they fix move.

## Positioning

Runs locally on your own replays the moment they are saved, no uploading to a website and no manual review. The coach speaks from your actual numbers (double commits by field third and score state, shot accuracy, whiffs), not generic tips. Free and open source with your own key; optional paid plan uses the author's AI providers.

## Operating Context

- Starts with Windows, lives in the tray, wakes when RocketLeague.exe runs, idles otherwise.
- Replays come from `Documents\My Games\Rocket League\TAGame\Demos`; the player saves them with a keybind.
- Read in short glances during queue times; the game is fullscreen most of the time.

## Capabilities and Constraints

- Confirmed: tray + start-with-Windows (`--minimized`), process watching, replay folder watching, rrrocket parsing.
- Planned MVP: C# port of the rl-coach metrics (double commits split by third/score/kickoff, strict double commits, shot attempts and accuracy, whiffs, duplicate-save skip), per-game take from the coach, session summary.
- BYOK through one OpenAI-compatible endpoint; without a key, local stats still work.
- Long term: other games with replays (CS2, R6S) as separate game modules.
- Undecided: history/trends view, hosted subscription mechanics.

## Brand Commitments

- Name: Couch Debrief. Domain: couchdebrief.com.
- Mascot and coach: **John Debrief**, a gamepad analog thumbstick with a face, lounging on a couch, roasting your replays. The surname "Debrief" is fixed; users may rename the first name (Agnes Debrief, Jarvis Debrief).
- Five more coaches to pick from, each with their own look and voice: Marzipan (soft and kind), Jason (calm and quiet), Vanessa (sassy and a diva), Yuki (acts like she doesn't care) and Tm8 (your average teammate). John (honest and funny) is the default. The numbers are the same with every coach.
- Voice (confirmed): John is dry and teasing, never mean. The other coaches have voices of their own: Marzipan is candy-sweet and sincere and never roasts, Jason is nonchalant and never flirty, Vanessa is the catty most popular girl in school, Yuki is huffy but her statements don't end as questions, and Tm8 is a cocky charmer who roasts with a grin and is never creepy. Every joke carries a real stat, and one fix when something went wrong. No swearing.
- Not affiliated with Psyonix or Epic Games; never use Rocket League logos or the name in branding.
- Character must stay original: inspired by the idea of a cheeky animated guide, not a copy of any existing character.

## Evidence on Hand

- Michał's own 15-game baseline (8W 7L): double commits per game W 3.6 vs L 5.6, mostly in the defensive third after going behind. Real data from the author, usable as demo material with permission.
- No testimonials, user counts or press. Do not fabricate any.

## Product Principles

1. One fix per game beats a dashboard of numbers.
2. Every roast is backed by a stat the user can verify.
3. Invisible until useful: no window in your face while you play. A popup shows only after the match, never takes the focus or a click, and costs the game no CPU worth noticing.
4. Works without paying anyone: local stats with no key, BYOK for the coach.
5. Game-agnostic core, game-specific knowledge in its own module.

## Accessibility & Inclusion

Not established yet. Baseline: readable at a glance on a second monitor, keyboard reachable, honours Windows text scaling and high contrast.
