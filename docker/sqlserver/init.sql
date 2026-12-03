-- Idempotent bootstrap run by the sqlserver-init compose service.
-- Creates the application database and a least-privilege login so the API and worker never use "sa".
-- Variable: $(APP_PASSWORD) is supplied by sqlcmd -v.

IF DB_ID(N'UrlCrawler') IS NULL
    CREATE DATABASE [UrlCrawler];
GO

IF SUSER_ID(N'crawler_app') IS NULL
    CREATE LOGIN [crawler_app] WITH PASSWORD = N'$(APP_PASSWORD)', CHECK_POLICY = OFF;
GO

USE [UrlCrawler];
GO

IF USER_ID(N'crawler_app') IS NULL
    CREATE USER [crawler_app] FOR LOGIN [crawler_app];
GO

-- db_owner is scoped to this one database: enough for EF to create/migrate the schema.
ALTER ROLE db_owner ADD MEMBER [crawler_app];
GO
