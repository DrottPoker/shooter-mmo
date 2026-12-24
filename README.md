# MMORPG

A classless, open-world fantasy MMORPG with click-to-move combat and a
profession-driven economy. This repository contains the Unity client, .NET
services, shared simulation and protocol, game content and Blender sources.

Start with the [documentation map](docs/README.md) to find a task or the
[project overview](docs/PROJECT_OVERVIEW.md#status-by-area) to see what works
and what is planned.

## Quick Start

1. Check the [requirements](docs/LOCAL_DEVELOPMENT.md#requirements) for the
   .NET SDK, Docker Desktop and Unity Editor. Start Docker Desktop with
   Linux containers.
2. In PowerShell, from the repository root, run

   ```powershell
   ./tools/LocalStack.ps1
   ```

   Wait for DirectoryService, GameService, both SimulationWorkers and SocialService to be
   ready.
3. Open `src/Client` in Unity, open `Assets/Scenes/LoginMenu.unity` and enter
   Play Mode. Create an account and a character, select `Local Shard 1` and
   click `Enter World`. A new character should appear in town in
   [Development World 2](docs/DEVELOPMENT_WORLDS.md#development-world-2-test-world).

See [Backend Services](docs/LOCAL_DEVELOPMENT.md#backend-services) for status,
shutdown and social maintenance. If startup fails, see
[Troubleshooting](docs/LOCAL_DEVELOPMENT.md#troubleshooting).

## How It Fits Together

[System Context](docs/PROJECT_ARCHITECTURE.md#system-context) shows how the
client connects to the services. [Canonical
Terminology](docs/PROJECT_ARCHITECTURE.md#canonical-terminology) explains the
difference between a World, a Shard and a SimulationWorker.

## Repository Layout

| Path | Contents |
| --- | --- |
| [src/Client](src/Client) | Unity project, builds and tests. See [Unity Client Architecture](docs/UNITY_CLIENT_ARCHITECTURE.md). |
| [src/Server](src/Server) | DirectoryService, GameService and their [modules](docs/GAME_SERVICE_MODULES.md#modules), SimulationWorker, SocialService and shared server libraries. |
| [src/Shared](src/Shared) | Unity packages for the [realtime protocol](docs/REALTIME_PROTOCOL.md), movement simulation and WorldData, plus their .NET projects. |
| [content](content/README.md) | Authored game data and text tables. |
| [art](art) | Blender sources and review records. See [Art Pipeline](docs/ART_PIPELINE.md) and [tiling World textures](docs/ART_PIPELINE.md#tiling-world-textures). |
| [tests](tests/README.md) | Backend tests and test infrastructure. |
| [tools](tools/README.md) | Checks, compilers, generators, load tools and art scripts. |
| [observability](observability) | Local [monitoring](docs/MONITORING.md) configuration. |
| [deploy](deploy) | Server images and the [production-like stack](docs/DEPLOYMENT.md#the-production-like-stack). |
| [docs](docs/README.md) | Design, architecture, features and guides. |

## Checks

Use the [MMO benchmark](docs/BENCHMARK.md) to run server tasks and compare
measurements. The [benchmark plan](docs/BENCHMARK_PLAN.md) tracks coverage.

Before publishing, run `./tools/Show-ReleaseImpact.ps1` to compare each
running local service and the published client with the current commit.
See [Release Impact](docs/DEPLOYMENT.md#release-impact) for Docker and CI.

Before every push, run the checks selected for the branch.

```powershell
./tools/Test-Changes.ps1 -Compact
```

See [Checks For A Change](docs/LOCAL_DEVELOPMENT.md#checks-for-a-change),
[Manual Testing](docs/MANUAL_TESTING.md) and the
[pull request workflow](docs/LOCAL_DEVELOPMENT.md#pull-request-workflow).

## Documentation And Rules

[Where Things Belong](docs/README.md#where-things-belong) identifies the
document to update with each change. [AGENTS.md](AGENTS.md) holds the project
rules and [CLAUDE.md](CLAUDE.md) adds the Claude Code workflow.
