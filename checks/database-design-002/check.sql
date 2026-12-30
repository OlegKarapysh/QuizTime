-- Check for database-design-002 (marked answer: b).
-- Loads 200,000 orders of 5,000 customers, creates the question's index and runs the report. Then it asks for the
-- plan of the report with each option's change: with a, d and c the plan must still read the whole table (Seq Scan),
-- and only with b may it scan an index on created_at. The same orders with 300 more bytes in each row show the other
-- slow plan: PostgreSQL uses the question's index, but it has to read nearly all pages of it.

CREATE TABLE orders (id int PRIMARY KEY, customer_id int NOT NULL, created_at timestamptz NOT NULL, total numeric(10,2) NOT NULL)
    WITH (autovacuum_enabled = off);
SET timezone = 'UTC';
SET max_parallel_workers_per_gather = 0;
INSERT INTO orders
SELECT i, i % 5000, '2026-12-29Z'::timestamptz - i * interval '5 minutes', 10 FROM generate_series(1, 200000) i;

-- --- snippet ---
CREATE INDEX orders_customer_created
    ON orders (customer_id, created_at);

SELECT count(*) AS orders, sum(total) AS total
FROM orders
WHERE created_at >= '2026-12-28'
  AND created_at < '2026-12-29';
-- --- end snippet ---

CREATE FUNCTION explain(query text) RETURNS SETOF text LANGUAGE plpgsql AS $$
BEGIN
    RETURN QUERY EXECUTE 'EXPLAIN (COSTS OFF) ' || query;
END $$;
CREATE VIEW report AS
SELECT count(*), sum(total) FROM orders WHERE created_at >= '2026-12-28' AND created_at < '2026-12-29';
CREATE VIEW report_by_date AS
SELECT count(*), sum(total) FROM orders WHERE created_at::date = '2026-12-28';

-- d: today's index, with fresh statistics.
ANALYZE orders;
SELECT line AS analyzed FROM explain('SELECT * FROM report') line WHERE line LIKE '%Scan%';

-- c
SELECT line AS by_date FROM explain('SELECT * FROM report_by_date') line WHERE line LIKE '%Scan%';

-- a
BEGIN;
DROP INDEX orders_customer_created;
CREATE INDEX orders_customer_created ON orders (customer_id, created_at DESC);
SELECT line AS newest_first FROM explain('SELECT * FROM report') line WHERE line LIKE '%Scan%';
ROLLBACK;

-- The old index still serves a condition on its first column.
SELECT line AS one_customer FROM explain('SELECT id FROM orders WHERE customer_id = 7 AND created_at >= ''2026-05-01''') line
WHERE line LIKE '%Index Cond%';

-- b
CREATE INDEX orders_created ON orders (created_at);
SELECT line AS own_index FROM explain('SELECT * FROM report') line WHERE line LIKE '%Scan%';

-- Wide rows: the share of the index's pages that the report reads, with today's index, with a and with b.
CREATE TABLE wide_orders WITH (autovacuum_enabled = off) AS SELECT *, repeat('x', 300) AS note FROM orders;
CREATE FUNCTION index_use() RETURNS text LANGUAGE plpgsql AS $$
DECLARE
    plan jsonb;
    scan jsonb;
BEGIN
    EXECUTE 'EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) SELECT count(*), sum(total) FROM wide_orders
        WHERE created_at >= ''2026-12-28'' AND created_at < ''2026-12-29''' INTO plan;
    scan := jsonb_path_query_first(plan, 'strict $.**?(@."Index Name" starts with "wide")');
    RETURN format('%s of %s: %s of its pages', scan->>'Node Type', scan->>'Index Name', CASE
        WHEN (scan->>'Shared Hit Blocks')::int + (scan->>'Shared Read Blocks')::int
            > 0.9 * pg_relation_size((scan->>'Index Name')::regclass) / 8192 THEN 'nearly all' ELSE 'few' END);
END $$;
CREATE INDEX wide_customer_created ON wide_orders (customer_id, created_at);
ANALYZE wide_orders;
SELECT index_use() AS wide_today;
DROP INDEX wide_customer_created;
CREATE INDEX wide_customer_newest ON wide_orders (customer_id, created_at DESC);
SELECT index_use() AS wide_newest_first;
CREATE INDEX wide_created ON wide_orders (created_at);
SELECT index_use() AS wide_own_index;

-- --- expected ---
-- orders|total
-- 288|2880.00
--
-- analyzed
--   ->  Seq Scan on orders
--
-- by_date
--   ->  Seq Scan on orders
--
-- newest_first
--   ->  Seq Scan on orders
--
-- one_customer
--         Index Cond: ((customer_id = 7) AND (created_at >= '2026-05-01 00:00:00+00'::timestamp with time zone))
--
-- own_index
--   ->  Index Scan using orders_created on orders
--
-- wide_today
-- Bitmap Index Scan of wide_customer_created: nearly all of its pages
--
-- wide_newest_first
-- Bitmap Index Scan of wide_customer_newest: nearly all of its pages
--
-- wide_own_index
-- Index Scan of wide_created: few of its pages
-- --- end expected ---
