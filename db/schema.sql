-- Juice bar kiosk schema. Money is DECIMAL(8,2), never floating point.

CREATE TABLE IF NOT EXISTS settings (
    id              TINYINT PRIMARY KEY,
    punch_card_size INT NOT NULL
);

CREATE TABLE IF NOT EXISTS menu_items (
    id          INT AUTO_INCREMENT PRIMARY KEY,
    name        VARCHAR(80)  NOT NULL,
    category    VARCHAR(40)  NOT NULL,
    description VARCHAR(200) NOT NULL DEFAULT '',
    -- NULL prices when the item is free.
    price_s     DECIMAL(8,2) NULL,
    price_m     DECIMAL(8,2) NULL,
    price_l     DECIMAL(8,2) NULL,
    is_free     BOOLEAN NOT NULL DEFAULT FALSE,
    on_menu     BOOLEAN NOT NULL DEFAULT TRUE,
    sort_order  INT NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS extras (
    id         INT AUTO_INCREMENT PRIMARY KEY,
    name       VARCHAR(80)  NOT NULL,
    price      DECIMAL(8,2) NULL,
    is_free    BOOLEAN NOT NULL DEFAULT FALSE,
    sort_order INT NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS coupons (
    code        VARCHAR(40) PRIMARY KEY,
    percent_off DECIMAL(5,2) NOT NULL,
    active      BOOLEAN NOT NULL DEFAULT TRUE
);

-- One row per 10-minute pickup window, in branch local time (Asia/Jerusalem).
-- One booked place = one order.
CREATE TABLE IF NOT EXISTS pickup_slots (
    id        INT AUTO_INCREMENT PRIMARY KEY,
    starts_at DATETIME NOT NULL UNIQUE,
    capacity  INT NOT NULL,
    booked    INT NOT NULL DEFAULT 0,
    CHECK (booked >= 0 AND booked <= capacity)
);

-- Punch card per normalised phone number (digits only).
CREATE TABLE IF NOT EXISTS punch_cards (
    phone   VARCHAR(20) PRIMARY KEY,
    punches INT NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS orders (
    id              INT AUTO_INCREMENT PRIMARY KEY,
    slot_id         INT NOT NULL,
    customer_name   VARCHAR(100) NOT NULL,
    phone           VARCHAR(20)  NOT NULL,
    coupon_code     VARCHAR(40)  NULL,
    coupon_percent  DECIMAL(5,2) NULL,
    subtotal        DECIMAL(8,2) NOT NULL,
    punch_discount  DECIMAL(8,2) NOT NULL,
    coupon_discount DECIMAL(8,2) NOT NULL,
    total           DECIMAL(8,2) NOT NULL,
    punches_after   INT NOT NULL,
    created_at      DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    FOREIGN KEY (slot_id) REFERENCES pickup_slots(id)
);

-- Names and prices are copied onto the order so later menu edits never change it.
CREATE TABLE IF NOT EXISTS order_lines (
    id           INT AUTO_INCREMENT PRIMARY KEY,
    order_id     INT NOT NULL,
    menu_item_id INT NOT NULL,
    item_name    VARCHAR(80) NOT NULL,
    size         CHAR(1) NOT NULL,
    quantity     INT NOT NULL,
    unit_price   DECIMAL(8,2) NOT NULL,
    extras_price DECIMAL(8,2) NOT NULL,
    line_total   DECIMAL(8,2) NOT NULL,
    free_units   INT NOT NULL,
    FOREIGN KEY (order_id) REFERENCES orders(id)
);

CREATE TABLE IF NOT EXISTS order_line_extras (
    order_line_id INT NOT NULL,
    extra_id      INT NOT NULL,
    extra_name    VARCHAR(80) NOT NULL,
    price         DECIMAL(8,2) NOT NULL,
    FOREIGN KEY (order_line_id) REFERENCES order_lines(id)
);
