#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
env_file="$script_dir/.env"
data_dir=/srv/wardrobe

if ! mountpoint -q "$data_dir"; then
    printf 'Refusing to start: %s is not a mounted persistent volume.\n' "$data_dir" >&2
    exit 1
fi
if [[ ! -f "$env_file" || -L "$env_file" ]]; then
    printf 'Missing or unsafe deployment secrets file: %s\n' "$env_file" >&2
    exit 1
fi
permissions="$(stat -c '%a' "$env_file")"
if (( (8#$permissions & 077) != 0 )); then
    printf 'Refusing to start: %s must not be accessible to group or others (chmod 600).\n' "$env_file" >&2
    exit 1
fi

mkdir -p "$data_dir/postgres" "$data_dir/photos"
docker compose --env-file "$env_file" -f "$script_dir/compose.yaml" config --quiet
docker compose --env-file "$env_file" -f "$script_dir/compose.yaml" up -d --build
