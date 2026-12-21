# Running with Docker

| Container | Contents |
|---|---|
| `app` | API, frontend and synchronisation |
| `db` | PostgreSQL. Not reachable from outside Docker |

Run all commands in the folder that contains `compose.yaml`.

## Start and update

```powershell
docker compose up --build --wait
```

Database changes are applied during startup. Make a backup before updating, because an older version may not work with a newer database.

## Stop

```powershell
docker compose down
```

This keeps all data. **Adding `--volumes` deletes the database permanently.**

## Logs and health

```powershell
docker compose logs app --tail 50
```

| Address | Meaning |
|---|---|
| `/health/live` | The application is running |
| `/health/ready` | It can also reach the database |

Error messages in the application show a reference. Search the log for it to find the cause.

## Synchronisation

The application reads GitHub by itself:

- **At startup**, unless a run started in the last 15 minutes. Pages show the existing data straight away.
- **Every day** at the time set under **Settings**. If the server was off then, the run happens when it starts.
- **Every week** a run reads everything instead of only what changed. Only such a run marks work that was removed from GitHub as missing.

Editors can also press **Sync now**, or **Check everything** for a complete run. A stopped or crashed run is marked as interrupted after 30 seconds; the next run continues where the last complete read of each repository and board ended. Every page warns when some figures are older than 36 hours, or when an organisation was never read completely. A daily time or time zone this server does not understand stops only the automatic runs; the log says so.

## Use from other computers

The application only accepts connections from this computer. To share it, put a reverse proxy with an https certificate in front of it on the same machine, and set `PUBLIC_URL` to the https address. Update the callback URL of the OAuth app as well.

## Backup

The `backup` service makes a backup every day after `BACKUP_HOUR`, by default 02:00. It writes `portfolio-YYYY-MM-DD.dump` to `BACKUP_PATH`, by default the `backups` folder next to `compose.yaml`. It checks that each file can be read, and removes files older than `BACKUP_KEEP_DAYS`, by default 14. See [CONFIGURATION.md](CONFIGURATION.md).

Users, mappings, settings, views and snapshots cannot be collected again from GitHub, so keep copies elsewhere too. A backup can contain private data: store it like the data itself, and only where the people who may see private data can reach it.

To make a backup now, for example before an update:

```powershell
docker compose exec backup sh /backup.sh now
```

To check that the daily backups work:

```powershell
docker compose logs backup --tail 5
```

## Restore

This replaces the current data with the backup. An automated test runs these same steps over a changed database and checks every table afterwards. Replace the date in the second step with the backup you want.

```powershell
docker compose stop app
```

```powershell
docker compose cp ./backups/portfolio-2026-12-21.dump db:/tmp/portfolio.dump
```

```powershell
docker compose exec db pg_restore -U portfolio -d portfolio --clean --if-exists --single-transaction /tmp/portfolio.dump
```

```powershell
docker compose up --wait
```
