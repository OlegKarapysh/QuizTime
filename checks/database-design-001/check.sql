-- Check for database-design-001 (marked answer: b).
-- The question's query must return false, which only option b says; d would end the script with an error. The next
-- query shows the sum and that rounding it helps, and the last one is the question's query on a numeric column.

-- --- snippet ---
CREATE TABLE payments (
    order_id int NOT NULL,
    amount double precision NOT NULL
);
INSERT INTO payments SELECT 7, 0.10 FROM generate_series(1, 10);

SELECT sum(amount) = 1.00 AS is_paid
FROM payments
WHERE order_id = 7;
-- --- end snippet ---

SELECT sum(amount) AS total, round(sum(amount)::numeric, 2) = 1.00 AS rounded FROM payments WHERE order_id = 7;

CREATE TABLE exact_payments (order_id int NOT NULL, amount numeric(10,2) NOT NULL);
INSERT INTO exact_payments SELECT 7, 0.10 FROM generate_series(1, 10);
SELECT sum(amount) = 1.00 AS is_paid FROM exact_payments WHERE order_id = 7;

-- --- expected ---
-- is_paid
-- f
--
-- total|rounded
-- 0.9999999999999999|t
--
-- is_paid
-- t
-- --- end expected ---
