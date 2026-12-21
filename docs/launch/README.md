# Launch kit

Everything to announce Couch Debrief once the repository is public (#39).

## Media

- `coach-loop.gif` (640 px, 18 s, 1.5 MB): the coach switching tones on couchdebrief.com, then "You save a replay" and the
  dashboard. For the README, GitHub and Discord.
- `coach-loop.mp4` (1280×720, 1 MB): the same loop for Reddit, X and anywhere that plays video.
- `site/assets/share-card.png`: the link preview card. Also upload it as the repository's social preview
  (Settings, General, Social preview).
- In the app, any take can be saved as a 1200×630 picture (Save as image under the take). Real takes from real games are
  the best posts; never write one by hand.

## Before posting

- [ ] Repository public, social preview uploaded, Discussions turned on (the site footer links there).
- [ ] `https://github.com/KifoPL/couch-debrief/releases/latest/download/CouchDebrief-win-Setup.exe` downloads.
- [ ] couchdebrief.com link unfurls with the card on Discord and X.
- [ ] winget: `pwsh tools/winget/New-WingetManifest.ps1 -Version <x.y.z>`, then `winget validate` and a PR to
      microsoft/winget-pkgs. After it merges: `winget install KifoPL.CouchDebrief`.

## Posts

Keep them short, lead with the loop, link the site, say it is free and open source, say what leaves the PC.

**r/RocketLeague** (flair: Fan Content or Discussion, read the subreddit rules first)

> **I made a free tray app that reads your saved replays and tells you the one thing to fix next game**
>
> Couch Debrief waits for Rocket League, reads every replay you save (locally, with rrrocket), compares the game with
> your usual wins and losses, and an AI coach on a couch gives you one fix with the number behind it. Pick how hard
> he goes: Gentle, Honest or Savage.
>
> Replays never leave your PC. With the coach on, only that game's numbers go to the AI you pick: sign in with ChatGPT
> or Copilot, or use your own API key. Without one you still get the stats.
>
> Windows only, free, open source: https://couchdebrief.com

**Discord (RL communities, #self-promo or similar)**

> Made a little Windows tray app: save a replay, and a couch coach tells you the one habit that loses you games, with the
> number. Free and open source, replays stay on your PC. https://couchdebrief.com

## Measuring it

No analytics in the app or on the site. Download counts per release:

```
gh api repos/KifoPL/couch-debrief/releases --jq '.[] | .tag_name + ": " + ([.assets[] | select(.name | test("Setup|Portable")) | .download_count] | add | tostring)'
```
