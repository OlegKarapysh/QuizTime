-- Check for postgresql-003 (marked answer: a).
-- run-checks runs this in a fresh PostgreSQL 16 database (default deterministic collation). Sequential scans are
-- disabled first, so a plan still shows a Seq Scan only when no index can serve the query. After the question's
-- table and login query: both differently-cased addresses insert without a unique violation and the two values
-- compare unequal (the first half of option a; b and d say the constraint ignores case), and the login query's
-- plan is a Seq Scan filtering on lower(email) although users_email_key exists (the second half of a; c says the
-- index serves it). The control then adds an index on lower(email), and the same query uses it.

SET enable_seqscan = off;

-- --- snippet ---
CREATE TABLE users (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    email text NOT NULL UNIQUE
);

-- login: the app lowercases the address the user typed
SELECT id FROM users WHERE lower(email) = 'ann@shop.example';
-- --- end snippet ---

INSERT INTO users (email) VALUES ('Ann@shop.example');
INSERT INTO users (email) VALUES ('ann@shop.example');

SELECT count(*) AS accounts, 'Ann@shop.example' = 'ann@shop.example' AS equal FROM users;

EXPLAIN (COSTS OFF)
SELECT id FROM users WHERE lower(email) = 'ann@shop.example';

-- Control: an index on lower(email) serves the same query.
CREATE INDEX users_email_lower ON users (lower(email));

EXPLAIN (COSTS OFF)
SELECT id FROM users WHERE lower(email) = 'ann@shop.example';

-- --- expected ---
-- id
--
-- accounts|equal
-- 2|f
--
-- QUERY PLAN
-- Seq Scan on users
--   Filter: (lower(email) = 'ann@shop.example'::text)
--
-- QUERY PLAN
-- Index Scan using users_email_lower on users
--   Index Cond: (lower(email) = 'ann@shop.example'::text)
-- --- end expected ---
