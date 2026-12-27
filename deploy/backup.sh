#!/usr/bin/env bash
# Daily copy of the shop: database, photos, settings. Runs from cron, see deploy/README.md
# Local copies stay on the server, encrypted ones go to Cloudflare R2. Only the owner has the key that opens them.
set -Eeuo pipefail
umask 077
. "$(dirname "$(readlink -f "$0")")/lib.sh"

DIR=/var/backups/vypusknyk-plus
KEEP_DAYS=30
mkdir -p "$DIR"; chmod 700 "$DIR"
exec 9> "$DIR/.lock"; flock -n 9 || { echo "another copy is running"; exit 1; }

NAME=vypusknyk-$(date +%F-%H%M)
WORK=$(mktemp -d "$DIR/.work-XXXXXX")
STEP=start
trap 'rm -rf "$WORK"' EXIT
trap 'trap - ERR; echo "$(date "+%F %T") FAILED: $STEP"; notify "Випускник+: резервна копія не створилась" "Крок: $STEP. Журнал на сервері: /var/log/vypusknyk-backup.log" || true; exit 1' ERR

STEP="database"
docker exec prod-db-1 sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" --format=custom' > "$WORK/db.dump"
# An unreadable or empty dump must not pass for a copy
docker exec -i prod-db-1 pg_restore --list < "$WORK/db.dump" > "$WORK/db.list"
grep -q 'TABLE DATA public Orders ' "$WORK/db.list"

STEP="photos"
tar -C "$(docker volume inspect prod_minio_data -f '{{.Mountpoint}}')" -czf "$WORK/minio.tgz" .

STEP="settings"
cp "$PROD/.env" "$WORK/env"
cp "$PROD/docker-compose.yml" "$WORK/"
cp /etc/nginx/sites-available/vypusknyk "$WORK/nginx-vypusknyk"
(cd "$WORK" && sha256sum db.dump minio.tgz env docker-compose.yml nginx-vypusknyk > SHA256SUMS)

STEP="archive"
tar -C "$WORK" -cf "$DIR/$NAME.tar.part" db.dump minio.tgz env docker-compose.yml nginx-vypusknyk SHA256SUMS
mv "$DIR/$NAME.tar.part" "$DIR/$NAME.tar"

BUCKET=$(value "$OPS" R2_BUCKET)
if [ -n "$BUCKET" ]; then
  STEP="encryption"
  age -r "$(value "$OPS" AGE_RECIPIENT)" -o "$WORK/$NAME.tar.age" "$DIR/$NAME.tar"
  STEP="sending to R2"
  export RCLONE_CONFIG=/dev/null RCLONE_CONFIG_R2_TYPE=s3 RCLONE_CONFIG_R2_PROVIDER=Cloudflare RCLONE_CONFIG_R2_NO_CHECK_BUCKET=true
  RCLONE_CONFIG_R2_ENDPOINT=$(value "$OPS" R2_ENDPOINT); export RCLONE_CONFIG_R2_ENDPOINT
  RCLONE_CONFIG_R2_ACCESS_KEY_ID=$(value "$OPS" R2_ACCESS_KEY_ID); export RCLONE_CONFIG_R2_ACCESS_KEY_ID
  RCLONE_CONFIG_R2_SECRET_ACCESS_KEY=$(value "$OPS" R2_SECRET_ACCESS_KEY); export RCLONE_CONFIG_R2_SECRET_ACCESS_KEY
  rclone copyto "$WORK/$NAME.tar.age" "r2:$BUCKET/$NAME.tar.age"
  rclone lsf "r2:$BUCKET" --include "$NAME.tar.age" | grep -q .
  STEP="removing old copies from R2"
  rclone delete "r2:$BUCKET" --min-age ${KEEP_DAYS}d --include 'vypusknyk-*.tar.age'
  date +%s > "$DIR/.last-remote"
fi

STEP="removing old copies"
find "$DIR" -maxdepth 1 -name 'vypusknyk-*.tar' -mtime +$KEEP_DAYS -delete
date +%s > "$DIR/.last-ok"
echo "$(date '+%F %T') ok: $NAME.tar $(stat -c %s "$DIR/$NAME.tar") bytes$([ -n "$BUCKET" ] && echo ', sent to R2' || echo ', NOT sent anywhere: no R2 settings')"
