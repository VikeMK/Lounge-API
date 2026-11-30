#!/usr/bin/env bash
# Restores the Lounge database from a backup made by deploy/backup-db.sh. REPLACES the current database.
#
# Usage:
#   deploy/restore-db.sh                                   list backups in the bucket
#   deploy/restore-db.sh latest                            restore the newest backup in the bucket
#   deploy/restore-db.sh Lounge_20261129-060000.bak.gz     restore a specific backup from the bucket
#   deploy/restore-db.sh ~/Downloads/Lounge_....bak.gz     restore a local file (.bak or .bak.gz), e.g. a production
#                                                          backup downloaded from the R2 dashboard, to test it locally
#
# The bucket is R2 in production (R2_* in .env) and the s3mock bucket locally (see backup-upload in compose.yaml).
set -euo pipefail

# A local file argument is relative to where you ran the script, so resolve it before changing directory.
LOCAL_FILE=""
if [ $# -gt 0 ] && [ -f "$1" ]; then
  LOCAL_FILE="$(realpath "$1")"
fi

# Run from the repo root so docker compose finds compose.yaml and .env
cd "$(dirname "$0")/.."

BACKUP_DIR="/var/opt/mssql/backup"

# Runs a shell command in the rclone container, where BACKUP_R2_BUCKET and the "r2" remote are configured.
in_rclone() {
  docker compose run --rm -T "$@"
}

# sqlcmd inside the db container; $MSSQL_SA_PASSWORD is expanded there (it's in db's environment).
sql() {
  docker compose exec -T db sh -c "/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P \"\$MSSQL_SA_PASSWORD\" -C -b -Q \"$1\""
}

if [ $# -eq 0 ]; then
  echo "Backups in the bucket (oldest first):"
  in_rclone --entrypoint sh backup-upload -c 'rclone lsl "r2:$BACKUP_R2_BUCKET/lounge/" | sort -k2,3'
  echo
  echo "Restore one with: $0 <file name>   or   $0 latest   or   $0 <path to a local .bak/.bak.gz>"
  exit 0
fi

if [ -n "$LOCAL_FILE" ]; then
  case "$LOCAL_FILE" in
    *.bak.gz) GZIPPED=true ;;
    *.bak)    GZIPPED=false ;;
    *) echo "Expected a .bak or .bak.gz file: $LOCAL_FILE" >&2; exit 1 ;;
  esac
  SOURCE="local file $LOCAL_FILE"
  # Fixed name inside the container, so the file name never ends up in SQL.
  BAK="restore-local.bak"
else
  GZ="$1"
  if [ "$GZ" = "latest" ]; then
    GZ=$(in_rclone --entrypoint sh backup-upload -c \
      'rclone lsf --include "Lounge_*.bak.gz" "r2:$BACKUP_R2_BUCKET/lounge/" | sort | tail -n 1')
    if [ -z "$GZ" ]; then
      echo "No backups found in the bucket." >&2
      exit 1
    fi
  fi
  # The name ends up inside SQL and shell commands, so only accept names backup-db.sh produces.
  if ! [[ "$GZ" =~ ^Lounge_[0-9]{8}-[0-9]{6}\.bak\.gz$ ]]; then
    echo "Not a backup in the bucket, and no such local file: $GZ" >&2
    echo "(bucket backups are named Lounge_YYYYMMDD-HHMMSS.bak.gz; run without arguments to list them)" >&2
    exit 1
  fi
  SOURCE="$GZ from the bucket"
  BAK="${GZ%.gz}"
fi
BAK_PATH="$BACKUP_DIR/$BAK"

if [ ! -t 0 ]; then
  echo "Run this interactively: it asks for confirmation before replacing the database." >&2
  exit 1
fi
echo "This REPLACES the current Lounge database with the backup: $SOURCE"
echo "Anything written since that backup will be lost. (To keep a copy of the current data, run deploy/backup-db.sh first.)"
read -r -p "Type yes to continue: " answer
if [ "$answer" != "yes" ]; then
  echo "Cancelled."
  exit 1
fi

echo "$(date -u +%FT%TZ) starting restore of $SOURCE"

# 1. Make sure SQL Server is up, and that it can write to the backup volume (it starts out owned by root).
docker compose up -d --wait db
docker compose exec -T -u root db chown mssql "$BACKUP_DIR"

# Delete the copied/downloaded file whether the restore succeeds or fails, so it doesn't fill the disk.
cleanup() {
  local status=$?
  docker compose exec -T -u root db rm -f "$BAK_PATH" "$BAK_PATH.gz" || true
  if [ $status -ne 0 ]; then
    echo "$(date -u +%FT%TZ) RESTORE FAILED (see the error above)." >&2
    echo "If it failed after 'Restoring...', the site is stopped: fix the problem and run this again," >&2
    echo "or restore a different backup. 'docker compose up -d' starts the site again." >&2
  fi
}
trap cleanup EXIT

# 2. Get the backup into the shared backup volume as $BAK_PATH.
if [ -n "$LOCAL_FILE" ]; then
  if [ "$GZIPPED" = true ]; then
    docker compose cp "$LOCAL_FILE" "db:$BAK_PATH.gz"
    docker compose exec -T -u root db gunzip -f "$BAK_PATH.gz"
  else
    docker compose cp "$LOCAL_FILE" "db:$BAK_PATH"
  fi
  # docker cp creates the file as root; SQL Server (user mssql) must be able to read it.
  docker compose exec -T -u root db chown mssql "$BAK_PATH"
else
  in_rclone -e GZ="$GZ" --entrypoint sh backup-upload -c '
    set -e
    rclone copy "r2:$BACKUP_R2_BUCKET/lounge/$GZ" /backups/
    gunzip -f "/backups/$GZ"'
fi

# 3. Check the file is a complete, readable backup before touching the database (the site is still up).
echo "Verifying backup file..."
sql "RESTORE VERIFYONLY FROM DISK = N'$BAK_PATH' WITH CHECKSUM"

# 4. Stop the app, then restore. SINGLE_USER disconnects anything else still connected (CloudBeaver, sqlcmd...),
#    which would otherwise make RESTORE fail with "database in use".
docker compose stop web
echo "Restoring (the site is down until this finishes)..."
sql "IF DB_ID('Lounge') IS NOT NULL ALTER DATABASE [Lounge] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE [Lounge] FROM DISK = N'$BAK_PATH' WITH REPLACE, CHECKSUM;
ALTER DATABASE [Lounge] SET MULTI_USER;"

# 5. Start everything again. `up` runs migrate first, which applies any migrations newer than the backup;
#    web then reloads its in-memory cache from the restored data (the site shows maintenance until it's loaded).
docker compose up -d

echo "$(date -u +%FT%TZ) restored $SOURCE"
