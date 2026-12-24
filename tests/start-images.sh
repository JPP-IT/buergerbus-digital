#!/usr/bin/env bash
# Starts the two images for the server once with docker-compose.yml, its restrictions and a throwaway database,
# and asks for the start page, its script and the backend. Synthetic data only.
# Usage: tests/start-images.sh <backend image> <frontend image>
set -Eeuo pipefail

(( $# == 2 )) || { echo 'Usage: tests/start-images.sh <backend image> <frontend image>' >&2; exit 2; }
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
work="$(mktemp -d "${TMPDIR:-/tmp}/start-images.XXXXXX")"
export COMPOSE_PROJECT_NAME="buergerbus-images-test-$$"
backend="$COMPOSE_PROJECT_NAME-backend-prod"
frontend="$COMPOSE_PROJECT_NAME-frontend-prod"

cleanup() {
  local result=$?
  # Cleaning up does not change the result.
  set +e
  if (( result != 0 )); then
    docker compose ps --all
    docker compose logs --no-color --tail 100
  fi
  docker compose down --volumes --timeout 5 >/dev/null 2>&1
  docker image rm "$backend" "$frontend" >/dev/null 2>&1
  rm -rf -- "$work"
}
trap cleanup EXIT

cp "$root"/docker-compose*.yml "$work/"
cp -R "$root/docker" "$work/docker"
cd "$work"
# Otherwise the Docker service creates it as root under Linux and it could not be removed.
mkdir -p docker/mariadb/init
# With the external proxy the frontend passes /health on to the backend. The requests come from inside its container.
cat > .env <<'ENV'
COMPOSE_FILE=docker-compose.yml:docker-compose.external.yml
COMPOSE_PROFILES=prod
ASPNETCORE_ENVIRONMENT=Production
PROXY_NETWORK_PREFIX=172.30.253
EXTERNAL_BIND_IP=127.0.0.1
EXTERNAL_PORT=18080
EXTERNAL_PROXY_IP=127.0.0.1
VITE_API_BASE_URL=https://example.invalid
FRONTEND_URL=https://example.invalid
CORS_ALLOWED_ORIGINS=https://example.invalid
DB_NAME=images_test
DB_USER=images_user
DB_PASSWORD=synthetic-user-password
DB_ROOT_PASSWORD=synthetic-root-password
DB_SEED_MAX_ATTEMPTS=10
JWT_SECRET=synthetic-text-for-this-test-run-only
JWT_ISSUER=images-test
JWT_AUDIENCE=images-test
JWT_EXPIRES_MINUTES=20
SEED_ADMIN_EMAIL=admin@example.invalid
SEED_ADMIN_PASSWORD=synthetic-admin-password
SEED_INITIATIVE_NAME=Default
EMAIL_SMTP_HOST=mail.example.invalid
EMAIL_SMTP_PORT=587
EMAIL_FROM_ADDRESS=noreply@example.invalid
EMAIL_FROM_NAME=Test
EMAIL_USE_SSL=false
ENV

# The names Compose looks for, so it takes these images and builds nothing.
docker tag "$1" "$backend"
docker tag "$2" "$frontend"
docker compose up --detach --no-build --wait --wait-timeout 180

for service in backend-prod frontend-prod; do
  [[ "$(docker compose exec -T "$service" id -u)" =~ ^[1-9] ]] || { echo "$service runs as root." >&2; exit 1; }
done
get() { docker compose exec -T frontend-prod busybox wget -q -T 5 -O - "http://127.0.0.1$1"; }
[[ "$(get /health/live)" == Healthy ]] || { echo 'The backend does not answer.' >&2; exit 1; }
[[ "$(get /)" == *'<div id="root">'* ]] || { echo 'The start page is missing.' >&2; exit 1; }
script="$(get / | sed -n 's/.*src="\(\/assets\/[^"]*\.js\)".*/\1/p')"
[[ -n "$script" ]] || { echo 'The start page names no script.' >&2; exit 1; }
docker compose exec -T frontend-prod busybox wget -q -T 5 --header 'Accept-Encoding: gzip' -O - "http://127.0.0.1$script" > script.js.gz
gzip --test script.js.gz || { echo 'The scripts are not compressed.' >&2; exit 1; }
echo 'ok  Both images start without root, the backend and the start page answer, the scripts are compressed'
