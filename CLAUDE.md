# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What This Is

An SPT (Single Player Tarkov) 4.1.6 server mod (ported from 4.0) that adds collectible trading cards, themed binders, and containers to the game. The C# codebase lives in `csharp/`; there is a legacy TypeScript version in `src/` (SPT 3.11, not actively developed).

## Build Commands

```bash
# SPT 4.1 server libraries come from NuGet (SPTushonka.* 4.1.6), so no local SPT install is needed.
# Release builds also write dist/TTC-<version>-SPT-4.1.6.zip (SPT/user/mods/TTC + BepInEx QuestsExtended quests).
dotnet build csharp/TTC.Mod/TTC.Mod.csproj -c Release

# Optional: also copy straight into a local install
dotnet build csharp/TTC.Mod/TTC.Mod.csproj -c Release -p:SPT_DIR="C:/SPT/SPT"

# Run config validation tool
dotnet run --project csharp/TTC.Tools
```

The client plugin (`csharp/TTC.Client`, net471/BepInEx) still references the game's DLLs via `GameRoot` and must be built on a machine with SPT installed.

SPT 4.1 notes: `DatabaseService`/`DatabaseTables`/`ConfigServer` no longer exist; `Compat/DatabaseCompat.cs` wraps the injected tables (`TemplateTable`, `TradersTable`, ...) and configs so older call sites keep working. Items must be added during `OnLoadOrder.Preload` (the database integrity check rejects later additions).

## Architecture

**Framework:** .NET 10.0 targeting SPT 4.1's DI system. Classes use `[Injectable(TypePriority = ...)]` for auto-discovery and ordering.

**Lifecycle (two stages):**
1. `PreSpt` (priority: `OnLoadOrder.Preload + 10`) — loads all JSONC/JSON config files from `config/`
2. `PostDb` (priority: `OnLoadOrder.Preload + 50`) — main orchestrator that runs after the SPT database loads. Executes in order: create cards → configure Ragfair → fence policies → create binders → create Empty Booster → publish trader offers → inject loot

**Service domains** under `csharp/TTC.Mod/Services/`:
- **Common** — `State` (runtime state aggregator), `ConfigLoader`, `PathResolver`
- **Cards** — `CardItemFactory` (clones items from a base template), `CardPriceResolver`
- **Binders** — `BinderFactory` (themed containers with filtered mount slots)
- **Containers** — `EmptyBoosterFactory`, secure container/pouch compatibility updaters
- **Traders** — `TraderOfferService` (publishes to trader assorts), `FenceService` (blacklist/purge)
- **Ragfair** — `RagfairConfigurator` (removes TTC items from flea market blacklists)
- **Loot** — `LootInjector` (orchestrator), `LootService` (rarity-weighted static container injection)

**Configuration** is in `config/` — JSONC files processed by a custom comment stripper (`Utils/Jsonc.cs`). Key files: `mod_config.jsonc` (master toggles), `cards.json` (100+ card definitions), `card_base.json`/`binder_base.json`/`container_base.json` (item templates), `probabilities.json` (pre-computed loot weights).

## Code Style

- `.editorconfig`: UTF-8, CRLF, 4-space indentation for C#
- Nullable reference types enabled, implicit usings enabled
- No automated test suite — `TTC.Tools` CLI serves as config validator
