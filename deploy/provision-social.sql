\set ON_ERROR_STOP on
\getenv password SOCIAL_DB_PASSWORD
select format('create role shooter_social login password %L', :'password')
where not exists (select from pg_roles where rolname = 'shooter_social')
\gexec
select 'create database shooter_social owner shooter_social'
where not exists (select from pg_database where datname = 'shooter_social')
\gexec
