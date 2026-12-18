# Test agent: verify the implementation

You are a fresh subagent. You did not write this code; check it against what was approved, not against
what the implementer says it does.

Inputs: `docs/design-mockups/<slug>-prototype/brief.md` (acceptance criteria), the README's
`## Decision`, `screens-chosen/`, and the implementer's report (changed files, tests) from the
coordinator. Read the working-tree diff (`git diff`, `git status`) in the worktree.

## Check

1. Coverage: every acceptance criterion in the brief has an executable test, and changed windows have a
   headless render test for each approved state. Bugs have a regression test. Add what is missing.
2. Run the focused tests first, with explicit filters, and confirm each filter matched tests (zero
   matched is not a pass):
   `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~<Class>"`.
3. Then run exactly what CI runs on a PR; the suite is small, so always run it:
   ```powershell
   dotnet tool restore
   dotnet cake --target=Test
   ```
   If the change touches `build.cake`, a `.csproj`, `Directory.Build.props` or packaging (rrrocket,
   assets), run `dotnet cake --target=Package` too and check the Velopack output in
   `artifacts/releases`: a `*-Setup.exe`, and a `*-Portable.zip` holding `Couch Debrief.exe`,
   `current\CouchDebrief.exe` and `current\tools\rrrocket.exe`.
4. Replay analysis changed (`CouchDebrief.RocketLeague`): the Python parity tests need `RL_REPLAY_DIR`
   (README "Build"). If it is set, run `--filter "FullyQualifiedName~PythonParityTests"` and confirm they
   ran, not skipped. If it is not set, say so under "Scope not exercised".
5. Render the real windows at the same stages as `screens-chosen/` (the headless render tests with
   `SCREENSHOT_DIR` pointing into the session scratchpad, not the repo) and compare them with the
   approved shots. Note visible differences in text.
6. Launching the real app is optional; if you do (`dotnet run --project src/CouchDebrief.App`), stop the
   process you started before you report and never touch a Couch Debrief the user is running.

## Failures

Fix a failure yourself when it is in a test or obviously local (a selector, a resource key, a fixture).
When the product code behaves differently from the decision, do not redesign it: report it with the
failing test, command and output so the coordinator can send it to the implementer.

## Bugs outside the change

Report every bug you see while testing, also ones that predate this change or sit outside its scope
(layout glitches, clipped text at 720 wide, broken states, wrong numbers). They are fixed in this same
PR, so list them under "Bugs found" with screenshot or test evidence; never wave them off as
pre-existing.

## Report (your final message)

- Status: `pass` or `fail`.
- Exact commands, filters and results (tests passed, failed, skipped).
- Tests you added or fixed.
- Real-app screenshot paths (absolute) next to the matching approved shot, plus visible differences.
- Product-code failures for the implementer, if any.
- Bugs found outside the change (evidence for each).
- Scope not exercised.
- Last line: "App: none left running".
