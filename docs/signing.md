# Code signing

Builds are not code-signed yet, so Windows SmartScreen warns on first run ("More info", then "Run anyway"). The site,
README and release notes say so.

The plan is the free [SignPath Foundation](https://signpath.org/) program for open-source projects. Paid options
(Azure Artifact Signing, about USD 10 a month and only for businesses in Poland, or an OV certificate) are not worth it
for a free project.

## Before applying

Checked on 2026-12-22 against https://signpath.org/terms:

- **No proprietary code in the package.** Settled: the GitHub Copilot runtime, which is under the proprietary GitHub
  Copilot CLI License, is no longer in the installer or the zip. The app downloads it from GitHub when a player picks
  Copilot, and the build fails if a file of it gets into the package.
- **Reputation.** SignPath decides case by case whether a project is known well enough, and the form asks for evidence.
- **Two-factor login** on GitHub and SignPath for everyone on the team.
- **Code signing policy** on the home and download pages: the README has it.

## Applying

1. Apply at https://signpath.org/apply with the repository URL. They check the project (OSI licence, active, builds
   from source in CI, releases on GitHub) and the README's code signing policy.
   A maintainer has to send it: it asks for their name and email, agreement to the code of conduct, and a reCAPTCHA.
2. Keep the "Code signing policy" section in the README true as things change.
3. When accepted, SignPath sets up an organization and project. Add the CI user's API token as the repository secret
   `SIGNPATH_API_TOKEN` and the organization id as the variable `SIGNPATH_ORGANIZATION_ID`.
4. In `.github/workflows/ci.yml`, after the build uploads the unsigned package, add a job that runs
   `signpath/github-action-submit-signing-request` (pinned to a commit SHA) on the artifact, waits for the signed
   files, and hands them to the publish job. Velopack needs the signed exe before it packs, so the build is split:
   publish the app, sign the exe and dlls through SignPath, then run `vpk pack` on the signed files.
5. Check `Couch Debrief.exe` in a release under Properties, Digital Signatures, then drop the SmartScreen note.

Signing does not remove SmartScreen at once: the warning fades as the signed publisher builds download reputation.
