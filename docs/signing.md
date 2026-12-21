# Code signing

Builds are not code-signed yet, so Windows SmartScreen warns on first run ("More info", then "Run anyway"). The site,
README and release notes say so.

The plan is the free [SignPath Foundation](https://signpath.org/) program for open-source projects. It needs a public
repository, so it is applied for after the repository goes public (#39). Paid options (Azure Artifact Signing, about
USD 10 a month and only for businesses in Poland, or an OV certificate) are not worth it for a free project.

## Once the repository is public

1. Apply at https://signpath.org/apply with the repository URL. They check the project (OSI licence, active, builds
   from source in CI, releases on GitHub) and the code signing policy below.
2. Add a "Code signing policy" section to the README as SignPath asks (who can sign, that only CI release builds are
   signed, and the privacy note that the app sends nothing unless the coach is set up).
3. When accepted, SignPath sets up an organization and project. Add the CI user's API token as the repository secret
   `SIGNPATH_API_TOKEN` and the organization id as the variable `SIGNPATH_ORGANIZATION_ID`.
4. In `.github/workflows/ci.yml`, after the build uploads the unsigned package, add a job that runs
   `signpath/github-action-submit-signing-request` (pinned to a commit SHA) on the artifact, waits for the signed
   files, and hands them to the publish job. Velopack needs the signed exe before it packs, so the build is split:
   publish the app, sign the exe and dlls through SignPath, then run `vpk pack` on the signed files.
5. Check `Couch Debrief.exe` in a release under Properties, Digital Signatures, then drop the SmartScreen note.

Signing does not remove SmartScreen at once: the warning fades as the signed publisher builds download reputation.
