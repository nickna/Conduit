\set ON_ERROR_STOP on
\ir common.sql
\ir checks.sql
ROLLBACK;
\echo Archive, converted data, schema, sequence and isolation checks passed.
