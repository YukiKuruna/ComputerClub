using Microsoft.EntityFrameworkCore;

namespace DAL;

public static class SchemaUpgrade
{
    public static void Apply(ClubContext context)
    {
        using var tx = context.Database.BeginTransaction();
        context.Database.ExecuteSqlRaw("""
            SELECT pg_advisory_xact_lock(345712801);
            -- Таблица старой версии нужна только как отметка об обновлении тарифов.
            CREATE TABLE IF NOT EXISTS club_rules (id integer PRIMARY KEY, gap integer NOT NULL, cleaning integer NOT NULL);
            ALTER TABLE tariffs ADD COLUMN IF NOT EXISTS night_only boolean NOT NULL DEFAULT false;
            ALTER TABLE game_sessions ADD COLUMN IF NOT EXISTS client_name text,
                ADD COLUMN IF NOT EXISTS client_phone text;
            ALTER TABLE payments ADD COLUMN IF NOT EXISTS for_session_id integer REFERENCES game_sessions(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS extra_minutes integer NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS metered boolean NOT NULL DEFAULT false,
                ADD COLUMN IF NOT EXISTS breakdown text NOT NULL DEFAULT '';
            CREATE INDEX IF NOT EXISTS "IX_payments_for_session_id" ON payments(for_session_id);
            -- Дополняем прайс один раз при переходе со старой схемы, не меняя существующие цены.
            INSERT INTO tariffs(zone_id,name,duration_minutes,price,is_active,night_only)
            SELECT t.zone_id,p.title,p.minutes,t.price*p.factor,true,p.minutes=540
            FROM tariffs t CROSS JOIN (VALUES ('Ночь',540,5),('Сутки',1440,9)) AS p(title,minutes,factor)
            WHERE t.duration_minutes=60 AND t.is_active AND NOT EXISTS (SELECT 1 FROM club_rules)
              AND NOT EXISTS (SELECT 1 FROM tariffs x WHERE x.zone_id=t.zone_id AND x.duration_minutes=p.minutes);
            INSERT INTO club_rules(id,gap,cleaning) VALUES(1,30,10) ON CONFLICT DO NOTHING;
            """);
        tx.Commit();
    }
}
