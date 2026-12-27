#!/usr/bin/env bash
# Every 5 minutes: tells by mail when something breaks and when it works again. See deploy/README.md
set -uo pipefail
umask 077
. "$(dirname "$(readlink -f "$0")")/lib.sh"
STATE=${STATE_DIR:-/var/lib/vypusknyk-monitor}; mkdir -p "$STATE"
exec 9> "$STATE/.lock"; flock -n 9 || exit 0

# report KEY "what is wrong, empty if fine" CHECKS_IN_A_ROW: a single hiccup is not a reason for a letter
report() {
  local key=$1 problem=$2 need=$3 n
  if [ -n "$problem" ]; then
    n=$(( $(cat "$STATE/$key.count" 2>/dev/null || echo 0) + 1 )); echo $n > "$STATE/$key.count"
    if [ "$n" -ge "$need" ] && [ ! -e "$STATE/$key.sent" ]; then
      echo "$(date '+%F %T') PROBLEM $key: $problem"
      notify "Випускник+: проблема" "$problem" && touch "$STATE/$key.sent"
    fi
  else
    rm -f "$STATE/$key.count"
    if [ -e "$STATE/$key.sent" ]; then
      echo "$(date '+%F %T') OK $key"
      notify "Випускник+: знову працює" "Проблему усунено: $key" && rm -f "$STATE/$key.sent"
    fi
  fi
}

site() {
  local code; code=$(curl -s -o /dev/null -w '%{http_code}' --max-time 20 "$2")
  [ "$code" = 200 ] && report "$1" "" 2 || report "$1" "Не відповідає $1: $2 (код $code)" 2
}
i=0
while [ $i -lt 9 ]; do i=$((i+1)); s=$(value "$OPS" "SITE_$i"); [ -z "$s" ] || site "${s%% *}" "${s#* }"; done

used=$(df --output=pcent / | tail -1 | tr -dc 0-9)
report disk "$([ "$used" -ge "$(v=$(value "$OPS" DISK_LIMIT); echo "${v:-90}")" ] && echo "Диск сервера заповнено на $used%")" 1

for c in prod-api-1 prod-db-1 prod-minio-1; do
  s=$(docker inspect -f '{{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' $c 2>/dev/null)
  case "$s" in "running healthy"|"running "|"running starting") report $c "" 2;; *) report $c "Контейнер $c: ${s:-немає}" 2;; esac
done

errors=$(docker logs --since 5m prod-api-1 2>&1 | grep -cE '(\[[0-9:]+ (ERR|FTL)\]|^(fail|crit):)')
report errors "$([ "$errors" -ge 20 ] && echo "API: $errors помилок за 5 хвилин")" 1

# Too many wrong passwords for the shop or the admin panel
denied=$(docker logs --since 5m prod-api-1 2>&1 | grep -c 'Too many requests to .*auth')
report logins "$([ "$denied" -ge 30 ] && echo "Схоже на підбір пароля: $denied відхилених спроб входу за 5 хвилин")" 1

last=$(cat /var/backups/vypusknyk-plus/.last-ok 2>/dev/null || echo 0)
report backup "$([ $(( $(date +%s) - last )) -gt 100000 ] && echo "Резервної копії немає понад добу")" 1
if [ -n "$(value "$OPS" R2_BUCKET)" ]; then
  last=$(cat /var/backups/vypusknyk-plus/.last-remote 2>/dev/null || echo 0)
  report backup-r2 "$([ $(( $(date +%s) - last )) -gt 100000 ] && echo "Копія не потрапляла в R2 понад добу")" 1
fi
exit 0
