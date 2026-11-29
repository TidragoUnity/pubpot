-- 002: Die Web-App (Benutzer "pubpot") darf Zuschauerzahlen lesen, sonst nichts (Schritt 8.6, E-067).
-- Nur SELECT auf die zwei Tabellen, die "Deine Spiele" braucht. Kein Schreiben, kein Zugriff auf schema_migrations.
-- Läuft als Besitzer der Datenbank (Benutzer "twitch"), der diese Rechte vergeben darf.
--
-- Robust für jede Umgebung: Gilt für die aktuelle Datenbank (nicht fest "twitch"), und ohne Benutzer "pubpot"
-- (Worker allein, Tests des Workers) passiert nichts. Sonst bräche die Migration ab und der Worker startete nicht.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pubpot') THEN
        EXECUTE format('GRANT CONNECT ON DATABASE %I TO pubpot', current_database());
        GRANT USAGE ON SCHEMA public TO pubpot;
        GRANT SELECT ON snapshots, stream_samples TO pubpot;
    END IF;
END
$$;

-- Für die Admin-Vorschau (Suche nach Kanalname) und die Beispielrechnung (alle Zuschauer eines Spiels).
CREATE INDEX IF NOT EXISTS ix_samples_login ON stream_samples (user_login);
CREATE INDEX IF NOT EXISTS ix_samples_game  ON stream_samples (game_id);
