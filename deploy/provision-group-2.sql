\set ON_ERROR_STOP on
\getenv password GROUP_2_DB_PASSWORD
select format('create role shooter_group_2 login password %L', :'password')
where not exists (select from pg_roles where rolname = 'shooter_group_2')
\gexec
select 'create database shooter_group_2 owner shooter_group_2'
where not exists (select from pg_database where datname = 'shooter_group_2')
\gexec
