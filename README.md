# Практическая работа № 9. Управление жизненным циклом JWT

Проект продолжает [практическую работу № 8](https://github.com/ViktorSestakov/pr8_TRPO/tree/6fce77ef55b5e88b38c530511baf854a12445896). Используются ASP.NET Core 8, Entity Framework Core 8.0.33 и MS SQL Server. Существующие маршруты задач, роли и проверка владельца сохранены.

## Запуск с базой из работы № 8

1. Распакуйте архив. В SSMS выберите свою учебную БД с таблицами `dbo.Users` и `dbo.Tasks`. Выполните [Database/02_tokens.sql](Database/02_tokens.sql). Скрипт создаёт только недостающие таблицы токенов. Повторный запуск сохраняет данные.
2. Откройте `pr9_TRPO.sln` в Visual Studio 2022 с установленным .NET 8 SDK. Выберите запускаемым проектом **pr9_TRPO** и профиль **https**.
3. Если восьмая работа работала на этом компьютере через User Secrets, её настройки подхватятся автоматически. Сохранены прежний `UserSecretsId`, имена `ConnectionStrings:DefaultConnection` и `Jwt:Key`. Если они ещё не заданы, см. следующий раздел.
4. Запустите проект клавишей F5. Откройте [Swagger](https://localhost:7136/swagger). Для запуска из PowerShell перейдите в каталог с решением и выполните команды ниже.

```powershell
dotnet build pr9_TRPO.sln -m:1
dotnet run --project pr9_TRPO.csproj --launch-profile https
```

Если локальному сертификату разработки ещё нет доверия, выполните `dotnet dev-certs https --trust`. Для проверки только на своём компьютере доступен и профиль `http` по адресу [http://localhost:5296/swagger](http://localhost:5296/swagger).

## Настройки на новом компьютере

В Visual Studio откройте «Управление секретами пользователя» у проекта **pr9_TRPO**. Укажите строку подключения к своей базе SQL Server и постоянный случайный ключ JWT длиной от 32 байт. Секреты остаются вне проекта. Изменения в этом хранилище применяются и к работе № 8 на том же компьютере.

Если создаёте базу с нуля, сначала выберите пустую учебную БД, выполните [Database/01_create_tables.sql](Database/01_create_tables.sql), затем [Database/02_tokens.sql](Database/02_tokens.sql). При отсутствии `admin123` один раз задайте секрет `Admin:Password`. При первом запуске API создаст администратора с хешем этого пароля. У существующего администратора пароль сохранится.

Пример начальной настройки в PowerShell для уже созданной локальной базы с Windows-аутентификацией. Подставьте имя своего сервера и базы. Команды генерации ключа выполняйте только при первой настройке. При смене ключа ранее выданные JWT перестанут проходить проверку подписи.

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Database=Pr9;Integrated Security=True;TrustServerCertificate=True" --project pr9_TRPO.csproj
$bytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
dotnet user-secrets set "Jwt:Key" ([Convert]::ToBase64String($bytes)) --project pr9_TRPO.csproj
```

Для подключения к учебному серверу используйте параметры, выданные для работы № 8. Не храните пароль SQL Server и ключ JWT в репозитории.

## Проверка через Swagger

Базовый путь всех запросов — `/api/v1`. Запросы для последовательного выполнения также собраны в [pr9_TRPO.http](pr9_TRPO.http). Данные `student` и `123456` в нём приведены для локального примера из задания.

| Метод | Путь | Параметры и результат |
|---|---|---|
| POST | `/auth/register` | `login` и `password`. Создаётся User, при повторе возвращается 409. |
| POST | `/auth/login` | `login` и `password`. При успехе выдаётся пара токенов, при ошибке 401. |
| POST | `/auth/refresh` | Только `refresh_token` в JSON. Возвращает новую пару или 401. |
| POST | `/auth/logout` | JWT и `refresh_token` из одной пары. Успех даёт 204 без тела, недействительный токен 401, чужой действующий Refresh Token 403. |
| GET, POST | `/tasks` | Список своих задач и создание задачи для авторизованного пользователя. |
| GET, PUT, DELETE | `/tasks/{id}` | Чтение, изменение и удаление доступны владельцу и Admin. |
| GET | `/tasks/all` | Список всех задач доступен только Admin. |

1. Зарегистрируйте пользователя или войдите под имеющейся учётной записью. В ответе на вход есть поля `access_token` и `refresh_token`.
2. Нажмите **Authorize**, вставьте значение `access_token` без кавычек и без слова `Bearer`. Вызовите `GET /tasks` в течение 60 секунд.
3. Вызовите `POST /auth/refresh` с телом `{"refresh_token":"значение из ответа на вход"}`. Повтор старого запроса должен дать 401. Для обновления JWT не нужен.
4. В **Authorize** замените JWT на новый. Передайте новый Refresh Token в таком же JSON в `POST /auth/logout`. Ожидается 204. После этого `GET /tasks` с отозванным JWT и повторный обмен соответствующего Refresh Token дают 401.
5. Сразу после выхода выполните [Database/03_check.sql](Database/03_check.sql) в SSMS. В `RevokedTokens` виден идентификатор `jti` и срок его действия. После истечения срока запись удаляется при следующей проверке действительного JWT.

## Как устроено решение

- [JwtService](Services/JwtService.cs) создаёт JWT на 60 секунд с уникальным `jti`, логином, ролью, ID пользователя и ID строки Refresh Token (`rt_id`). Подписанное поле `rt_id` исключает выход с токенами из разных сессий одного пользователя. Допуск `ClockSkew` равен нулю.
- [RefreshTokenService](Services/RefreshTokenService.cs) генерирует 32 случайных байта, возвращает Base64 клиенту и хранит SHA-256 от UTF-8-строки в виде 64 шестнадцатеричных символов. Срок каждой новой записи составляет 7 суток. Все даты сохраняются в UTC.
- Ротация удаляет старую запись условным запросом с проверкой срока, владельца, хеша и ID. Новая пара создаётся только при удалении ровно одной строки. Если два запроса одновременно прочитали одну запись, второй не сможет удалить её повторно.
- Выход удаляет только переданный Refresh Token и через [RevokedTokenService](Services/RevokedTokenService.cs) записывает `jti` и `exp` текущего JWT. Обе операции используют один контекст и одну транзакцию. Ошибка до фиксации откатывает изменения. При обычной ротации старый JWT остаётся действителен до своего `exp`.
- [Program.cs](Program.cs) проверяет отзыв в `OnTokenValidated`. Сервисы зарегистрированы как Scoped. Пароли обрабатываются через `PasswordHasher<User>`.

## Повторная генерация моделей Database First

В [Models](Models) уже включены модели и контекст, сгенерированные из четырёх таблиц SQL Server. Название `Pr8Context` сохранено для совместимости. Миграции не требуются. Если структура БД изменится, настройте подключение и выполните в PowerShell из каталога решения следующие команды. Параметр `--force` перезапишет сгенерированные файлы.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet tool restore
dotnet ef dbcontext scaffold "Name=ConnectionStrings:DefaultConnection" Microsoft.EntityFrameworkCore.SqlServer --context Pr8Context --output-dir Models --table dbo.Users --table dbo.Tasks --table dbo.RefreshTokens --table dbo.RevokedTokens --no-onconfiguring --force
```

## Автопроверка

Проект [Checks](Checks/Program.cs) проверяет 14 сценариев задания на реальном SQL Server и перезапускает отдельный процесс API. Подготовьте **отдельную тестовую базу** скриптами 01 и 02. Укажите её подключение в переменной `PR9_TEST_CONNECTION`. Если в ней ещё нет `admin123`, задайте `Admin__Password` для первого запуска. Для примера ниже предполагается, что локальная база `Pr9Test` уже создана.

```powershell
$env:PR9_TEST_CONNECTION = "Server=localhost;Database=Pr9Test;Integrated Security=True;TrustServerCertificate=True"
$env:Admin__Password = [Guid]::NewGuid().ToString("N")
dotnet run --project Checks/Checks.csproj -c Release
```

Запуск занимает чуть больше минуты, поскольку проверка дожидается настоящего истечения JWT. Проверяющая программа создаёт временного пользователя, администратора и задачи. В конце она удаляет свои тестовые записи. Штатный `admin123` остаётся в БД. Секрет подписи для тестов создаётся на время запуска и сохраняется между двумя процессами API. Результаты контрольного запуска приведены в [протоколе](Results/Protokol_PR9.pdf) и [журнале](Results/checks.txt).
