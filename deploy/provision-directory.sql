\set ON_ERROR_STOP on
\getenv password DIRECTORY_DB_PASSWORD
select format('create role shooter_directory login password %L', :'password')
where not exists (select from pg_roles where rolname = 'shooter_directory')
\gexec
select 'create database shooter_directory owner shooter_directory'
where not exists (select from pg_database where datname = 'shooter_directory')
\gexec
