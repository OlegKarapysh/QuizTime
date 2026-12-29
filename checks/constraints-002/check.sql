-- Check for constraints-002 (marked answer: d).
-- run-checks creates the question's table unchanged in a fresh PostgreSQL 16 database. Two active and two deleted
-- customers with one address must all be stored, which only option d allows. The second table has the explanation's two
-- fixes in turn: each must accept one active and two deleted customers, and the last statement must refuse a second
-- active one because of the partial index.

-- --- snippet ---
CREATE TABLE customers (
    id int GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    email text NOT NULL,
    deleted_at timestamptz,
    UNIQUE (email, deleted_at)
);
-- --- end snippet ---

INSERT INTO customers (email) VALUES ('ann@shop.test');
INSERT INTO customers (email) VALUES ('ann@shop.test');
INSERT INTO customers (email, deleted_at) VALUES ('ann@shop.test', '2026-01-01Z');
INSERT INTO customers (email, deleted_at) VALUES ('ann@shop.test', '2026-02-01Z');

SELECT count(*) FILTER (WHERE deleted_at IS NULL) AS active, count(deleted_at) AS deleted FROM customers;

CREATE TABLE not_distinct (email text NOT NULL, deleted_at timestamptz, UNIQUE NULLS NOT DISTINCT (email, deleted_at));
INSERT INTO not_distinct VALUES ('ann@shop.test', '2026-01-01Z'), ('ann@shop.test', '2026-02-01Z'), ('ann@shop.test', NULL);
INSERT INTO not_distinct VALUES ('ann@shop.test', NULL) ON CONFLICT DO NOTHING;
SELECT count(*) FILTER (WHERE deleted_at IS NULL) AS active, count(deleted_at) AS deleted FROM not_distinct;

CREATE TABLE partial (email text NOT NULL, deleted_at timestamptz);
CREATE UNIQUE INDEX ON partial (email) WHERE deleted_at IS NULL;
INSERT INTO partial VALUES ('ann@shop.test', '2026-01-01Z'), ('ann@shop.test', '2026-02-01Z'), ('ann@shop.test', NULL);
SELECT count(*) FILTER (WHERE deleted_at IS NULL) AS active, count(deleted_at) AS deleted FROM partial;
INSERT INTO partial VALUES ('ann@shop.test', NULL);

-- --- expected ---
-- active|deleted
-- 2|2
--
-- active|deleted
-- 1|2
--
-- active|deleted
-- 1|2
--
-- ERROR 23505: duplicate key value violates unique constraint "partial_email_idx"
-- --- end expected ---
