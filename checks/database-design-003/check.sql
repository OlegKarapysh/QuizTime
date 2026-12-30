-- Check for database-design-003 (marked answer: d).
-- Creates two invoices, updates the second one and calls currval: the sequence must still be at 1042, or c or b would
-- explain the gap. A failed insert must then lead to 1041, 1042, 1044, as in the question, and a rolled-back one to
-- another gap. For a, two inserts run at the same time (the slower one in a second session, over dblink): others don't
-- see its number at first, but after its commit no number may be missing.

-- --- snippet ---
CREATE TABLE invoices (
    number int GENERATED ALWAYS AS IDENTITY (START WITH 1041) PRIMARY KEY,
    order_id int NOT NULL UNIQUE
);
-- --- end snippet ---

INSERT INTO invoices (order_id) VALUES (1);
INSERT INTO invoices (order_id) VALUES (2);

-- c and b: neither uses up a number, so the next insert would get 1043.
UPDATE invoices SET order_id = 20 WHERE number = 1042;
SELECT currval(pg_get_serial_sequence('invoices', 'number')) AS last_number;
SELECT last_value AS after_update_and_currval FROM pg_sequences WHERE schemaname = 'public';

-- d: order 1 has an invoice already.
DO $$
BEGIN
    INSERT INTO invoices (order_id) VALUES (1);
EXCEPTION
    WHEN unique_violation THEN NULL;
END $$;

INSERT INTO invoices (order_id) VALUES (3);
SELECT number FROM invoices ORDER BY number;

-- d again: a transaction that is rolled back for another reason takes 1045.
BEGIN;
INSERT INTO invoices (order_id) VALUES (4);
ROLLBACK;

-- a: the other session takes 1046 and is still running when this one stores 1047.
CREATE EXTENSION dblink;
DO $$
BEGIN
    PERFORM dblink_connect('slow', 'dbname=' || current_database());
    PERFORM dblink_exec('slow', 'BEGIN');
    PERFORM dblink_exec('slow', 'INSERT INTO invoices (order_id) VALUES (5)');
END $$;
INSERT INTO invoices (order_id) VALUES (6);
SELECT number AS while_one_runs FROM invoices ORDER BY number;
DO $$
BEGIN
    PERFORM dblink_exec('slow', 'COMMIT');
    PERFORM dblink_disconnect('slow');
END $$;
SELECT number AS after_both FROM invoices ORDER BY number;

-- --- expected ---
-- last_number
-- 1042
--
-- after_update_and_currval
-- 1042
--
-- number
-- 1041
-- 1042
-- 1044
--
-- while_one_runs
-- 1041
-- 1042
-- 1044
-- 1047
--
-- after_both
-- 1041
-- 1042
-- 1044
-- 1046
-- 1047
-- --- end expected ---
