# Juice Bar kiosk

A self-order kiosk for a juice bar with one branch:

- **Menu setup** (`/setup`, staff): items, a price per size or free, extras, what's on the menu, and the punch-card size.
- **Menu and basket** (`/`, customer): sizes, extras, quantities, the punch card and a running total.
- **Checkout** (`/checkout`, customer): a 10-minute pickup slot, name and phone, one coupon, then the order.

| Part | Repo | Stack |
| --- | --- | --- |
| API, database, tests | `juice-bar-server` (this repo) | .NET 11 Web API, Dapper + MySqlConnector, xUnit |
| Screens | `juice-bar-client` | React 19 + TypeScript, Vite |
| Database | `docker-compose.yml` here | MySQL 8.4 |

## Run it from a clean clone

You need Docker, the .NET 11 SDK and Node 22 or later. Put both repos side by side:

```sh
# 1. Database: one command. The first start creates the tables and seeds them
#    (pickup slots for today and tomorrow, FRESH10 at 10% off, a starter menu).
cd juice-bar-server
docker compose up -d --wait

# 2. API on http://localhost:5080
dotnet run --project src/JuiceBar.Api --launch-profile http

# 3. Screens on http://localhost:5173 (in a second terminal)
cd ../juice-bar-client
npm install
npm run dev
```

Then open http://localhost:5173 for the kiosk and http://localhost:5173/setup for Menu setup.

**On a later day**, run the seed again to create that day's pickup slots. It is safe to repeat: it adds missing slots and never touches the menu. (The starter menu is a separate script that runs only when the database is first created.)

```sh
docker compose exec -T db sh -c 'mysql -ujuicebar -pjuicebar juicebar < /seed.sql'
```

To start over with an empty database: `docker compose down -v`, then `docker compose up -d --wait`.

## Tests

```sh
docker compose up -d --wait   # the tests use the Compose MySQL
dotnet test
```

Each test class creates its own throwaway database from the scripts in `db/`, runs the real API against it in memory, and then drops it. The tests cover:

- **Totals:** 2 × Green Boost M + Ginger and 1 × Berry Blast L come to 85, and with FRESH10 to 76.50. Also the free drink, coupon after free drink, several free drinks in one order, a card shrunk below its punches, free items, and rounding.
- **Last place in a slot:** 8 orders race for a slot with 1 place. Exactly one is saved; the other 7 get `409 slot_full` with "… just filled up".
- **One phone at once:** 12 single-drink orders on one phone at the same time, each for a different slot, all succeed and leave the card at 2, with exactly one free drink.
- **One card per number:** a phone typed with the country code uses the same punch card as the local form.
- **Rejected orders:** hidden, removed or unknown items; bad sizes, quantities and extras; empty lines; unknown and inactive coupons; missing name, phone or slot; past slots. None of these book a place.
- **Slots through the day:** slots that have started are hidden, full ones are listed with 0 places, and after the last one tomorrow is offered.
- **Daily seed:** running it again adds missing slots and never brings back a removed menu.
- **Browser prices are ignored:** an order that sends its own price still costs the menu price.
- **Saved orders keep their prices:** an order keeps its names and prices after the menu changes.
- **Menu setup:** add, edit, hide and remove items and extras, change the punch card, and reject bad menus with nothing saved. The screens have their own tests in the client repo: `npm test`.

The race tests were checked by taking the slot lock and the punch-card lock out of the order code, one at a time. The matching test then failed, and passed again once the lock was back.

## API

All under `/api`. Errors are `{ code, message, field }`: 400 for a broken rule, 409 for a slot that filled up.

| Method | Path | Use |
| --- | --- | --- |
| GET | `/menu` | Kiosk menu: items on the menu, extras, punch-card size |
| GET | `/admin/menu` | Menu setup: every item |
| PUT | `/admin/menu` | Save the whole menu in one transaction (items without `id` are added, missing ones removed) |
| GET | `/slots` | Upcoming slots with places left |
| POST | `/orders/quote` | Price a basket (with optional phone and coupon) without saving it |
| POST | `/orders` | Place an order |

## How an order is placed

`OrderService.PlaceAsync` runs one transaction:

1. `SELECT … FOR UPDATE` on the slot row. It rejects past slots and returns 409 if the slot is full.
2. Reads the basket's items and extras from the saved menu. Hidden or removed items are rejected.
3. `INSERT … ON DUPLICATE KEY UPDATE` on the punch card, which creates it or locks the existing one, then reads it.
4. Prices the order with `Pricing.Calculate`, a pure function with no database, which is where all the price rules live.
5. Books the slot, updates the punch card, and saves the order with copies of item names, extra names and prices.

Locks are always taken in the same order (slot, then punch card), and an order that hits a MySQL deadlock is tried again, up to three attempts in all. Money is `DECIMAL(8,2)` in MySQL and `decimal` in C#. The browser never sends a price: it sends item ids, sizes, extras and quantities, and shows the server's quote.

## Decisions where the brief was open

| Question | Decision |
| --- | --- |
| Punch card belongs to | A phone number. Dashes and the Israeli country code don't matter, so `050-555-0142`, `0505550142` and `+972 50-555-0142` are the same card. The basket has an optional phone field; checkout requires it and carries it over. |
| What earns a punch | Every paid drink unit (2 × Green Boost = 2 punches). Free items such as Water cup earn none. |
| Which drink is free | When the card reaches its size (default 10, set in Menu setup), the **cheapest paid drink in that order** is free at its size price. **Extras on it are still charged.** The card then carries on from the remainder: 8 + 3 drinks gives one free drink and a card at 1. A big order can earn more than one. |
| Shrinking the card | If staff lower the card size below the punches a customer already has, the card counts as one short of full: 8 punches on a card cut to 5 shows as 4 of 5, and the next paid drink completes it. |
| Free drink and coupon | Both apply. The free drink comes off first, then the coupon's percentage off what is left, rounded to 0.01 (half away from zero). |
| Coupons | One per order, case-insensitive. An unknown or inactive code is rejected, never silently dropped. A code that was typed without pressing **Apply** still counts when the order is placed. |
| Menu changes on an open kiosk | The kiosk checks the menu every 15 seconds. A basket drink that left the menu, or lost an extra, is marked and must be changed or removed before checkout; the rest of the basket is still priced. |
| One place in a slot | **One order**, whatever its size. Seeded slots hold 5 orders. |
| Past slots | Slots that have already started are hidden and rejected by the server. The kiosk shows the next day that still has slots: today, or tomorrow once today is over. |
| Time zone | Slots are in branch local time, `Asia/Jerusalem` (`Branch:TimeZone`). The database container runs in the same zone so the seed's `CURDATE()` matches. |
| Wording | Menu setup says "Drinks to collect before one is free"; the kiosk says "Your 10th drink is free". Both mean every 10th drink is free. |
| Removing items | Removing an item deletes it from the menu. Past orders are unaffected because they hold their own copies. Unticking "On menu" hides it instead. |
| Saving the menu | Menu setup edits a local copy; **Save menu** sends the whole menu in one transaction. It asks staff to finish or cancel an item or extra they are still editing, and won't open another row over a half-typed one, so nothing typed is silently lost. Leaving the page with unsaved changes asks first. If two staff edit at once, the last save wins, and it also removes items and extras the other added in the meantime. The exception is a save that still contains something the other removed: it is refused with a message to reload. |
| Missing design controls | Edit, remove and add for items and extras, and edit or remove for basket lines, follow the design's style. **Edit** on an item loads it into the "Add an item" card. |
| Branch selector | Not built, as the brief allows (one branch). Checkout shows the branch name, as in the design; it is set in `appsettings.json` (`Branch:Name`). |
| Free extras | The kiosk offers them too ("+ Ice"), so a customer can ask for one. The design only shows the paid ones. |
| Abandoned basket | The basket and the phone typed in it stay on the kiosk until the order is placed, the lines are removed or the tab is closed. There is no idle reset. |
| Slot list | The kiosk shows the next 14 slots (two rows, like the design), with "Show later times" for the rest. It refreshes every 30 seconds and right after a "just filled up" error. If the chosen time fills up in the meantime, the next refresh says so and lets go of it. |

## Not done / known limits

- No sign-in for Menu setup (out of scope in the brief). Anyone who can reach `/setup` can change the menu.
- Pickup slots are created by the seed script, not on a schedule, so it must be run again each day (see above).
- If the connection drops after the server saves an order but before the kiosk hears back, placing it again creates a second order.
- Slot capacity is fixed at 5 by the seed; there is no screen for it (none was asked for).
- The client tests (`npm test` in the client repo) cover Menu setup edits, leaving it with unsaved changes, a pickup time that fills up, menu changes on an open kiosk, network failures, the basket editor and typed coupons, not every path. All screens were also checked in Chrome at 1080, 375 and 320 px: a full order, the "just filled up" error, the coupon, and saving the menu.
- Checking that the screens match the designs was done by eye against the brief's PDF appendix; the separate design PNGs the brief mentions were not supplied.
- If a customer's quote and the final order differ (the menu changed, or another order used the same punch card in between), the server's figure at order time wins, and the success screen shows it.

## Layout

```
db/schema.sql                  tables
db/starter-menu.sql            the menu from the design, only when the database is first created
db/seed.sql                    coupon, punch-card size and pickup slots; run again each day
docker-compose.yml             MySQL 8.4 on port 3307
.github/workflows/ci.yml       runs all the tests on GitHub on every push and pull request
src/JuiceBar.Api/
  Program.cs                   endpoints and error handling
  Menu/                        menu models and MenuStore (load, save)
  Orders/Pricing.cs            every price rule, no database
  Orders/OrderService.cs       quote and the place-order transaction
  Slots.cs, Branch.cs, Phone.cs
tests/JuiceBar.Tests/          PricingTests, OrderTests, SlotTests, MenuTests, SeedTests (+ ApiFixture)
```
