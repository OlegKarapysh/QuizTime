-- Check for triggers-001 (marked answer: b).
-- Creates the question's trigger and updates a product twice: the price must change and updated_at must not. A second
-- AFTER trigger must have fired both times without updated_at in the SET list (a) and with two different values of
-- now() on one connection (c). The same function in a BEFORE trigger must set updated_at, so NEW can be written (d).

CREATE TABLE products (id int PRIMARY KEY, price numeric(10,2) NOT NULL, updated_at timestamptz NOT NULL DEFAULT '2026-01-01Z');
INSERT INTO products VALUES (1, 100);

-- --- snippet ---
CREATE FUNCTION set_updated_at() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    NEW.updated_at := now();
    RETURN NEW;
END $$;

CREATE TRIGGER products_updated AFTER UPDATE ON products
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();
-- --- end snippet ---

-- Counts how often an AFTER trigger fires for this table, with the same definition as the question's.
CREATE TABLE fired (at timestamptz NOT NULL);
CREATE FUNCTION note_firing() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    INSERT INTO fired VALUES (now());
    RETURN NEW;
END $$;
CREATE TRIGGER note_firing AFTER UPDATE ON products FOR EACH ROW EXECUTE FUNCTION note_firing();

UPDATE products SET price = 110 WHERE id = 1;
UPDATE products SET price = 120 WHERE id = 1;
SELECT price, updated_at > '2026-01-01Z' AS changed FROM products;
SELECT count(*) AS fired, count(DISTINCT at) AS different_times FROM fired;

DROP TRIGGER products_updated ON products;
CREATE TRIGGER products_updated BEFORE UPDATE ON products FOR EACH ROW EXECUTE FUNCTION set_updated_at();
UPDATE products SET price = 130 WHERE id = 1;
SELECT price, updated_at > '2026-01-01Z' AS changed_with_before FROM products;

-- --- expected ---
-- price|changed
-- 120.00|f
--
-- fired|different_times
-- 2|2
--
-- price|changed_with_before
-- 130.00|t
-- --- end expected ---
