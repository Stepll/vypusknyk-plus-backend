# Shared by backup.sh and monitor.sh. Settings: /etc/vypusknyk-ops.env (root only, never in git)
PROD=/root/vypusknyk-plus/prod
OPS=${OPS_ENV:-/etc/vypusknyk-ops.env}

# Reads one value without running the file: passwords there contain shell characters
value() { sed -n "s/^$2=//p" "$1" 2>/dev/null | tail -1 | tr -d '\r'; }

# Sends a letter with the shop's own mail account; the password goes through stdin, not the process list
notify() {
  local env=$PROD/.env host port user pass to
  host=$(value $env EMAIL_SMTP_HOST); port=$(value $env EMAIL_SMTP_PORT)
  user=$(value $env EMAIL_SMTP_USER); pass=$(value $env EMAIL_SMTP_PASSWORD)
  to=$(value "$OPS" ALERT_EMAIL)
  if [ -z "$user" ] || [ -z "$to" ]; then echo "$(date '+%F %T') no mail settings: $1"; return 0; fi
  local letter; letter=$(mktemp)
  {
    printf 'From: <%s>\r\nTo: <%s>\r\nDate: %s\r\n' "$user" "$to" "$(date -R)"
    printf 'Subject: =?UTF-8?B?%s?=\r\n' "$(printf '%s' "$1" | base64 -w0)"
    printf 'MIME-Version: 1.0\r\nContent-Type: text/plain; charset=UTF-8\r\nContent-Transfer-Encoding: base64\r\n\r\n'
    printf '%s\n' "$2" | base64
  } > "$letter"
  local ok=0
  pass=${pass//\\/\\\\}; pass=${pass//\"/\\\"}
  printf 'user = "%s:%s"\n' "$user" "$pass" | curl -sS -K - --max-time 40 --ssl-reqd \
    --url "smtp://${host:-smtp.gmail.com}:${port:-587}" --mail-from "$user" --mail-rcpt "$to" -T "$letter" || ok=1
  rm -f "$letter"
  [ $ok = 0 ] || echo "$(date '+%F %T') letter not sent: $1"
  return $ok
}
