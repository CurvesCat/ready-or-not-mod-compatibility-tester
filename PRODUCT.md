# PRODUCT.md — RoNCT

Product truth only. Captured from author interviews on 2026-12-12.

## What it is

RoNCT (Ready or Not Mod Compatibility Tester) is a portable Windows desktop
tool that tells the user which of their Ready or Not `.pak` mods work and which
break the game, without manual file swapping or reading engine logs.

## Who uses it

Ready or Not players and modders, mostly Chinese-speaking, mostly not
technical. They install mods from anywhere, get crashes, and want to know which
mod is at fault. They trust a tool that never damages their game folder.

## What it must always do

- Test mods in isolated groups by launching the real game and observing it.
- Never lose the user's files: backup before touching the Mod folder, restore
  after, park unusable mods in quarantine instead of deleting by default.
- Explain a failure in plain words (what happened, when, what to try next).
- Work offline, portable, all data next to the executable.
- Speak Chinese and English with instant switching; follow system light/dark.

## What it is not

- Not a mod downloader or manager. No marketplace, no accounts.
- No Nexus Mods integration: it was removed on 2026-12-12 because Nexus bans
  accounts that use personal API keys inside third-party apps.
- Not a general Unreal tool. Ready or Not only, Steam install assumed.

## Current surface

WinUI 3 unpackaged app, .NET 10, Windows 10 1809+. Pages: Test, Backup,
Quarantine, Debug, Advanced. The Test page is the product; everything else is
support.

## Direction for the Test page (approved 2026-12-12)

"Queue": a left pane lists the mods about to be tested with a status dot per
mod (queued / running / pass / fail); the right pane shows the selected mod's
verdict, a timestamped timeline of the session (deploy → main menu → crash),
the suggested fix, and per-item actions. Selection controls and run controls
stay visible at all times. Calm, precise, trustworthy; the tool's authority
comes from telling the truth about what it observed.
