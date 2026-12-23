# Agent Instructions

Follow these rules for all future work in this repository.

- When asked to start the local server, run `./tools/LocalStack.ps1` from the
  repository root. For social maintenance use `./tools/LocalStack.ps1 Stop Social`
  and `./tools/LocalStack.ps1 Start Social`. Leave GameService and the workers
  running. See [Backend Services](docs/LOCAL_DEVELOPMENT.md#backend-services).
- Do not use em dashes in prose, documentation, comments, or code comments.
- Write all code, code comments, identifiers, commit messages, and technical
  documentation in English.
- Keep documentation updated whenever behavior, configuration, architecture, or
  user-facing workflows change, following the documentation map and rules in
  `docs/README.md`: every fact lives in the one document that owns it.
- Always include how the user can manually test delivered changes, including
  the relevant commands and expected result. Lasting manual checks belong in
  `docs/MANUAL_TESTING.md`.
- Design every new system for server-side updates. Follow
  [Server-First Updates](docs/PROJECT_ARCHITECTURE.md#server-first-updates)
  and document which changes need a new client and why.
- Design every new system by the
  [Rules For New Systems](docs/SCALING_DESIGN.md#rules-for-new-systems), so it
  keeps working when the Shards are split into groups.
- Prefer small, focused changes that match the existing project structure.
- Verify backend changes with lint and compile checks when practical.
- Verify frontend changes with typecheck when practical.
- Draw all Unity UI text with TextMesh Pro, never with the legacy uGUI `Text`,
  which blurs when the canvas scales.
- Before creating or changing an item icon, read "Item Icons" in
  `docs/ART_PIPELINE.md` and inspect the linked Style D reference sheets.
  Follow its generation, export and in-game review steps.
- Before creating or changing an ability icon, read "Ability Icons" in
  `docs/ART_PIPELINE.md` and inspect the approved A+C sheet. Use its 2D
  style and check the result at bar size with the key and cooldown visible.
- Before adding or changing a tiling World texture, its material or its shader,
  follow [Tiling World Textures](docs/ART_PIPELINE.md#tiling-world-textures).
  Check each affected surface in [Play Mode](docs/MANUAL_TESTING.md#tiling-world-textures)
  and fix visible repeats before approval.
- Every system has a maturity level, Foundation, Provisional, or Temporary, as
  `docs/PROJECT_OVERVIEW.md` defines under Engineering Standard and lists per
  system. The level decides how settled a design is, never the code quality:
  tests, zero warnings, documentation, server authority, and the trust
  boundaries apply at every level. A new system starts as Provisional: build
  what the next system on top needs, not more. Change a Foundation's contract
  only with a design decision and a path for what depends on it, and change a
  level only in a pull request that says why.
- When a change requires Unity Editor actions, always list the exact manual steps
  the user must perform and the expected result. Explicitly state when no manual
  Unity Editor steps are required.

## Task Intake

- For changes, use the global leverera skill and the project scripts below.
  After fetching and creating the task branch, before the first edit, run
  `./tools/Start-Task.ps1 -Scope <scope>` with likely paths where known.
  Account for the reported baseline. Isolate overlapping work without moving
  or discarding user edits. Treat historical failures as leads to verify.
- Pick the scope and follow its design prompt in the preflight. Use Fix for a
  bug, Feature for a small change, System for a new subsystem, Architecture
  for contract changes and Visual for presentation work. Combine relevant
  checks when concerns overlap. Record lasting decisions in their owning doc.
- The lead session owns design, review, Git, verification and the report.
  It may delegate large independent pieces with stable contracts and an
  established pattern. Follow the global delegation brief and checks. Keep
  design, subtle changes and small tasks with the lead. Give each agent
  disjoint files and report all work here. Respect any user opt-out.

## Verification

- Check at three levels, as `docs/LOCAL_DEVELOPMENT.md` describes under Checks
  For A Change. While changing code, run only the tests that cover it: one .NET
  test project, narrowed with `--filter` when that is faster, or
  `tools/Run-UnityEditorTests.ps1 -Filter <fixture>`. Before every push, run
  the [review and push procedure](docs/LOCAL_DEVELOPMENT.md#review-and-push).
  Read the complete branch diff against the checklist and fix findings.
  The reviewed push runs `tools/Test-Changes.ps1 -Compact` once for that head.
  CI runs the full quality gate for every pull request that changes
  more than documentation, so run the full gate locally, with
  `tools/Test-Changes.ps1 -All`, only when the user asks for it.
- Never rerun the full gate or a whole suite after each small change.
- Keep successful output short. Use `dotnet test --verbosity quiet` with a
  fixture filter while editing. For a failed pre-push check, inspect the
  relevant section of `TestResults/checks.log`. Read only the failing CI
  step and use the wait script instead of repeatedly fetching full logs.
- Let the check script schedule Unity and .NET. Use `-Sequential` on a
  resource-constrained machine. Never skip tests to improve timings. When
  optimizing tests, compare the same test identities and record elapsed
  time and output size separately from any estimates.
- When CI fails on something that `tools/Test-Changes.ps1` did not run, fix it
  and add the missing rule to that script in the same task.
- Run Unity tests in a running Editor with `tools/Run-UnityEditorTests.ps1`,
  not with hand-written loops around `test run` and `test status`.
- Tests do not show what the player sees. Before reporting a change that a
  player can see or feel in the client, such as UI, a notice, a flow between
  screens, or gameplay in the World, run it in Play Mode in a Unity Editor
  against the local stack and look at the result. Use the
  [Play Mode checkpoints](docs/MANUAL_TESTING.md#play-mode-checkpoints)
  where they cover the flow. The report says what was
  looked at and what it showed. When this was not possible, the report says
  exactly why.

## Branches

- `main` and `development` are the only long-lived branches. `main` is never
  committed to directly; it is only fast-forwarded to `development`.
- Start every new task on a new branch created from the latest `development`.
  A worktree branch is the task branch, so base it on `development`, not `main`.
- Use the standing authorization in the global Git instructions for
  [Pull Request Workflow](docs/LOCAL_DEVELOPMENT.md#pull-request-workflow).
  Run the project wait and completion scripts. Every required check must
  pass and every valid finding must be fixed with all threads resolved.
  Only delete this task's branch locally and on GitHub.
- After every merge into `development`, fast-forward the local `development`
  branch in the main checkout with `git pull --ff-only origin development`, so
  the user always has the latest `development` locally. Never reset or discard
  local work for this: if uncommitted changes block the pull, show them to the
  user and ask before stashing them under a descriptive name.

## Task Workflow

- Finish the entire delivery loop unless a real blocker or a decision needs
  the user. For troubleshooting and measurements use the local delivery
  report described in [Review And Push](docs/LOCAL_DEVELOPMENT.md#review-and-push).
- Fix related bugs that come up during a task in the same task, in its pull
  request or in a follow-up pull request from the same task. Only large and
  independent work, such as a redesign of another system, becomes a separate
  task, and the final summary says why.
- End every task with a summary for the user, in the conversation where the
  user asked for the work: what was implemented and why, the areas and files
  affected, the [release impact](docs/DEPLOYMENT.md#release-impact) for each
  service, the client, assets and migrations including any review items,
  every pull request with its merge commit, the tests and checks
  that ran and their results, related bugs fixed on the way, anything left
  open, how to test the change manually with commands and the expected result,
  whether Unity Editor steps are needed, and the cleanup state.
- Leave the environment clean for the next task, like a kitchen after cooking:
  the task branch is deleted locally and on GitHub, `development` is
  fast-forwarded in the main checkout, and no worktree, stash, container,
  background process, or temporary file that the task created is left behind.
