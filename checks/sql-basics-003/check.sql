-- Check for sql-basics-003 (marked answer: a).
-- run-checks runs the question's query unchanged in a fresh PostgreSQL 16 database and compares the output with the
-- expected block. The question's query must return only Ann. The query after it shows the report that each option's
-- change gives. Only option a lists Ann with 1, Ben with 0 and Cleo with 0.

CREATE TABLE customers (id int PRIMARY KEY, name text NOT NULL);
CREATE TABLE orders (id int PRIMARY KEY, customer_id int NOT NULL REFERENCES customers, status text NOT NULL);
INSERT INTO customers VALUES (1, 'Ann'), (2, 'Ben'), (3, 'Cleo');
INSERT INTO orders VALUES (1, 1, 'paid'), (2, 2, 'cancelled');

-- --- snippet ---
SELECT c.name, count(o.id) AS paid_orders
FROM customers c
LEFT JOIN orders o ON o.customer_id = c.id
WHERE o.status = 'paid'
GROUP BY c.id, c.name
ORDER BY c.name;
-- --- end snippet ---

WITH a AS (
    SELECT c.name, count(o.id) AS paid_orders
    FROM customers c
    LEFT JOIN orders o ON o.customer_id = c.id AND o.status = 'paid'
    GROUP BY c.id, c.name
), b AS (
    SELECT c.name, count(o.id) AS paid_orders
    FROM customers c
    LEFT JOIN orders o ON o.customer_id = c.id
    WHERE o.status = 'paid' OR o.id IS NULL
    GROUP BY c.id, c.name
), c AS (
    SELECT c.name, count(*) AS paid_orders
    FROM customers c
    LEFT JOIN orders o ON o.customer_id = c.id
    WHERE o.status = 'paid'
    GROUP BY c.id, c.name
), d AS (
    SELECT c.name, count(o.id) AS paid_orders
    FROM customers c
    FULL JOIN orders o ON o.customer_id = c.id
    WHERE o.status = 'paid'
    GROUP BY c.id, c.name
)
SELECT 'a' AS option, string_agg(name || ' ' || paid_orders, ', ' ORDER BY name) AS report FROM a
UNION ALL
SELECT 'b', string_agg(name || ' ' || paid_orders, ', ' ORDER BY name) FROM b
UNION ALL
SELECT 'c', string_agg(name || ' ' || paid_orders, ', ' ORDER BY name) FROM c
UNION ALL
SELECT 'd', string_agg(name || ' ' || paid_orders, ', ' ORDER BY name) FROM d
ORDER BY option;

-- --- expected ---
-- name|paid_orders
-- Ann|1
--
-- option|report
-- a|Ann 1, Ben 0, Cleo 0
-- b|Ann 1, Cleo 0
-- c|Ann 1
-- d|Ann 1
-- --- end expected ---
