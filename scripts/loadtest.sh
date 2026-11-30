#!/bin/sh
# Lasttest gegen den lokalen Stack (Phase 12, E-080). k6 läuft in Docker, nichts zu installieren.
#
#   ./scripts/loadtest.sh smoke                    1 Nutzer, 30 s: Antwortet alles?
#   ./scripts/loadtest.sh last [--nutzer 50]       langsam hoch auf N Nutzer, 3 Minuten halten, wieder runter
#   ./scripts/loadtest.sh spitze [--nutzer 50]     plötzlich 4 × N Nutzer
#   ./scripts/loadtest.sh admin [--nutzer 5]       Admin-Bereich: Katalog und Spieleseite (2 Minuten halten)
#       Passwort aus LOADTEST_ADMIN_PASSWORD oder verdeckt abgefragt. Benutzer: LOADTEST_ADMIN_USER (admin),
#       Spiel: LOADTEST_GAME (730). Das Passwort steht nie in einer Datei, einem Log oder einem Ergebnis.
#   Optionen: --nutzer N (1 bis 1000), --dauer 3m (Haltezeit, z. B. 90s oder 10m, höchstens 60m),
#             --ohne-grenzen (volle Leistung des PCs statt VPS-Größe)
#
# Standardmäßig bekommen Website, Datenbank und Caddy nur CPU und RAM wie auf dem VPS (deploy/compose.loadtest.yaml).
# Dafür starten die drei Container neu, danach wieder ohne Grenzen, auch bei Fehlern oder Strg+C.
# Ziel ist immer der eigene Stack: k6 teilt das Netzwerk mit dem Caddy-Container, https://localhost ist dort Caddy.
# Es gibt bewusst keine Option für ein anderes Ziel. Nur Seitenaufrufe, keine Formulare (außer dem einen Admin-Login).
# Ergebnis: Zusammenfassung im Terminal, dazu JSON in loadtest/results/ (nicht im Git).
# CPU und RAM pro Container: Grafana (Profil "monitoring"), Dashboard „PubPot“.
set -eu
cd "$(dirname "$0")/.."

K6_IMAGE="grafana/k6:2.4.0"

usage() {
  sed -n '2,18p' "$0" | sed 's/^# \{0,1\}//'
}

fail() {
  echo "Fehler: $1" >&2
  exit "${2:-1}"
}

scenario="${1:-}"
case "$scenario" in
  smoke | last | spitze | admin) shift ;;
  -h | --help) usage; exit 0 ;;
  "") usage >&2; exit 2 ;;
  *) echo "Unbekanntes Szenario: $scenario" >&2; usage >&2; exit 2 ;;
esac

users=""
duration=""
limits=1
while [ $# -gt 0 ]; do
  case "$1" in
    --ohne-grenzen) limits=0; shift ;;
    --nutzer) [ $# -ge 2 ] || fail "--nutzer braucht eine Zahl." 2; users="$2"; shift 2 ;;
    --dauer) [ $# -ge 2 ] || fail "--dauer braucht einen Wert, z. B. 3m." 2; duration="$2"; shift 2 ;;
    *) fail "Unbekannte Option: $1 (Hilfe: --help)" 2 ;;
  esac
done

# Vorgabe: Admin-Seiten sind teuer und haben nur wenige Nutzer gleichzeitig.
if [ -z "$users" ]; then
  if [ "$scenario" = admin ]; then users=5; else users=50; fi
fi

# Nur ganze Zahlen von 1 bis 1000, keine führende Null.
case "$users" in
  "" | 0* | *[!0-9]*) fail "--nutzer muss eine Zahl von 1 bis 1000 sein." 2 ;;
esac
[ "$users" -le 1000 ] || fail "--nutzer muss eine Zahl von 1 bis 1000 sein." 2

if [ -n "$duration" ]; then
  case "$duration" in
    *[!0-9sm]* | [sm]* | *[0-9] | *s*m* | *m*s* | *[sm][sm]*) fail "--dauer wie 90s oder 10m angeben." 2 ;;
  esac
  amount=${duration%[sm]}
  case "$amount" in "" | 0* | *[!0-9]*) fail "--dauer wie 90s oder 10m angeben." 2 ;; esac
  case "$duration" in
    *m) seconds=$((amount * 60)) ;;
    *) seconds=$amount ;;
  esac
  [ "$seconds" -le 3600 ] || fail "--dauer höchstens 60m." 2
fi

script=public.js
if [ "$scenario" = admin ]; then
  script=admin.js
  game="${LOADTEST_GAME:-730}"
  case "$game" in "" | 0* | *[!0-9]*) fail "LOADTEST_GAME muss eine Steam-App-ID sein (nur Ziffern)." 2 ;; esac
  [ "${#game}" -le 10 ] || fail "LOADTEST_GAME muss eine Steam-App-ID sein (nur Ziffern)." 2
  if [ -z "${LOADTEST_ADMIN_PASSWORD:-}" ]; then
    # Verdeckt abfragen statt auf der Kommandozeile: Dort landete das Passwort in der Shell-Historie.
    [ -t 0 ] || fail "Kein Admin-Passwort: LOADTEST_ADMIN_PASSWORD setzen oder im Terminal starten." 2
    printf "Admin-Passwort (wird nicht angezeigt): " >&2
    stty -echo
    IFS= read -r LOADTEST_ADMIN_PASSWORD || true
    stty echo
    printf "\n" >&2
    [ -n "$LOADTEST_ADMIN_PASSWORD" ] || fail "Kein Admin-Passwort eingegeben." 2
  fi
  # Nur an den k6-Container weiterreichen (über die Umgebung, nie als Argument: das sähe man in der Prozessliste).
  export LOADTEST_ADMIN_PASSWORD LOADTEST_GAME="$game"
  export LOADTEST_ADMIN_USER="${LOADTEST_ADMIN_USER:-admin}"
fi

if [ "${LOADTEST_CHECK_ONLY:-}" = "1" ]; then
  # Für check.sh: nur die Eingaben prüfen, ohne Docker.
  echo "ok: $scenario, $users Nutzer, Dauer ${duration:-Vorgabe}, Grenzen $limits"
  exit 0
fi

# Dieselben Dateien, die "docker compose" in deploy/ von selbst lädt, dazu die Grenzen.
LIMITED_SERVICES="web db caddy"
compose_normal() { (cd deploy && docker compose -f compose.yaml -f compose.override.yaml "$@"); }
compose_limited() { (cd deploy && docker compose -f compose.yaml -f compose.override.yaml -f compose.loadtest.yaml "$@"); }

[ -n "$(compose_normal ps -q caddy 2>/dev/null || true)" ] \
  || fail "Caddy läuft nicht. Erst den Stack starten: cd deploy && docker compose up -d"

restored=1
restore() {
  [ "$restored" = 0 ] || return 0
  restored=1
  echo "==> Normalzustand: $LIMITED_SERVICES wieder ohne Grenzen (Neustart) ..."
  # shellcheck disable=SC2086
  compose_normal up -d --no-deps --wait $LIMITED_SERVICES >/dev/null 2>&1 \
    && echo "==> Normalzustand wiederhergestellt." \
    || echo "Fehler: Zurücksetzen fehlgeschlagen. Von Hand: cd deploy && docker compose up -d" >&2
}

if [ "$limits" = 1 ]; then
  echo "==> Grenzen wie auf dem VPS: web 0,85 CPU / 1 GB, db 0,3 CPU / 1 GB, caddy 0,35 CPU / 256 MB (Neustart) ..."
  restored=0
  trap restore EXIT
  # Strg+C oder Beenden: über EXIT aufräumen.
  trap 'exit 130' INT TERM
  # shellcheck disable=SC2086
  compose_limited up -d --no-deps --wait $LIMITED_SERVICES >/dev/null 2>&1 \
    || fail "Neustart mit Grenzen fehlgeschlagen. Status: cd deploy && docker compose ps"
fi

# Nach einem Neustart hat Caddy eine neue ID, darum erst jetzt.
caddy_id=$(compose_normal ps -q caddy)

# Antwortet der Stack über https://localhost? (Sonst ist SITE_DOMAIN nicht localhost oder die App nicht bereit.)
docker exec "$caddy_id" wget -q --no-check-certificate -O - https://localhost/health/ready >/dev/null \
  || fail "Über https://localhost kommt keine Antwort. Läuft die Website? Ist SITE_DOMAIN=localhost?"

stamp=$(date +%Y%m%d-%H%M%S)
mkdir -p loadtest/results
# "pwd -W" liefert unter Git Bash (Windows) einen Pfad, den Docker versteht.
root="$(pwd -W 2>/dev/null || pwd)"

echo "==> Lasttest '$scenario' mit $users Nutzern gegen https://localhost ($( [ "$limits" = 1 ] && echo "mit VPS-Grenzen" || echo "ohne Grenzen" ), k6 $K6_IMAGE)"
echo "    CPU, RAM und Antwortzeiten live: http://localhost:3000 (Grafana, Profil monitoring)"

# k6 hat seinen eigenen Container mit eigenen Grenzen, damit der Lastgenerator der App nicht die CPU wegnimmt.
# Exit-Code 99 von k6: Ein Grenzwert ist gerissen. Das Ergebnis ist trotzdem gespeichert.
status=0
MSYS_NO_PATHCONV=1 docker run --rm --network "container:$caddy_id" \
  --cpus 1 --memory 512m \
  -v "$root/loadtest:/loadtest:ro" -v "$root/loadtest/results:/results" \
  -e SCENARIO="$scenario" -e USERS="$users" -e DURATION="$duration" \
  -e LOADTEST_ADMIN_USER -e LOADTEST_ADMIN_PASSWORD -e LOADTEST_GAME \
  "$K6_IMAGE" run --quiet --summary-export "/results/$stamp-$scenario.json" "/loadtest/$script" || status=$?

echo "==> Ergebnis: loadtest/results/$stamp-$scenario.json"
case "$status" in
  0) echo "==> Alle Grenzwerte eingehalten." ;;
  99) echo "==> Mindestens ein Grenzwert gerissen (siehe ✗ oben)." ;;
  *) echo "==> k6 ist mit Code $status abgebrochen." ;;
esac
exit "$status"
