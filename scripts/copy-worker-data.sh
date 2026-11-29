#!/usr/bin/env bash
# Kopiert Twitch-Daten lesend aus einer anderen Worker-Datenbank in die lokale (Schritt 10.1, E-070).
# Zum Ausprobieren von Katalog und Creator-Vorschau mit echten Zahlen, z. B. aus der laufenden Studie.
#
#   ./scripts/copy-worker-data.sh <Container> [--yes]
#   ./scripts/copy-worker-data.sh twitch-worker-db-1
#
# Quelle: ein PostgreSQL-Container mit Datenbank und Benutzer "twitch" (anders über SOURCE_DB und SOURCE_USER).
#   - Die Sitzung dort ist schreibgeschützt (default_transaction_read_only). An der Quelle ändert sich nichts.
#   - Kopiert werden nur vollständige Runden, damit keine halbe Runde dabei ist, die gerade geschrieben wird.
#   - Zugangsdaten braucht es nicht: psql läuft im Container der Quelle.
# Ziel: Datenbank "twitch" dieses Compose-Projekts (Dienst db). Ihre bisherigen Proben werden ERSETZT, sonst
#   zählten Runden aus demselben Zeitraum doppelt. Alles in einer Transaktion: Bricht etwas ab, bleibt das Ziel wie es war.
# Zusätzliche Compose-Optionen (z. B. -p oder --env-file) über COMPOSE_ARGS.
set -euo pipefail
cd "$(dirname "$0")/../deploy"

source_container=${1:-}
yes=${2:-}
if [ -z "$source_container" ] || [ "$source_container" = "--yes" ]; then
  echo "Aufruf: ./scripts/copy-worker-data.sh <Container der Quelle> [--yes]"
  echo "Laufende PostgreSQL-Container:"
  docker ps --filter ancestor=postgres --format '  {{.Names}}' || true
  exit 2
fi

source_db=${SOURCE_DB:-twitch}
source_user=${SOURCE_USER:-twitch}

compose() { docker compose ${COMPOSE_ARGS:-} "$@"; }

# Git Bash unter Windows würde Argumente, die wie Pfade aussehen, umschreiben.
export MSYS_NO_PATHCONV=1

source_psql() {
  docker exec -i -e PGOPTIONS='-c default_transaction_read_only=on' "$source_container" \
    psql -U "$source_user" -d "$source_db" -v ON_ERROR_STOP=1 -X "$@"
}
target_psql() { compose exec -T db psql -U twitch -d twitch -v ON_ERROR_STOP=1 -X "$@"; }

if compose ps --status running --services | grep -qx worker; then
  echo "Der lokale Worker läuft und schreibt in die Ziel-Datenbank. Erst stoppen: docker compose stop worker" >&2
  exit 1
fi

max_id=$(source_psql -At -c "SELECT coalesce(max(id), 0) FROM snapshots WHERE complete")
echo "Quelle ($source_container): $(source_psql -At -F ' bis ' -c \
  "SELECT count(*) || ' Runden vom ' || coalesce(min(taken_at)::date::text, '-'), coalesce(max(taken_at)::date::text, '-')
   FROM snapshots WHERE complete AND id <= $max_id")"
echo "Ziel (lokal):           $(target_psql -At -c "SELECT count(*) || ' Runden' FROM snapshots") werden ersetzt."

if [ "$yes" != "--yes" ]; then
  printf 'Fortfahren? [ja/NEIN] '
  read -r answer
  [ "$answer" = "ja" ] || { echo "Abgebrochen."; exit 1; }
fi

# Ein einziger psql-Aufruf im Ziel liest Befehle und Daten nacheinander von stdin (COPY … FROM STDIN, Ende mit "\.").
# Schlägt das Lesen in der Quelle fehl, folgt ein absichtlicher Fehler: psql bricht ab, die Transaktion wird verworfen.
copy_from_source() {
  source_psql -c "\\copy ($1) TO STDOUT" || { printf '\\.\nSELECT 1/0; -- Quelle fehlgeschlagen\n'; return 1; }
  printf '\\.\n'
}

{
  echo "BEGIN;"
  echo "TRUNCATE stream_samples, snapshots;"
  echo "COPY snapshots FROM STDIN;"
  copy_from_source "SELECT * FROM snapshots WHERE complete AND id <= $max_id"
  echo "COPY stream_samples FROM STDIN;"
  copy_from_source "SELECT s.* FROM stream_samples s JOIN snapshots n ON n.id = s.snapshot_id WHERE n.complete AND n.id <= $max_id"
  echo "SELECT setval('snapshots_id_seq', coalesce((SELECT max(id) FROM snapshots), 1));"
  echo "COMMIT;"
} | target_psql -q -o /dev/null

target_psql -q -c "ANALYZE snapshots" -c "ANALYZE stream_samples"
echo "Fertig: $(target_psql -At -c "SELECT (SELECT count(*) FROM snapshots) || ' Runden, ' || count(*) || ' Proben, ' || count(DISTINCT user_id) || ' Kanäle' FROM stream_samples")."
