# Contributing

Thanks for wanting to help John coach better. Bug reports, ideas and pull requests are all welcome.

## Reporting a bug or asking for something

Open an issue with the bug or idea template. For a bug, the most useful things are:

- the build you run (the zip name, or the commit if you built it yourself),
- Steam or Epic, and your Windows version,
- what you did, what you expected, and what happened instead.

A replay that shows the problem helps a lot. Replays hold the names of everyone in the match,
so attach one only if you are fine with that being public.

Never paste your AI key into an issue. It is stored encrypted for your Windows user in `%APPDATA%\CouchDebrief\settings.json`;
if you share that file, delete the key from it first.

## Building

Needs Windows and the .NET 10 SDK. See [Build](README.md#build) in the README.

```
dotnet build
dotnet test
dotnet run --project src/CouchDebrief.App
```

The first build downloads rrrocket from its GitHub release.

## Pull requests

- One change per pull request, on its own branch off `develop`, rebase-merged into `develop`.
- `dotnet test` passes. New behaviour gets a test; UI changes get a screenshot test
  (`SCREENSHOT_DIR=out dotnet test` renders them) and a before/after picture in the PR.
- Commit messages say what the change does for the player, in plain English
  ("Count missed saves as whiffs"), not which files moved.
- Keep Rocket League specifics in `CouchDebrief.RocketLeague`; `CouchDebrief.Core` stays game-agnostic.

## Branches and releases

The repo follows git flow, so a merge is not a release:

- `develop` is the default branch. Feature branches (`feature/<slug>`) come off it and merge back by rebase.
  Every push to `develop` updates the rolling **dev** pre-release, versioned `X.Y.0-dev.<date>.<run>` where
  `X.Y` is the minor after the newest tag.
- `main` holds released code only. It changes through a PR from a release or hotfix branch, merged with a
  merge commit, and every such merge is tagged `vX.Y.Z`. The tag makes CI publish the stable release.
  A pre-release is tagged `vX.Y.Z-alpha.N` (or `-beta.N`, `-rc.N`) the same way and published as a GitHub
  pre-release: installs of a pre-release update to newer pre-releases and to the stable release, while stable
  installs never see pre-releases.
- `release/X.Y.Z` comes off `develop` when it is time to ship. It takes the changelog entry in
  `docs/changelog.md` and last fixes only, merges into `main`, gets the tag, and `main` merges back into
  `develop`.
- `hotfix/X.Y.Z` comes off `main` for an urgent fix to a release and finishes the same way.

Versions follow [SemVer](https://semver.org): patch for fixes, minor for new features, major for changes that
break saved settings, history or how people use the app. The release skill
(`.agents/skills/release`) recommends one from the changes since the last tag and runs the steps above.

## Private data

Nothing from real matches goes into git: no replay files, real player names, SteamIDs, Epic or console IDs,
and no output from the parity script. Tests build their replays with `FakeReplay` and made-up players.
The parity tests read real replays from a folder outside the repo (`RL_REPLAY_DIR`).

## License

By contributing you agree that your work is released under the [MIT License](LICENSE).
