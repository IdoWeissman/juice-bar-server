-- Seed data: coupon, punch-card size and pickup slots. Safe to run again: it never duplicates rows,
-- and it leaves the menu alone (the starter menu is in starter-menu.sql, which runs once).
-- Re-run it on a new day to create that day's pickup slots (see README).
-- Dates use the database's CURDATE(); docker-compose.yml sets TZ=Asia/Jerusalem.

INSERT INTO settings (id, punch_card_size) VALUES (1, 10)
ON DUPLICATE KEY UPDATE id = id;

INSERT INTO coupons (code, percent_off, active) VALUES ('FRESH10', 10.00, TRUE)
ON DUPLICATE KEY UPDATE percent_off = 10.00, active = TRUE;

-- 10-minute slots from 08:00 to 19:50, today and tomorrow, 5 orders each.
INSERT IGNORE INTO pickup_slots (starts_at, capacity)
WITH RECURSIVE n AS (SELECT 0 AS i UNION ALL SELECT i + 1 FROM n WHERE i < 71)
SELECT TIMESTAMP(d.day, '08:00:00') + INTERVAL n.i * 10 MINUTE, 5
FROM n CROSS JOIN (SELECT CURDATE() AS day UNION ALL SELECT CURDATE() + INTERVAL 1 DAY) AS d;
