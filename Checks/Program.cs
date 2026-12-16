using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Checks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using pr9_TRPO.Contracts;
using pr9_TRPO.Models;
using static System.Net.Http.HttpMethod;
using Task = System.Threading.Tasks.Task;

var connection = Environment.GetEnvironmentVariable("PR9_TEST_CONNECTION")
    ?? throw new InvalidOperationException("Укажите строку подключения к отдельной тестовой БД в PR9_TEST_CONNECTION.");
await using var db = new Pr8Context(new DbContextOptionsBuilder<Pr8Context>().UseSqlServer(connection).Options);
using var server = new TestServer(connection);
var login = "pr9_" + Guid.NewGuid().ToString("N");
var other = login + "_admin";
var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18));
var revokedIds = new List<string>();

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
static JwtSecurityToken Jwt(TokenPair pair) => new JwtSecurityTokenHandler().ReadJwtToken(pair.AccessToken);
static object Body(string value) => new { refresh_token = value };

async Task<(int Code, string Body)> Send(HttpMethod method, string path,
    object? body = null, string? bearer = null, int? expected = null)
{
    using var request = new HttpRequestMessage(method, path);
    if (body != null) request.Content = JsonContent.Create(body);
    if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
    using var response = await server.Client.SendAsync(request);
    var code = (int)response.StatusCode;
    if (expected != null)
        Check(code == expected, $"{method} {path} — ожидался {expected}, получен {code}");
    return (code, await response.Content.ReadAsStringAsync());
}

async Task<TokenPair> Pair(string path, object body)
{
    var response = await Send(Post, "auth/" + path, body, expected: 200);
    var pair = JsonSerializer.Deserialize<TokenPair>(response.Body)!;
    Check(!string.IsNullOrEmpty(pair.AccessToken) && !string.IsNullOrEmpty(pair.RefreshToken),
        "В ответе нет access_token или refresh_token");
    return pair;
}

Task<TokenPair> Login(string name) => Pair("login", new { login = name, password });
Task<TokenPair> Rotate(string token) => Pair("refresh", Body(token));
Task Access(string? bearer, int code) => Send(Get, "tasks", bearer: bearer, expected: code);
Task InvalidRefresh(string value) => Send(Post, "auth/refresh", Body(value), expected: 401);

async Task Logout(TokenPair pair)
{
    var result = await Send(Post, "auth/logout", Body(pair.RefreshToken), pair.AccessToken, 204);
    revokedIds.Add(Jwt(pair).Id);
    Check(result.Body.Length == 0, "Ответ 204 не должен содержать тело");
}

try
{
    await server.RestartAsync();
    await Send(Post, "auth/register", new { login, password }, expected: 200);
    await Send(Post, "auth/register", new { login, password }, expected: 409);
    await Send(Post, "auth/login", new { login, password = "wrong" }, expected: 401);
    var user = await db.Users.AsNoTracking().SingleAsync(u => u.Login == login);
    Check(user.Role == "User" && user.PasswordHash != password, "Ошибка регистрации");
    var first = await Login(login);
    var jwt = Jwt(first);
    Check(Guid.TryParse(jwt.Id, out _) && jwt.ValidTo - jwt.ValidFrom == TimeSpan.FromSeconds(60),
        "Неверные jti или время действия JWT");
    var stored = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == user.Id);
    Check(stored.TokenHash == Hash(first.RefreshToken) && Convert.FromBase64String(first.RefreshToken).Length >= 32
        && Math.Abs((stored.ExpiresAt - DateTime.UtcNow.AddDays(7)).TotalSeconds) < 10, "Неверная запись RefreshTokens");
    Console.WriteLine("[01] Вход, SHA-256, 7 суток, JWT на 60 секунд — OK");

    await Access(first.AccessToken, 200);
    await Access(null, 401);
    Console.WriteLine("[02] Доступ к задачам с JWT и без него — 200 / 401");

    var second = await Rotate(first.RefreshToken);
    Check(first.AccessToken != second.AccessToken && first.RefreshToken != second.RefreshToken &&
          jwt.Id != Jwt(second).Id, "Пара не обновилась");
    Console.WriteLine("[03] При ротации изменились оба токена и jti — OK");
    await InvalidRefresh(first.RefreshToken);
    Console.WriteLine("[04] Повторное использование — 401");
    var unknown = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    await InvalidRefresh(unknown);
    await Send(Post, "auth/refresh", new { }, expected: 401);
    await Send(Post, "auth/logout", Body(unknown), second.AccessToken, 401);
    await Send(Post, "auth/logout", Body(second.RefreshToken), expected: 401);
    await Access(second.AccessToken, 200);
    Console.WriteLine("[05] Неизвестный токен и выход без JWT — 401, сессия сохранена");

    var expired = await Login(login);
    var hash = Hash(expired.RefreshToken);
    await db.RefreshTokens.Where(t => t.TokenHash == hash)
        .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
    await InvalidRefresh(expired.RefreshToken);
    await Send(Post, "auth/logout", Body(expired.RefreshToken), expired.AccessToken, 401);
    await Access(expired.AccessToken, 200);
    Console.WriteLine("[+] Просроченный Refresh Token — 401 при обновлении и выходе");

    Console.WriteLine("Ожидание окончания 60-секундного срока JWT…");
    var wait = Jwt(second).ValidTo.AddMilliseconds(500) - DateTime.UtcNow;
    if (wait > TimeSpan.Zero) await Task.Delay(wait);
    await Access(second.AccessToken, 401);
    await Send(Post, "auth/logout", Body(second.RefreshToken), second.AccessToken, 401);
    var fresh = await Rotate(second.RefreshToken);
    await Access(fresh.AccessToken, 200);
    Console.WriteLine("[06] Истёкший JWT — 401, обновление без JWT — 200");

    await Logout(fresh);
    await Access(fresh.AccessToken, 401);
    await InvalidRefresh(fresh.RefreshToken);
    Console.WriteLine("[07] Выход — 204 без тела, оба токена отклонены — 401 / 401");

    var admin = new User { Login = other, Role = "Admin" };
    admin.PasswordHash = new PasswordHasher<User>().HashPassword(admin, password);
    db.Users.Add(admin);
    await db.SaveChangesAsync();
    var a = await Login(login);
    var b = await Login(login);
    var c = await Login(other);
    await Send(Post, "auth/logout", Body(c.RefreshToken), a.AccessToken, 403);
    await Access(a.AccessToken, 200);
    await Access(c.AccessToken, 200);
    c = await Rotate(c.RefreshToken);
    Console.WriteLine("[08] Чужой Refresh Token — 403, обе сессии работают");

    await Send(Post, "auth/logout", Body(b.RefreshToken), a.AccessToken, 401);
    await Logout(a);
    await Access(b.AccessToken, 200);
    b = await Rotate(b.RefreshToken);
    Console.WriteLine("[09] Вторая сессия того же пользователя сохранилась — 200");

    var attempts = await Task.WhenAll(
        Send(Post, "auth/refresh", Body(b.RefreshToken)),
        Send(Post, "auth/refresh", Body(b.RefreshToken)));
    Check(attempts.Select(x => x.Code).Order().SequenceEqual(new[] { 200, 401 }), "Ошибка параллельной ротации");
    var winner = JsonSerializer.Deserialize<TokenPair>(attempts.Single(x => x.Code == 200).Body)!;
    await Access(winner.AccessToken, 200);
    await InvalidRefresh(b.RefreshToken);
    Console.WriteLine("[10] Два одновременных запроса — ровно один 200 и один 401");

    var task = await Send(Post, "tasks", new { title = "Тест", description = "Права" }, winner.AccessToken, 201);
    using var created = JsonDocument.Parse(task.Body);
    var id = created.RootElement.GetProperty("id").GetInt32();
    await Send(Get, "tasks/all", bearer: winner.AccessToken, expected: 403);
    await Send(Get, "tasks/all", bearer: c.AccessToken, expected: 200);
    await Send(Get, $"tasks/{id}", bearer: winner.AccessToken, expected: 200);
    await Send(Put, $"tasks/{id}", new { title = "Тест", description = "Готово", isCompleted = true },
        winner.AccessToken, 200);
    await Send(Delete, $"tasks/{id}", bearer: c.AccessToken, expected: 204);
    await Send(Get, $"tasks/{id}", bearer: winner.AccessToken, expected: 404);
    var privateTask = await Send(Post, "tasks", new { title = "Задача Admin", description = "" }, c.AccessToken, 201);
    using var adminTask = JsonDocument.Parse(privateTask.Body);
    var adminId = adminTask.RootElement.GetProperty("id").GetInt32();
    await Send(Get, $"tasks/{adminId}", bearer: winner.AccessToken, expected: 403);
    await Send(Put, $"tasks/{adminId}", new { title = "Тест", description = "", isCompleted = true },
        winner.AccessToken, 403);
    await Send(Delete, $"tasks/{adminId}", bearer: winner.AccessToken, expected: 403);
    await Send(Delete, $"tasks/{adminId}", bearer: c.AccessToken, expected: 204);
    Console.WriteLine("[+] Задачи и права User / Admin — OK");

    var loggedOut = await Login(login);
    var valid = await Login(login);
    var revoked = Jwt(loggedOut);
    await Logout(loggedOut);
    await server.RestartAsync();
    await Access(valid.AccessToken, 200);
    await Rotate(valid.RefreshToken);
    Console.WriteLine("[11] После перезапуска действующая пара работает — 200");
    await Access(loggedOut.AccessToken, 401);
    Check(DateTime.UtcNow < revoked.ValidTo, "JWT уже истёк, проверку отзыва нужно повторить");
    Console.WriteLine("[12] После перезапуска отозванный JWT отклонён до истечения срока — 401");
    await InvalidRefresh(loggedOut.RefreshToken);
    Console.WriteLine("[13] После перезапуска отозванный Refresh Token — 401");

    var revokedRow = await db.RevokedTokens.AsNoTracking().SingleAsync(t => t.Jti == revoked.Id);
    Check(revokedRow.ExpiresAt == revoked.ValidTo, "Срок отзыва не совпадает с exp");
    var hashes = await db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.TokenHash).ToListAsync();
    var winnerJti = Jwt(winner).Id;
    Check(hashes.Contains(Hash(winner.RefreshToken)) &&
          hashes.All(h => h.Length == 64 && h.All(Uri.IsHexDigit)) &&
          !await db.RevokedTokens.AnyAsync(t => t.Jti == winnerJti), "Ошибка хранения данных токенов");
    Console.WriteLine("[14] В SQL Server сохранены хеши, jti и срок отзыва — OK");

    var oldJti = Guid.NewGuid().ToString();
    revokedIds.Add(oldJti);
    db.RevokedTokens.Add(new RevokedToken { Jti = oldJti, ExpiresAt = DateTime.UtcNow.AddMinutes(-1) });
    await db.SaveChangesAsync();
    await Access(winner.AccessToken, 200);
    Check(!await db.RevokedTokens.AnyAsync(t => t.Jti == oldJti) &&
          await db.RevokedTokens.AnyAsync(t => t.Jti == revoked.Id), "Ошибка очистки");
    Console.WriteLine("[+] Очистка истёкших записей отзыва — OK");
}
finally
{
    var testUsers = db.Users.Where(u => u.Login == login || u.Login == other);
    await db.Tasks.Where(t => t.OwnerLogin == login || t.OwnerLogin == other).ExecuteDeleteAsync();
    await db.RefreshTokens.Where(t => testUsers.Any(u => u.Id == t.UserId)).ExecuteDeleteAsync();
    foreach (var jti in revokedIds)
        await db.RevokedTokens.Where(t => t.Jti == jti).ExecuteDeleteAsync();
    await testUsers.ExecuteDeleteAsync();
}
Console.WriteLine("Все 14 сценариев и дополнительные проверки пройдены.");
