# Development

You need Docker and Node 24 or newer. The .NET 10 SDK is optional: `tools/dotnet.sh` runs it in Docker. With the SDK installed, use `dotnet` directly.

On Windows, run the `sh` commands in Git Bash.

## Structure

| Folder | Contents |
|---|---|
| `src/Portfolio.Domain` | Business rules, without dependencies |
| `src/Portfolio.Application` | Use cases |
| `src/Portfolio.Infrastructure` | Database and GitHub access |
| `src/Portfolio.Api` | Web API, sign-in and startup |
| `tests/Portfolio.Tests` | Unit tests, and API tests with a real PostgreSQL |
| `web` | React frontend, with browser tests in `web/e2e` |
| `tools` | Discovery scripts, App check and helpers |

## Tests

| What | Command |
|---|---|
| Backend | `sh tools/dotnet.sh test --project tests/Portfolio.Tests` |
| Frontend, in `web` | `npm test` |
| Complete application in a browser | `sh tools/e2e.sh` |

The browser tests use a separate stack with its own database and a fake GitHub. They use the installed Microsoft Edge; set `BROWSER_CHANNEL=chrome` for Chrome.

## Frontend with live reload

Start the application with Docker, set `PUBLIC_URL=http://localhost:5173` and add that address to the OAuth app. Then, in `web`:

```powershell
npm ci
```

```powershell
npm run dev
```

## Change the API

The frontend types are generated, so a mismatch fails the build.

1. Change the endpoint.
2. Update the contract: `UPDATE_CONTRACT=1 sh tools/dotnet.sh test --project tests/Portfolio.Tests`
3. In `web`, run `npm run types`.

New endpoints under `/api` need a session by default. Two tests check every endpoint for sign-in and role.

## Change the database

```sh
sh tools/dotnet.sh ef migrations add ShortName --project src/Portfolio.Infrastructure --output-dir Migrations
```

Review the generated file before committing it.

## Organisation data

Every query on organisation data must start from `VisibleProjects(scope)`, `VisibleRepositories(scope)` or `BoardItems(scope)`, **before** counting or adding up. `Visibility.cs` is the only place where access to private data is decided.

## Versions

TypeScript stays at 5.9 because `openapi-typescript` does not support newer versions yet. NuGet and npm versions are fixed in lock files.
