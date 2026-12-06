-- Check for sql-basics-001 (marked answer: a).
-- run-checks runs this in a fresh PostgreSQL 16 database. 100 orders share one created_at, and nothing changes
-- between the queries. The two page queries from the question print order 1 on both pages and never order 11,
-- which only option a explains: tied rows come back in a different order for each LIMIT/OFFSET (PostgreSQL picks
-- a bounded top-N heap sort whose order of ties depends on the bound). That rules out b (pages would be disjoint
-- slices), c (one session, no writes) and d (the sorts are in memory, per EXPLAIN below). The control after the
-- snippet adds id as a tiebreaker, and the two pages become 1-10 and 11-20.

CREATE TABLE orders (
    id int PRIMARY KEY,
    created_at timestamptz NOT NULL
);
INSERT INTO orders
SELECT g, timestamptz '2026-03-01 09:00:00+00' FROM generate_series(1, 100) AS g;

-- --- snippet ---
-- page 1
SELECT id FROM orders ORDER BY created_at LIMIT 10 OFFSET 0;

-- page 2
SELECT id FROM orders ORDER BY created_at LIMIT 10 OFFSET 10;
-- --- end snippet ---

-- Control: both page queries sort in memory, with a bounded top-N heap sort.
CREATE FUNCTION sort_method(query text) RETURNS SETOF text LANGUAGE plpgsql AS $$
DECLARE
    plan_line text;
BEGIN
    FOR plan_line IN EXECUTE 'EXPLAIN (ANALYZE, COSTS OFF, TIMING OFF, SUMMARY OFF) ' || query LOOP
        IF plan_line LIKE '%Sort Method:%' THEN
            RETURN NEXT regexp_replace(trim(plan_line), '\s+Memory:.*$', '');
        END IF;
    END LOOP;
END
$$;

SELECT sort_method('SELECT id FROM orders ORDER BY created_at LIMIT 10 OFFSET 0') AS page_1,
    sort_method('SELECT id FROM orders ORDER BY created_at LIMIT 10 OFFSET 10') AS page_2;

-- Control: with id as a tiebreaker the pages are 1-10 and 11-20.
SELECT
    (SELECT string_agg(id::text, ',') FROM (
        SELECT id FROM orders ORDER BY created_at, id LIMIT 10 OFFSET 0) AS p) AS page_1,
    (SELECT string_agg(id::text, ',') FROM (
        SELECT id FROM orders ORDER BY created_at, id LIMIT 10 OFFSET 10) AS p) AS page_2;

-- --- expected ---
-- id
-- 2
-- 3
-- 4
-- 5
-- 6
-- 7
-- 8
-- 9
-- 10
-- 1
--
-- id
-- 12
-- 13
-- 14
-- 15
-- 16
-- 17
-- 18
-- 19
-- 20
-- 1
--
-- page_1|page_2
-- Sort Method: top-N heapsort|Sort Method: top-N heapsort
--
-- page_1|page_2
-- 1,2,3,4,5,6,7,8,9,10|11,12,13,14,15,16,17,18,19,20
-- --- end expected ---
