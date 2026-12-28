# Agent guide — RoNCT

Instructions for AI coding agents working in this repository. Read this before
editing. Architecture lives in `ARCHITECTURE.md`, build steps in `BUILD.md`,
contribution rules in `CONTRIBUTING.md`, and the release log in `CHANGELOG.md`.

## What this project is

RoNCT (Ready or Not Compatibility Tester) is a C# / WinUI 3 desktop app: a
one-click `.pak` compatibility tester for Ready or Not mods with
dependency-aware grouping. It uses CUE4Parse for package analysis. The solution
is `RoNCT.sln` (`global.json` pins the SDK); code is under `src/` (core,
analysis, services, app shell/pages) and `tests/`.

## Build, test and format locally

CI runs on `windows-latest` with .NET 10 and mirrors these commands; the
`build` check must be green before any merge.

- `dotnet restore RoNCT.sln`
- `dotnet build RoNCT.sln -c Release --no-restore`
- `dotnet test RoNCT.sln -c Release --no-build`
- `dotnet format RoNCT.sln --verify-no-changes --no-restore`

## Git workflow

Work on a topic branch and open a pull request. `main` is protected: the
required `build` check must be green and the branch must be current with `main`
before it can merge. Update `CHANGELOG.md` under *Unreleased* with every
user-visible change, and follow the existing Conventional-Commit style
(`feat:`, `fix(scope):`, `docs:`, `chore:`).

## Version-recovery safeguards (hard rules)

These rules exist because committed work was once lost during a rollback. Treat every one of them as non-negotiable.

1. Push every commit as you make it. Do not accumulate commits locally during a session. After each `git commit`, run `git push` in the same step, and never leave a session with unpushed commits.
2. Never rewrite published history. No `git push --force` or `--force-with-lease` on shared branches, no `git reset --hard` over pushed commits, no `git commit --amend` on pushed commits, no rebasing of commits that exist on the remote.
3. To undo a change, add a new commit that reverses it with `git revert <sha>` and push. Do not "roll files back to the previous version" by hand-editing content or `git checkout <old> -- path`; that discards the commits that made the newer state and is how work gets lost.
4. Keep `main` green. Never push a change that breaks the build or tests. If a check goes red, fix forward with a new commit; do not delete, reset, or overwrite the failing commit.
5. Tag every shippable milestone with an annotated tag (`git tag -a vX.Y.Z -m "..."`) and push the tag. Once a tag is pushed it is never moved or deleted.
6. Use branches and pull requests for non-trivial work. Merge only when the required checks are green and the branch is up to date with `main`.
7. Before any operation that could lose work, create a safety ref (`git branch safety/<topic>-<date>` or push the current state to a backup branch) so it can be recovered.
8. Never run destructive commands — `git clean -fdx`, `git push --delete`, branch deletion, `git gc --prune=now` — unless CurvesCat explicitly approves that exact action.

Maintained by **CurvesCat**.
