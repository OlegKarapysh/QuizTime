-- Check for sql-basics-002 (marked answer: d).
-- run-checks runs the question's snippet unchanged in a fresh PostgreSQL 16 database and compares the output with the
-- expected block. Page 1 must print 5 and 4. The query after the snippet lists, for each option's condition, all orders
-- that the next pages show. Only option d lists 3, 2, 6 and 1: every remaining order once.

-- --- snippet ---
CREATE TABLE orders (id int PRIMARY KEY, created_at timestamp NOT NULL);

INSERT INTO orders VALUES
    (1, '2026-12-01 08:00'),
    (2, '2026-12-01 10:00'),
    (3, '2026-12-01 10:00'),
    (4, '2026-12-01 10:00'),
    (5, '2026-12-01 11:00'),
    (6, '2026-12-01 09:00'); -- imported later

-- page 1
SELECT id FROM orders ORDER BY created_at DESC, id DESC LIMIT 2;
-- --- end snippet ---

SELECT 'a' AS option, string_agg(id::text, ',' ORDER BY created_at DESC, id DESC) AS next_orders
FROM orders WHERE created_at < timestamp '2026-12-01 10:00'
UNION ALL
SELECT 'b', string_agg(id::text, ',' ORDER BY created_at DESC, id DESC)
FROM orders WHERE created_at <= timestamp '2026-12-01 10:00'
UNION ALL
SELECT 'c', string_agg(id::text, ',' ORDER BY created_at DESC, id DESC)
FROM orders WHERE created_at <= timestamp '2026-12-01 10:00' AND id < 4
UNION ALL
SELECT 'd', string_agg(id::text, ',' ORDER BY created_at DESC, id DESC)
FROM orders WHERE (created_at, id) < (timestamp '2026-12-01 10:00', 4)
ORDER BY option;

-- --- expected ---
-- id
-- 5
-- 4
--
-- option|next_orders
-- a|6,1
-- b|4,3,2,6,1
-- c|3,2,1
-- d|3,2,6,1
-- --- end expected ---
