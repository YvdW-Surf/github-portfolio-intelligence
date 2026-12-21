# GitHub Portfolio & Flow Intelligence

Shows how work flows across several GitHub organisations: projects, repositories, tickets, releases and CI health.

**Status:** phase 9 of 10. The application reads organisations, projects, repositories, issues, CI state and releases, keeps the status history of every card, updates itself every day, shows flow figures such as throughput and cycle time, and gives every repository an explained health score. The Portfolio page shows where to look first, and every figure opens the items behind it. Lists can be exported, and the database is backed up every day. The acceptance test on real data follows in phase 10; see the [implementation plan](docs/IMPLEMENTATION_PLAN.md).

## Start

You need Docker Desktop.

1. Copy `.env.example` to `.env` and choose a `DATABASE_PASSWORD`.
2. Follow [AUTHENTICATION.md](docs/AUTHENTICATION.md) to set up GitHub sign-in.
3. Follow [GITHUB_TOKEN_SETUP.md](docs/GITHUB_TOKEN_SETUP.md) to give it access to GitHub data.
4. Start the application:

```powershell
docker compose up --build --wait
```

Then open <http://localhost:5080>.

## Documentation

| Subject | Document |
|---|---|
| Reading the figures, views, exports and status mapping | [USER_GUIDE.md](docs/USER_GUIDE.md) |
| Sign-in and user access | [AUTHENTICATION.md](docs/AUTHENTICATION.md) |
| Access to GitHub data | [GITHUB_TOKEN_SETUP.md](docs/GITHUB_TOKEN_SETUP.md) |
| Running, updating and backups | [DOCKER.md](docs/DOCKER.md) |
| All settings | [CONFIGURATION.md](docs/CONFIGURATION.md) |
| Building and testing | [DEVELOPMENT.md](docs/DEVELOPMENT.md) |
| Security review | [SECURITY_REVIEW.md](docs/SECURITY_REVIEW.md) |
| Acceptance test on real data | [ACCEPTANCE_REPORT.md](docs/ACCEPTANCE_REPORT.md) |
| Design | [ARCHITECTURE.md](docs/ARCHITECTURE.md), [DATABASE.md](docs/DATABASE.md), [METRICS.md](docs/METRICS.md), [USER_INTERFACE.md](docs/USER_INTERFACE.md) |
| Findings in the real GitHub data | [PHASE1_DISCOVERY_REPORT.md](docs/PHASE1_DISCOVERY_REPORT.md) |
