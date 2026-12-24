-- Seed data. Safe to run again: it never duplicates rows or overwrites menu edits.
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

-- Starter menu from the design, only into an empty menu.
INSERT INTO menu_items (name, category, description, price_s, price_m, price_l, is_free, on_menu, sort_order)
SELECT * FROM (VALUES
    ROW('Green Boost',      'Juice',         'Apple, spinach, cucumber and lemon.',  19, 24, 29, FALSE, TRUE,  1),
    ROW('Carrot Ginger',    'Juice',         'Carrot, orange and fresh ginger.',     18, 23, 28, FALSE, TRUE,  2),
    ROW('Citrus Mint',      'Juice',         'Orange, grapefruit and fresh mint.',   18, 23, 28, FALSE, TRUE,  3),
    ROW('Tropical Sunrise', 'Smoothie',      'Mango, pineapple and passion fruit.',  21, 26, 31, FALSE, TRUE,  4),
    ROW('Berry Blast',      'Smoothie',      'Strawberry, blueberry and banana.',    21, 26, 31, FALSE, TRUE,  5),
    ROW('Banana Date',      'Smoothie',      'Banana, dates and almond milk.',       20, 25, 30, FALSE, TRUE,  6),
    ROW('Date Tahini',      'Protein shake', 'Banana, dates, tahini and oat milk.',  24, 29, 34, FALSE, TRUE,  7),
    ROW('Peanut Power',     'Protein shake', 'Peanut butter, banana and cocoa.',     24, 29, 34, FALSE, TRUE,  8),
    ROW('Vanilla Oat',      'Protein shake', 'Oats, vanilla, banana and milk.',      24, 29, 34, FALSE, TRUE,  9),
    ROW('Water cup',        'Juice',         'A cup of cold water.',                 NULL, NULL, NULL, TRUE, FALSE, 10)
) AS v (name, category, description, price_s, price_m, price_l, is_free, on_menu, sort_order)
WHERE NOT EXISTS (SELECT 1 FROM menu_items);

INSERT INTO extras (name, price, is_free, sort_order)
SELECT * FROM (VALUES
    ROW('Ginger',  3,    FALSE, 1),
    ROW('Protein', 6,    FALSE, 2),
    ROW('Ice',     NULL, TRUE,  3)
) AS v (name, price, is_free, sort_order)
WHERE NOT EXISTS (SELECT 1 FROM extras);
