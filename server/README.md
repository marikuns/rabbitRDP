# RabbitRDP License Server

Сервер выпускает подписанные ключи Pro/VIP после оплаты или административного
вызова. Ключи проверяются клиентом офлайн; сервер не знает об устройствах,
активациях и HWID. Сервер входит в AGPL-публикацию.

- Платформа: ASP.NET Core minimal API, `net8.0`.
- Публичный адрес API: **`https://lic.rabbitrdp.ru`** (health: `/health`, админка: `/admin`).
- Хранилище: SQLite (`Microsoft.Data.Sqlite`), файл по умолчанию `data/license-server.db`.
- Подпись: приватный ECDSA P-256 ключ на сервере; клиент проверяет подпись
  встроенным публичным ключом по `kid`.

## Модель

- **Free** — клиент без ключа, без сети и без ограничений.
- **Pro** — подписанный ключ с бейджем, темой и рамкой. Рекомендуемый донат
  500 ₽ (200–1000 ₽), ~$6 / €5.
- **VIP** — подписанный ключ с бейджем VIP, ранними сборками и приоритетной
  поддержкой. Рекомендуемый донат 1500 ₽ (от 1000 ₽), ~$17 / €15.

Нет trial, активаций, мест, продления, отзыва и списка CRL. Ключ не привязан к
компьютеру: это honor-based donation-модель, а не DRM.

## Быстрый старт (Development)

```powershell
cd server\RabbitRDP.LicenseServer
dotnet run
# http://localhost:5180/health
```

В окружении `Development` сервер сам подставляет тестовые секреты, но **не**
создаёт ключ подписи: файл `data/signing-key.pem` должен существовать. Пути в
`appsettings.Development.json` считаются от каталога проекта, поэтому после
`dotnet run` используются `server/data/signing-key.pem` и
`server/data/license-server.db`. Если ключа нет, сервер завершается с ошибкой и
печатает фактический путь.

При старте сервер печатает `kid`, публичный ключ и его отпечаток. Те же поля
(`publicKey`, `keyFingerprint`) и `publicBaseUrl` отдаёт `GET /health`; сравните
их с `LicensePublicKeys.Default[kid]` в клиенте. Если для существующего `kid`
загружен другой ключ, сервер не запускается — иначе клиент отвергнет все ключи.

## Запуск с боевым ключом (Production)

Из корня репозитория:

```powershell
powershell -ExecutionPolicy Bypass -File .\start-server.ps1
# локально: http://127.0.0.1:5180/health, http://127.0.0.1:5180/admin
# публично: https://lic.rabbitrdp.ru/health, https://lic.rabbitrdp.ru/admin
```

Скрипт собирает Release, запускает сервер в окружении `Production` и задаёт
`ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_URLS`, `LicenseServer__DatabasePath`,
`LicenseServer__SigningKeyPath`, `LicenseServer__SigningKeyId`,
`LicenseServer__PublicBaseUrl`, `SUPERRDP_SIGNING_KEY_PATH`,
`SUPERRDP_SIGNING_KID`, `SUPERRDP_ADMIN_TOKEN`, `SUPERRDP_WEBHOOK_SECRET`.
При остановке прежние значения восстанавливаются.

По умолчанию используются `server/data/signing-key.pem` и
`server/data/license-server.db`. Другой ключ, адрес или секреты передаются
параметрами:

```powershell
.\start-server.ps1 -SigningKeyPath .\signing-key.pem -Urls http://0.0.0.0:5180
.\start-server.ps1 -AdminToken '...' -WebhookSecret '...'
```

Если секрет не передан и не задан в окружении, скрипт печатает предупреждение и
берёт development-значение. Для реального развёртывания задайте свои секреты;
`-NoBuild` пропускает сборку.

## Веб-админка

В production панель доступна по адресу `https://lic.rabbitrdp.ru/admin`
(локально — `http://localhost:5180/admin`). Вход — по значению
`SUPERRDP_ADMIN_TOKEN`; в `Development` это `superrdp-development-admin`, если
переменная не задана.

Возможности:

- сводка: всего донатов, Pro, VIP, сумма в рублях;
- список донатов с поиском по ID/email и фильтром по редакции;
- выпуск ключа (email, редакция Pro/VIP, необязательная сумма) с показом ключа
  один раз;
- карточка доната: email, редакция, сумма, источник, платёж, аудит.

Токен хранится только в `sessionStorage` вкладки и уходит в
`Authorization: Bearer`. В production рекомендуется закрыть `/admin` вторым слоем
на прокси (VPN или basic auth), не полагаясь только на токен.

## Переменные окружения

Секреты **никогда** не хранятся в репозитории. В `Production` обязательны
`SUPERRDP_ADMIN_TOKEN` и `SUPERRDP_WEBHOOK_SECRET`, иначе сервер падает на старте.

Имена `SUPERRDP_*` сохранены для совместимости с существующими развёртываниями.

| Переменная | Назначение |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` на боевом сервере. |
| `SUPERRDP_ADMIN_TOKEN` | Bearer-токен админ-API (`/v1/admin/*`). |
| `SUPERRDP_WEBHOOK_SECRET` | Секрет HMAC для вебхука оплаты. |
| `SUPERRDP_SIGNING_KEY_PATH` | Путь к приватному ключу подписи (PEM). По умолчанию `data/signing-key.pem` (`../data/...` в Development). |
| `SUPERRDP_SIGNING_KID` | Идентификатор активного ключа. По умолчанию `k2026a`. |
| `LicenseServer__PublicBaseUrl` | Публичный HTTPS-адрес API. По умолчанию `https://lic.rabbitrdp.ru`. |

Параметры без секретов (`appsettings.json`, секция `LicenseServer`):
`DatabasePath`, `SigningKeyPath`, `SigningKeyId`, `PublicBaseUrl`, `ProPriceRub`,
`VipPriceRub`.

## Развёртывание

1. Установите .NET 8 Runtime.
2. Разместите сборку и каталог `data/` вне веб-корня, доступ только сервисному пользователю.
3. Задайте переменные окружения через systemd/Windows-сервис, не в файле в git.
4. Поставьте перед приложением HTTPS-прокси (nginx / IIS / Caddy) и включите TLS.
   Публичный hostname — `lic.rabbitrdp.ru`, проксирует на локальный `:5180`.
5. Проверьте `GET https://lic.rabbitrdp.ru/health` — должно вернуться
   `{"status":"ok", ...}` с `publicBaseUrl`.

## Генерация пары ключей подписи

```powershell
openssl ecparam -name prime256v1 -genkey -noout -out data/signing-key.pem
openssl ec -in data/signing-key.pem -pubout -outform DER -out data/signing-key.pub.der
```

Приватный ключ (`signing-key.pem`) остаётся только на сервере. Публичный ключ
(`.der`) кодируется в Base64 и добавляется в клиент
`Licensing/RabbitRDP.Licensing.Core/LicensePublicKeys.cs` под новым `kid`:

```csharp
["k2026b"] = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE...",
```

Клиентская сборка должна знать публичные ключи всех активных `kid`, чтобы старые
ключи продолжали проверяться.

## Ротация ключа

1. Сгенерируйте новую пару, положите приватный ключ на сервер.
2. Добавьте новый публичный ключ в клиент (новый `kid`), выпустите обновление.
3. Переключите `SUPERRDP_SIGNING_KID` / `SigningKeyId` на новый ключ.
4. Старые ключи продолжают работать: сроков у них нет.

## SQLite: размещение и бэкап

- Файл БД и `-wal`/`-shm` держите на локальном диске, не в сетевой папке.
- Бэкап — копия файла в согласованной точке:

```powershell
sqlite3 data/license-server.db ".backup 'backup/license-server-$(Get-Date -Format yyyyMMdd-HHmm).db'"
```

- В БД есть email покупателей и идентификаторы платежей; храните бэкапы
  зашифрованными.

## API

Базовый адрес: `https://lic.rabbitrdp.ru`.

Публичные:

| Метод | Путь | Назначение |
| --- | --- | --- |
| `GET` | `/health` | Состояние, `publicBaseUrl`, `kid`, публичный ключ. |
| `POST` | `/webhooks/payments/{provider}` | Идемпотентный выпуск по `paymentId`; подпись `X-Signature` = HMAC-SHA256 тела. Публичный URL: `https://lic.rabbitrdp.ru/webhooks/payments/{provider}`. |

Админские (`Authorization: Bearer <SUPERRDP_ADMIN_TOKEN>`):

| Метод | Путь | Назначение |
| --- | --- | --- |
| `POST` | `/v1/admin/keys` | Выпуск ключа Pro/VIP. |
| `GET` | `/v1/admin/keys` | Список с поиском и фильтром по редакции. |
| `GET` | `/v1/admin/keys/{id}` | Карточка доната и аудит. |
| `GET` | `/v1/admin/stats` | Сводка для панели. |

Старые `/v1/trial`, `/v1/activate`, `/v1/refresh`, `/v1/deactivate` и
`/v1/revocations` удалены и отвечают 404.

## Приватность

- Сервер не хранит HWID, IP-адреса устройств и сырые ключи.
- Хранятся только email, редакция, сумма, идентификатор платежа и время выпуска.
- В логах нет ключей и полных платёжных данных.

## Тесты

```powershell
dotnet test tests\RabbitRDP.LicenseServer.Tests -c Release
dotnet test tests\RabbitRDP.Licensing.Tests -c Release
```
