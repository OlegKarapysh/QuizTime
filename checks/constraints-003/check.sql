-- Check for constraints-003 (marked answer: a).
-- run-checks creates the question's tables unchanged in a fresh PostgreSQL 16 database. They must have no index but the
-- primary keys. Deleting a customer without orders must read all 10000 orders one after the other (seq_tup_read) and
-- find the customer through its index (idx_scan), which only option a says. With an index on customer_id, the next
-- DELETE must read no order that way: the 10000 rows added to seq_tup_read come from building the index.

-- --- snippet ---
CREATE TABLE customers (
    id int PRIMARY KEY,
    name text NOT NULL
);

CREATE TABLE orders (
    id int PRIMARY KEY,
    customer_id int NOT NULL REFERENCES customers
);
-- --- end snippet ---

INSERT INTO customers SELECT n, 'Customer ' || n FROM generate_series(1, 1000) AS n;
INSERT INTO orders SELECT n, 1 + n % 900 FROM generate_series(1, 10000) AS n;
ANALYZE customers;
ANALYZE orders;

SELECT indexname FROM pg_indexes WHERE tablename IN ('customers', 'orders') ORDER BY indexname;

DO 'BEGIN PERFORM pg_stat_force_next_flush(); END';
CREATE TABLE before AS SELECT relname, seq_tup_read, idx_scan FROM pg_stat_user_tables;

DELETE FROM customers WHERE id = 950;

DO 'BEGIN PERFORM pg_stat_force_next_flush(); END';
SELECT s.relname, s.seq_tup_read - b.seq_tup_read AS read_one_by_one, s.idx_scan - b.idx_scan AS index_lookups
FROM pg_stat_user_tables s
JOIN before b USING (relname)
WHERE relname IN ('customers', 'orders')
ORDER BY relname;

CREATE INDEX ON orders (customer_id);
DELETE FROM customers WHERE id = 951;

DO 'BEGIN PERFORM pg_stat_force_next_flush(); END';
SELECT s.relname, s.seq_tup_read - b.seq_tup_read AS read_one_by_one, s.idx_scan - b.idx_scan AS index_lookups
FROM pg_stat_user_tables s
JOIN before b USING (relname)
WHERE relname = 'orders';

-- --- expected ---
-- indexname
-- customers_pkey
-- orders_pkey
--
-- relname|read_one_by_one|index_lookups
-- customers|0|2
-- orders|10000|0
--
-- relname|read_one_by_one|index_lookups
-- orders|20000|1
-- --- end expected ---
