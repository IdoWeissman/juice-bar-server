-- Starter menu from the design. Runs once, when the database is first created: running it again would
-- duplicate the menu, and staff may have removed items on purpose.
INSERT INTO menu_items (name, category, description, price_s, price_m, price_l, is_free, on_menu, sort_order)
VALUES
    ('Green Boost',      'Juice',         'Apple, spinach, cucumber and lemon.',  19, 24, 29, FALSE, TRUE,  1),
    ('Carrot Ginger',    'Juice',         'Carrot, orange and fresh ginger.',     18, 23, 28, FALSE, TRUE,  2),
    ('Citrus Mint',      'Juice',         'Orange, grapefruit and fresh mint.',   18, 23, 28, FALSE, TRUE,  3),
    ('Tropical Sunrise', 'Smoothie',      'Mango, pineapple and passion fruit.',  21, 26, 31, FALSE, TRUE,  4),
    ('Berry Blast',      'Smoothie',      'Strawberry, blueberry and banana.',    21, 26, 31, FALSE, TRUE,  5),
    ('Banana Date',      'Smoothie',      'Banana, dates and almond milk.',       20, 25, 30, FALSE, TRUE,  6),
    ('Date Tahini',      'Protein shake', 'Banana, dates, tahini and oat milk.',  24, 29, 34, FALSE, TRUE,  7),
    ('Peanut Power',     'Protein shake', 'Peanut butter, banana and cocoa.',     24, 29, 34, FALSE, TRUE,  8),
    ('Vanilla Oat',      'Protein shake', 'Oats, vanilla, banana and milk.',      24, 29, 34, FALSE, TRUE,  9),
    ('Water cup',        'Juice',         'A cup of cold water.',                 NULL, NULL, NULL, TRUE, FALSE, 10);

INSERT INTO extras (name, price, is_free, sort_order)
VALUES
    ('Ginger',  3,    FALSE, 1),
    ('Protein', 6,    FALSE, 2),
    ('Ice',     NULL, TRUE,  3);
