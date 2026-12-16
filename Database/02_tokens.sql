-- Практическая работа № 9. Выберите ту же БД, что и в работе № 8.
-- Повторный запуск сохраняет пользователей, задачи и действующие сессии.
SET XACT_ABORT ON;

IF DB_ID() <= 4 OR OBJECT_ID(N'dbo.Users', N'U') IS NULL OR OBJECT_ID(N'dbo.Tasks', N'U') IS NULL
    THROW 50001, N'Выберите учебную БД с таблицами dbo.Users и dbo.Tasks.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.RefreshTokens', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.RefreshTokens
        (
            Id        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RefreshTokens PRIMARY KEY,
            UserId    int NOT NULL,
            TokenHash varchar(64) NOT NULL,
            ExpiresAt datetime2 NOT NULL, -- UTC
            CONSTRAINT UQ_RefreshTokens_TokenHash UNIQUE (TokenHash),
            CONSTRAINT FK_RefreshTokens_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(Id)
        );
        CREATE INDEX IX_RefreshTokens_UserId ON dbo.RefreshTokens(UserId);
    END;

    IF OBJECT_ID(N'dbo.RevokedTokens', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.RevokedTokens
        (
            Id        int IDENTITY(1,1) NOT NULL CONSTRAINT PK_RevokedTokens PRIMARY KEY,
            Jti       nvarchar(64) NOT NULL,
            ExpiresAt datetime2 NOT NULL, -- UTC
            CONSTRAINT UQ_RevokedTokens_Jti UNIQUE (Jti)
        );
        CREATE INDEX IX_RevokedTokens_ExpiresAt ON dbo.RevokedTokens(ExpiresAt);
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
