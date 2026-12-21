#!/bin/sh
# Daily backup of the portfolio database, run by the backup service in compose.yaml.
# Once a day, at or after BACKUP_HOUR, it writes a custom-format dump to /backups, checks that it can be read,
# and removes dumps older than BACKUP_KEEP_DAYS. The dumps can contain private data, so only their owner can read them.
set -eu
umask 077
hour=${BACKUP_HOUR:-2}
keep=${BACKUP_KEEP_DAYS:-14}

# Every step is checked by hand: a function called as `backup || ...` runs without set -e.
backup() {
  file="/backups/portfolio-$(date +%Y-%m-%d).dump"
  pg_dump -Fc -f "$file.partial" || { rm -f "$file.partial"; return 1; }
  # A dump that pg_restore cannot list is useless: keep the previous ones and try again later.
  pg_restore --list "$file.partial" >/dev/null || { rm -f "$file.partial"; return 1; }
  mv "$file.partial" "$file" || return 1
  # Old backups are removed only once a new one is known to be good.
  find /backups -name 'portfolio-*.dump' -mtime "+$((keep - 1))" -delete
  echo "$(date -Iseconds) backup written: $file ($(du -h "$file" | cut -f1))"
}

if [ "${1:-}" = "now" ]; then backup; exit; fi
echo "$(date -Iseconds) daily backups at $hour:00, keeping $keep days"
while true; do
  if [ "$(date +%H | sed 's/^0//')" -ge "$hour" ] && [ ! -f "/backups/portfolio-$(date +%Y-%m-%d).dump" ]; then
    backup || echo "$(date -Iseconds) backup failed; trying again in ten minutes" >&2
  fi
  sleep 600
done
