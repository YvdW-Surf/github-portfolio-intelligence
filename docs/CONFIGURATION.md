# Configuration

## In `.env`: installation settings

Run `docker compose up --wait` after changing these.

| Name | Meaning | Default |
|---|---|---|
| `DATABASE_PASSWORD` | Required. Letters and digits only. Changing it later also requires changing it in PostgreSQL | |
| `PUBLIC_URL` | Address people use. Must be https, except for localhost | `http://localhost:5080` |
| `PORT` | Port on this computer | `5080` |
| `GITHUB_CLIENT_ID`, `GITHUB_CLIENT_SECRET` | [OAuth app](AUTHENTICATION.md) | |
| `PORTFOLIO_GITHUB_TOKEN` | [Token](GITHUB_TOKEN_SETUP.md) for reading organisation data | |
| `FIRST_ADMINISTRATOR` | GitHub username of the first administrator | |
| `BACKUP_PATH` | Folder for the [daily backups](DOCKER.md#backup). They hold private data | `./backups` |
| `BACKUP_HOUR` | Hour of the day, from 0 to 23, after which the daily backup is made | `2` |
| `BACKUP_KEEP_DAYS` | Days a backup is kept | `14` |
| `TIME_ZONE` | Time zone of the backup hour and the file names | `Europe/Amsterdam` |

With Docker secrets, use the internal names as file names in `/run/secrets`, for example `GitHub__ClientSecret`.

## In the application: shared settings

Administrators change these under **Settings**. They apply at once and are recorded in the audit log.

| Setting | Default | Per organisation |
|---|---|:---:|
| Stale repository: warning | 5 months | yes |
| Stale repository: critical | 7 months | yes |
| Reporting time zone | Europe/Amsterdam | |
| Daily synchronisation time | 06:00 | |
| Leave out issues closed as not planned | true | Closed as "not planned" or "duplicate" counts as excluded in flow figures |
| Bulk change size | 10 | Cards moved to one status on a project within ten minutes that are marked as a bulk change |
| Stalled after | 7 days | Without a status move for this long, an item in development is listed in the sprint report |
| Too long in one stage | 90 days | A card in development, or delivered but not done, for longer than this is listed on the data quality page |

An organisation uses its own value, then the global value, then the default. **Restore** removes a value, so the inherited one applies again.

Which organisations are read, and whether they count in portfolio totals, is set on the **Organisations** page.

The time zone decides which day a snapshot belongs to and where weeks begin in flow figures. The stale-repository ages decide the commit and workflow points of the health score.

What each board status means, rules for work types and blocked work, and the weights of the health score are set by Editors on the **Configuration** page. The role of a repository is set from its health calculation on the **Repositories** page. See [METRICS.md](METRICS.md).

`Sync__Automatic=false` in the environment switches off runs at startup and every day. Only the test stack uses it.
