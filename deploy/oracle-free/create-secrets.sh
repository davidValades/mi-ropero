#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
env_file="$script_dir/.env"

if [[ -e "$env_file" ]]; then
    printf 'Refusing to overwrite existing %s\n' "$env_file" >&2
    exit 1
fi

read -r -p 'Dominio HTTPS (por ejemplo, ropero.tudominio.es): ' app_domain
app_domain="$(python3 - "$app_domain" <<'PY'
import ipaddress
import re
import sys

domain = sys.argv[1].strip().lower().rstrip(".")
labels = domain.split(".")
valid = len(labels) >= 2 and all(
    len(label) <= 63
    and re.fullmatch(r"[a-z0-9](?:[a-z0-9-]*[a-z0-9])?", label)
    for label in labels
)
try:
    ipaddress.ip_address(domain)
    valid = False
except ValueError:
    pass
if not valid:
    raise SystemExit("Introduce un nombre DNS completo; no uses una IP ni una URL con protocolo.")
print(domain)
PY
)"

postgres_password="$(openssl rand -hex 32)"
bootstrap_token="$(openssl rand -hex 32)"
bootstrap_hash="$(BOOTSTRAP_TOKEN="$bootstrap_token" python3 - <<'PY'
import base64
import hashlib
import os
import secrets

token = os.environ["BOOTSTRAP_TOKEN"].encode("utf-8")
salt = secrets.token_bytes(16)
iterations = 600_000
digest = hashlib.pbkdf2_hmac("sha256", token, salt, iterations, dklen=32)
print("$".join(("v1", str(iterations), base64.b64encode(salt).decode(), base64.b64encode(digest).decode())))
PY
)"

umask 077
{
    printf 'APP_DOMAIN=%s\n' "$app_domain"
    printf 'POSTGRES_PASSWORD=%s\n' "$postgres_password"
    printf "BOOTSTRAP_TOKEN_HASH='%s'\n" "$bootstrap_hash"
    printf 'WARDROBE_DATA_DIR=/srv/wardrobe\n'
} > "$env_file"
chmod 600 "$env_file"

printf '\nSecretos guardados en %s (permisos 600).\n' "$env_file"
printf 'Token de alta inicial (cópialo ahora; no se guarda en el servidor):\n%s\n' "$bootstrap_token"
unset bootstrap_token bootstrap_hash postgres_password
