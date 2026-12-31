# Launch kit

Everything to announce Couch Debrief once the repository is public (#39).

## Media

- `coach-loop.gif` (640 px, 28 s, 1.3 MB): the conversation on couchdebrief.com. John comments on a loss and answers
  a question, Vanessa takes over and answers another, then how it works: the replay reaches the coach and gets read. For the
  README, GitHub and Discord.
- `coach-loop.mp4` (1280×720, 1.5 MB): the same loop for Reddit, X and anywhere that plays video.
- To record it again: open the page at 1280×720 with motion allowed, do the same steps, and scale the GIF to 640 px at
  12 frames a second. Give the GIF one palette with all six faces in it, or Yuki turns grey and Jason
  teal. The questions and answers on the page are prepared examples, so say so when you post it.
- `site/assets/share-card.png`: the link preview card. Also upload it as the repository's social preview
  (Settings, General, Social preview).
- In the app, any take can be saved as a 1200×630 picture (Save as image under the take). Real takes from real games are
  the best posts; never write one by hand.

## Before posting

- [ ] Repository public, social preview uploaded.
- [ ] `https://github.com/KifoPL/couch-debrief/releases/latest/download/CouchDebrief-win-Setup.exe` downloads.
- [ ] couchdebrief.com link unfurls with the card on Discord and X.
- [ ] winget: `pwsh tools/winget/New-WingetManifest.ps1 -Version <x.y.z>`, then `winget validate` and a PR to
      microsoft/winget-pkgs. After it merges: `winget install KifoPL.CouchDebrief`.

## Posts

Keep them short, lead with the loop, link the site, say it is free and open source, say what leaves the PC.

**r/RocketLeague** (flair: Fan Content or Discussion, read the subreddit rules first)

> **I made a free tray app that reads your saved replays, and you can ask its coach about them**
>
> Couch Debrief waits for Rocket League, reads every replay you save (locally, with rrrocket), compares the game with
> your usual wins and losses, and an AI coach on a couch tells you what stood out, with the number behind it. You can ask
> them about your games too. Pick one of six: John is honest and funny, Marzipan is soft and kind, Jason is calm
> and quiet, Vanessa is sassy and a diva, Yuki acts like she doesn't care, and Tm8 is your average teammate.
>
> Replays never leave your PC. With the coach on, stats from your games and the questions you ask go to the AI you pick:
> sign in with ChatGPT or Copilot, or use your own API key. Without one you still get the stats.
>
> Windows only, free, open source: https://couchdebrief.com

**Discord (RL communities, #self-promo or similar)**

> Made a little Windows tray app: save a replay, and a couch coach tells you what stood out, with the number. Then you can
> ask them about it. Free and open source, replays stay on your PC. https://couchdebrief.com

## Measuring it

No analytics in the app or on the site. Download counts per release:

```
gh api repos/KifoPL/couch-debrief/releases --jq '.[] | .tag_name + ": " + ([.assets[] | select(.name | test("Setup|Portable")) | .download_count] | add | tostring)'
```
