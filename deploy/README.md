# Резервні копії й нагляд за сервером

На сервері: `/root/vypusknyk-plus/ops/` (ці скрипти), налаштування в `/etc/vypusknyk-ops.env`, розклад у `/etc/cron.d/vypusknyk-ops`.
Після зміни скриптів їх треба скопіювати на сервер вручну: `scp deploy/*.sh СЕРВЕР:/root/vypusknyk-plus/ops/`.

- `backup.sh`: щодня о 03:10. База, фото, `.env`, compose і nginx в одному архіві: `/var/backups/vypusknyk-plus`, 30 днів.
  Якщо заповнені `R2_*`, архів шифрується (`age`) і йде в S3-сховище, теж на 30 днів. З 30.12.2026 це Backblaze B2 (назви `R2_*` лишилися від початкового плану), видалений файл там зберігається ще 7 днів.
- `monitor.sh`: кожні 5 хвилин. Лист, коли не відповідає сайт, впав контейнер, закінчується диск, багато помилок чи спроб входу, немає свіжої копії. Другий лист, коли все полагодилось.
- `.github/workflows/watch.yml`: щогодини перевіряє сайт ззовні, на випадок, якщо впав сам сервер.

Архів зі сховища відкриває лише приватний ключ власника. На сервері його немає: якщо ключ загубиться, копії зі сховища не відкрити.

## Налаштування `/etc/vypusknyk-ops.env` (права 600)

`ALERT_EMAIL`, `AGE_RECIPIENT` (публічний ключ), `SITE_1`…`SITE_9` («назва адреса»), `DISK_LIMIT` (90),
`R2_BUCKET`, `R2_ENDPOINT` (`https://s3.eu-central-003.backblazeb2.com`), `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY`.

## Відновлення

Перевірено 27.12.2026: усі таблиці й фото збіглися з робочими.

```bash
age -d -i КЛЮЧ -o copy.tar vypusknyk-ДАТА.tar.age   # лише для копії зі сховища
mkdir copy && tar -C copy -xf copy.tar && cd copy && sha256sum -c SHA256SUMS

# Новий сервер: спершу env → prod/.env (права 600), docker-compose.yml, образ MinIO, потім лише база й сховище
# Образ MinIO з /root/minio-image-*.tar.gz завантажується з тегом latest, а compose чекає тег версії:
docker load -i minio-image-RELEASE.2025-09-07.tar.gz
docker tag minio/minio:latest minio/minio:RELEASE.2025-09-07T16-13-09Z
docker compose up -d db minio

docker compose stop api
docker exec -i prod-db-1 sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --no-owner --exit-on-error' < db.dump

docker compose stop minio
tar -C "$(docker volume inspect prod_minio_data -f '{{.Mountpoint}}')" -xzf minio.tgz
docker compose start minio && docker compose up -d api
```

Перед відновленням поверх робочої бази зробити ще одну копію: `backup.sh`.
