# Prototype: couchdebrief.com landing page (issue #14)

A simple public page for couchdebrief.com: what Couch Debrief does, real screenshots, and a download link.

## Open it

No build. Open any of these in a browser from the repo root:

- `docs/design-mockups/landing-page-prototype/variant-a.html`
- `docs/design-mockups/landing-page-prototype/variant-b.html`
- `docs/design-mockups/landing-page-prototype/variant-c.html`
- `site/index.html` (the deployable folder; currently variant C)

All three use the same `site/assets/` (tokens in `base.css`, Fredoka, John's SVGs, the app screenshots from `docs/screenshots/`). Nothing loads from any other host.

## Variants

- **A, split hero and sections.** Headline "One thing to fix next game." with the download on the left and the live dashboard on the right; then how it works (three steps on a cable line), wins vs losses, the three tones next to a coach take, privacy, and a closing download over John lying on the cable. The most complete; the longest.
  [1440](screens/variant-a-1440.png) · [390](screens/variant-a-390.png)
- **B, product tour.** Centred headline and download, the dashboard sitting on a full-width coral field with four facts, then four stops (the fix, wins vs losses, a take on every game, Settings), each a real crop at 1:1 under its heading.
  [1440](screens/variant-b-1440.png) · [390](screens/variant-b-390.png)
- **C, the couch poster (recommended, in `site/`).** One screen: John on his couch, blinking, on a cable floor line that runs the width of the page; the name huge, one sentence, the download. Below: three screenshots that open full size, four facts, the disclaimer. Closest to "simple page", and the one people remember.
  [1440](screens/variant-c-1440.png) · [390](screens/variant-c-390.png)

Screens are full-page Edge (Chromium) captures via Playwright at 1440 and 390 wide, reduced motion on.

## Motion

- A and B: none beyond 180 ms colour changes on hover.
- C: John blinks every 5.6 s (140 ms swap to `couch-blink.svg`, as in the app); off under `prefers-reduced-motion`.

## Open questions

1. **The repository is private.** The download and source links 404 for visitors until `KifoPL/couch-debrief` (or at least its releases) is public. Make it public before the page goes live, or host the zip elsewhere?
2. **Direct download URL.** The dev zip's name carries the version, and `releases/latest/download/` ignores pre-releases, so the button links to the release page (`/releases/tag/dev`). If CI also uploads a fixed-name copy (`CouchDebrief-win-x64.zip`), the button can download directly from `/releases/download/dev/CouchDebrief-win-x64.zip`. Add that to `ci.yml`?
3. **Hosting.** Both work for a static `site/` folder with a custom domain and HTTPS:
   - GitHub Pages: free, deploys from this repo (Actions or a `gh-pages` branch), but Pages on a private repo needs a paid plan, and only one site per repo.
   - Cloudflare Pages: free on a private repo, deploys from the repo or `wrangler pages deploy site`, preview URLs per branch, easy if couchdebrief.com DNS is already on Cloudflare.
   Suggested: Cloudflare Pages if the repo stays private for now or the domain is on Cloudflare; GitHub Pages once the repo is public, to keep everything in one place.
4. **Screenshot quality.** The app screenshots are 1x renders (960 wide). They look soft on high-DPI screens and their text is tiny on phones. Render 2x versions (and a phone-friendly crop) from `ScreenshotTests` for the site?
5. **Coach take screenshot.** It shows a fixture line from the tests, captioned as test data. Swap it for a real take from the author's own games (PRODUCT.md says that data is usable with permission)?
6. **Inter.** The app uses Inter; it ships inside the Avalonia.Fonts.Inter DLL, not as a file, so the page uses Segoe UI (the visitor's Windows font) for body text. Self-host Inter instead (OFL, about 300 KB)?
7. **Rocket League in copy.** The page names the game descriptively ("the Rocket League replays you save") and carries the README's not-affiliated line; no logos. OK, or keep the name out of headings entirely (it already is)?
8. **Paid plan.** PRODUCT.md mentions an optional paid plan using the author's AI providers; the page does not mention it until it exists.

## Notes

- `impeccable` was used for direction and checks. Its layout dice (`concept-seed`) and interview step need the user's answer first, which a subagent cannot get, so the three structures were derived in-thread from the brief instead.
- The impeccable detector flags a hover contrast pairing on links (`#ff7a5e` measured against Paper, which links never sit on) and flush borders on B's section dividers (the sections have 56 px+ padding); both read as false positives.

## Decision (2026-12-18)

- Michał approved **Variant C** ("the couch poster": John large on his couch, blinking, name, one sentence, download button, three screenshots that open full size, four facts, disclaimer) with no tweaks.
- Open questions not answered yet, so built with safe defaults and nothing deployed:
  - Download button points to the `dev` release page (`https://github.com/KifoPL/couch-debrief/releases/tag/dev`) until there is a stable direct asset name.
  - No hosting set up; the repo is private, so the link only works for signed-in collaborators until releases are public.
  - Screenshots: render 2x versions so they're sharp on high-DPI and phones.
  - No invented John quotes; Segoe UI body text; no tracking, no third-party hosts.

### Hosting (2026-12-18)

GitHub Pages from the private repo (Michał's account allows it), deployed by .github/workflows/pages.yml on pushes to main that touch site/. Custom domain couchdebrief.com (site/CNAME), DNS on Cloudflare. The repo goes public at go-live; until then the download button 404s for visitors, which is accepted.

