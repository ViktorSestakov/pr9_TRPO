-- Необязательная проверка в SSMS. Выберите ту же БД, что и у API.
-- Скрипт только читает данные. Сравните результаты до и после refresh и logout.
SELECT SYSUTCDATETIME() AS UtcNow;

SELECT TOP (20)
    r.Id, u.Login, r.UserId, r.TokenHash, LEN(r.TokenHash) AS HashLength, r.ExpiresAt,
    CASE WHEN r.ExpiresAt > SYSUTCDATETIME() THEN N'Действует' ELSE N'Истёк' END AS [Status]
FROM dbo.RefreshTokens AS r
INNER JOIN dbo.Users AS u ON u.Id = r.UserId
ORDER BY r.Id DESC;

SELECT TOP (20)
    Id, Jti, ExpiresAt, DATEDIFF(SECOND, SYSUTCDATETIME(), ExpiresAt) AS SecondsToExpiry
FROM dbo.RevokedTokens
ORDER BY Id DESC;
