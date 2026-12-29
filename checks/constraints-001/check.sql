-- Check for constraints-001 (marked answer: a).
-- run-checks runs the question's script unchanged in a fresh PostgreSQL 16 database and compares the output with the
-- expected block. The script must list product 1 and product 2 with a null price, which only option a says. The last
-- statement shows the explanation's other claim: a row that violates the check makes the whole INSERT fail.

-- --- snippet ---
CREATE TABLE products (
    id int PRIMARY KEY,
    price numeric(10,2) CHECK (price > 0)
);

INSERT INTO products VALUES (1, 10), (2, NULL);

SELECT id, price FROM products ORDER BY id;
-- --- end snippet ---

INSERT INTO products VALUES (3, 5), (4, 0);

-- --- expected ---
-- id|price
-- 1|10.00
-- 2|NULL
--
-- ERROR 23514: new row for relation "products" violates check constraint "products_price_check"
-- --- end expected ---
