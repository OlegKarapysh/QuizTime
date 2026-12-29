-- Check for sql-injection-002 (marked answer: d).
-- run-checks creates the question's function unchanged in a fresh PostgreSQL 16 database, then one function per option
-- with that option's change. Each gets a search text through a parameter (PREPARE and EXECUTE, as a prepared command
-- does): first the tester's attack, then a normal search. The change must bring the hidden rows to 0 and still find the
-- visible mug. Only option d does. Option c changes the call, not the function, so it's the original one.
CREATE TABLE products (name text, visible boolean);
INSERT INTO products VALUES ('Travel mug', true), ('Plate', true), ('Secret mug', false), ('Prototype', false);

-- --- snippet ---
CREATE FUNCTION find_products(term text) RETURNS SETOF products
LANGUAGE plpgsql AS $$
BEGIN
    RETURN QUERY EXECUTE
        'SELECT * FROM products
         WHERE visible AND name ILIKE ''%' || term || '%''';
END $$;
-- --- end snippet ---

CREATE FUNCTION find_products_a(term varchar(20)) RETURNS SETOF products
LANGUAGE plpgsql AS $$
BEGIN
    RETURN QUERY EXECUTE
        'SELECT * FROM products
         WHERE visible AND name ILIKE ''%' || term || '%''';
END $$;

CREATE FUNCTION find_products_b(term text) RETURNS SETOF products
LANGUAGE plpgsql STABLE AS $$
BEGIN
    RETURN QUERY EXECUTE
        'SELECT * FROM products
         WHERE visible AND name ILIKE ''%' || term || '%''';
END $$;

CREATE FUNCTION find_products_d(term text) RETURNS SETOF products
LANGUAGE plpgsql AS $$
BEGIN
    RETURN QUERY EXECUTE
        'SELECT * FROM products
         WHERE visible AND name ILIKE $1' USING '%' || term || '%';
END $$;

PREPARE search(text) AS
SELECT
    (SELECT count(*) FROM find_products($1) WHERE NOT visible) AS original,
    (SELECT count(*) FROM find_products_a($1) WHERE NOT visible) AS a,
    (SELECT count(*) FROM find_products_b($1) WHERE NOT visible) AS b,
    (SELECT count(*) FROM find_products($1) WHERE NOT visible) AS c,
    (SELECT count(*) FROM find_products_d($1) WHERE NOT visible) AS d,
    (SELECT string_agg(name, ', ') FROM find_products_d($1)) AS found_by_d;

EXECUTE search(''' OR true --');
EXECUTE search('mug');

-- --- expected ---
-- original|a|b|c|d|found_by_d
-- 2|2|2|2|0|NULL
--
-- original|a|b|c|d|found_by_d
-- 0|0|0|0|0|Travel mug
-- --- end expected ---
