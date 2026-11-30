#!/bin/sh
# Lasttest gegen den lokalen Stack (Phase 12, E-080). k6 läuft in Docker, nichts zu installieren.
#
#   ./scripts/loadtest.sh smoke                    1 Nutzer, 30 s: Antwortet alles?
#   ./scripts/loadtest.sh last [--nutzer 50]       langsam hoch auf N Nutzer, 3 Minuten halten, wieder runter
#   ./scripts/loadtest.sh spitze [--nutzer 50]     plötzlich 4 × N Nutzer
#   Optionen: --nutzer N (1 bis 1000), --dauer 3m (Haltezeit, z. B. 90s oder 10m, höchstens 60m)
#
# Ziel ist immer der eigene Stack: k6 teilt das Netzwerk mit dem Caddy-Container, https://localhost ist dort Caddy.
# Es gibt bewusst keine Option für ein anderes Ziel. Nur Seitenaufrufe, keine Formulare.
# Ergebnis: Zusammenfassung im Terminal, dazu JSON in loadtest/results/ (nicht im Git).
# CPU und RAM pro Container: Grafana (Profil "monitoring"), Dashboard „PubPot“.
set -eu
cd "$(dirname "$0")/.."

K6_IMAGE="grafana/k6:2.4.0"

usage() {
  sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//'
}

fail() {
  echo "Fehler: $1" >&2
  exit "${2:-1}"
}

scenario="${1:-}"
case "$scenario" in
  smoke | last | spitze) shift ;;
  -h | --help) usage; exit 0 ;;
  "") usage >&2; exit 2 ;;
  *) echo "Unbekanntes Szenario: $scenario" >&2; usage >&2; exit 2 ;;
esac

users=50
duration=""
while [ $# -gt 0 ]; do
  case "$1" in
    --nutzer) [ $# -ge 2 ] || fail "--nutzer braucht eine Zahl." 2; users="$2"; shift 2 ;;
    --dauer) [ $# -ge 2 ] || fail "--dauer braucht einen Wert, z. B. 3m." 2; duration="$2"; shift 2 ;;
    *) fail "Unbekannte Option: $1 (Hilfe: --help)" 2 ;;
  esac
done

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

if [ "${LOADTEST_CHECK_ONLY:-}" = "1" ]; then
  # Für check.sh: nur die Eingaben prüfen, ohne Docker.
  echo "ok: $scenario, $users Nutzer, Dauer ${duration:-Vorgabe}"
  exit 0
fi

caddy_id=$(cd deploy && docker compose ps -q caddy 2>/dev/null || true)
[ -n "$caddy_id" ] || fail "Caddy läuft nicht. Erst den Stack starten: cd deploy && docker compose up -d"

# Antwortet der Stack über https://localhost? (Sonst ist SITE_DOMAIN nicht localhost oder die App nicht bereit.)
docker exec "$caddy_id" wget -q --no-check-certificate -O - https://localhost/health/ready >/dev/null \
  || fail "Über https://localhost kommt keine Antwort. Läuft die Website? Ist SITE_DOMAIN=localhost?"

stamp=$(date +%Y%m%d-%H%M%S)
mkdir -p loadtest/results
# "pwd -W" liefert unter Git Bash (Windows) einen Pfad, den Docker versteht.
root="$(pwd -W 2>/dev/null || pwd)"

echo "==> Lasttest '$scenario' mit $users Nutzern gegen https://localhost (k6 $K6_IMAGE)"
echo "    CPU, RAM und Antwortzeiten live: http://localhost:3000 (Grafana, Profil monitoring)"

# k6 hat seinen eigenen Container mit eigenen Grenzen, damit der Lastgenerator der App nicht die CPU wegnimmt.
# Exit-Code 99 von k6: Ein Grenzwert ist gerissen. Das Ergebnis ist trotzdem gespeichert.
status=0
MSYS_NO_PATHCONV=1 docker run --rm --network "container:$caddy_id" \
  --cpus 1 --memory 512m \
  -v "$root/loadtest:/loadtest:ro" -v "$root/loadtest/results:/results" \
  -e SCENARIO="$scenario" -e USERS="$users" -e DURATION="$duration" \
  "$K6_IMAGE" run --quiet --summary-export "/results/$stamp-$scenario.json" /loadtest/public.js || status=$?

echo "==> Ergebnis: loadtest/results/$stamp-$scenario.json"
case "$status" in
  0) echo "==> Alle Grenzwerte eingehalten." ;;
  99) echo "==> Mindestens ein Grenzwert gerissen (siehe ✗ oben)." ;;
  *) echo "==> k6 ist mit Code $status abgebrochen." ;;
esac
exit "$status"
