// Lasttest des Admin-Bereichs (Schritt 12.3, E-083). Start über ./scripts/loadtest.sh admin, nicht direkt.
//
// Die schwersten Seiten der App: Katalog und Spieleseite mit Abnahmekurve, 30 Tagen Erfolgsmessung (Steam und
// Twitch pro Stunde) und Reichweiten-Rechner. Jede lädt Daten aus beiden Datenbanken.
//
// Anmeldung genau einmal in setup(): Das Passwort kommt aus der Umgebung (LOADTEST_ADMIN_PASSWORD), steht in keiner
// Datei und wird nie ausgegeben. Alle virtuellen Nutzer teilen sich danach die Sitzung (Cookie). So bleibt es bei
// einem einzigen Login, die Sperre nach Fehlversuchen und das Limit für Logins pro IP werden nicht berührt.

import http from 'k6/http';
import { check, fail, sleep } from 'k6';

const BASE = 'https://localhost';
const COOKIE = '__Host-pubpot-admin';
const USERS = parseInt(__ENV.USERS || '5', 10);
const DURATION = __ENV.DURATION || '2m';
const GAME = __ENV.LOADTEST_GAME || '730';

export const options = {
  // Wenige Admins gleichzeitig, aber jede Seite ist teuer.
  stages: [{ duration: '30s', target: USERS }, { duration: DURATION, target: USERS }, { duration: '10s', target: 0 }],
  insecureSkipTLSVerify: true,
  userAgent: 'PubPot-Lasttest/1.0 (k6)',
  thresholds: {
    http_req_duration: ['p(95)<300'],
    http_req_failed: ['rate<0.01'],
    checks: ['rate>0.99'],
    'http_req_duration{name:catalog}': ['p(95)<300'],
    'http_req_duration{name:game_full}': ['p(95)<300'],
    'http_req_duration{name:game_week}': ['p(95)<300'],
    'http_req_duration{name:signups}': ['p(95)<300'],
  },
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

export function setup() {
  const user = __ENV.LOADTEST_ADMIN_USER || 'admin';
  const password = __ENV.LOADTEST_ADMIN_PASSWORD;
  if (!password) {
    fail('Kein Admin-Passwort (LOADTEST_ADMIN_PASSWORD).');
  }

  // Formular holen: Antiforgery-Token im Feld, das passende Cookie merkt sich k6 selbst.
  const form = http.get(`${BASE}/admin/login`, { tags: { kind: 'login', name: 'login' } });
  const token = form.html().find('input[name="__RequestVerificationToken"]').attr('value');
  if (form.status !== 200 || !token) {
    fail(`Login-Seite nicht erreichbar (Status ${form.status}).`);
  }

  // Ohne Weiterleitung folgen: Ein Erfolg ist 302 mit Sitzungs-Cookie, ein Fehlversuch 200 mit Fehlermeldung.
  const login = http.post(
    `${BASE}/admin/login`,
    { Username: user, Password: password, ReturnUrl: '', __RequestVerificationToken: token },
    { redirects: 0, tags: { kind: 'login', name: 'login' } },
  );
  const session = (login.cookies[COOKIE] || []).find((c) => c.value);
  if (login.status !== 302 || !session) {
    fail(`Anmeldung fehlgeschlagen (Status ${login.status}). Benutzername und Passwort prüfen, nach mehreren Fehlversuchen ist der Login kurz gesperrt.`);
  }

  const game = http.get(`${BASE}/admin/catalog/${GAME}`, { headers: { Cookie: `${COOKIE}=${session.value}` }, redirects: 0, tags: { kind: 'login', name: 'precheck' } });
  if (game.status !== 200) {
    fail(`Spiel ${GAME} ist nicht im Katalog (Status ${game.status}). Mit LOADTEST_GAME=<App-ID> ein anderes wählen.`);
  }

  return { session: session.value };
}

function adminPage(data, path, name, marker) {
  // Keine Weiterleitungen: Landet eine Anfrage auf der Login-Seite, ist die Sitzung weg, und das soll als Fehler zählen.
  const response = http.get(`${BASE}${path}`, {
    headers: { Cookie: `${COOKIE}=${data.session}`, Accept: 'text/html' },
    redirects: 0,
    tags: { kind: 'admin', name },
  });
  check(response, {
    [`${name}: Status 200`]: (r) => r.status === 200,
    [`${name}: erwarteter Inhalt`]: (r) => typeof r.body === 'string' && r.body.includes(marker),
  });
}

function think(min, max) {
  sleep(min + Math.random() * (max - min));
}

export default function (data) {
  adminPage(data, '/admin', 'signups', '<h1>Anmeldungen</h1>');
  think(2, 5);
  adminPage(data, '/admin/catalog', 'catalog', '<h1>Katalog');
  think(2, 5);
  // Die teuerste Variante: Kurve, 30 Tage Erfolgsmessung, Rechner auf 30 Tage.
  adminPage(data, `/admin/catalog/${GAME}?curve=A&days=30&range=30`, 'game_full', 'id="success"');
  think(3, 8);
  adminPage(data, `/admin/catalog/${GAME}`, 'game_week', 'id="test-creators"');
  think(3, 8);
}
