# RabbitRDP License Server

Сервер выпускает подписанные ключи Pro/VIP после оплаты или административного
вызова. Ключи проверяются клиентом офлайн; сервер не знает об устройствах,
активациях и HWID. Сервер входит в AGPL-публикацию.

Оплата приходит через Tribute (цифровые товары и разовые донаты), выпущенный ключ
сохраняется и доступен администратору и покупателю на странице `/key/` после входа
через Telegram. Ключ дополнительно уходит на email, если адрес известен и настроен
SMTP.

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
- карточка доната: email, редакция, сумма, источник, платёж, товар, Telegram,
  выпущенный ключ с копированием и аудит;
- выпуск ключа для записи без ключа (нераспознанный товар, старые записи);
- отправка и повторная отправка ключа на email с отметкой о доставке.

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
| `SUPERRDP_TRIBUTE_API_KEY` | Ключ Tribute API; им проверяется подпись `trbt-signature`. Необязателен — без него вебхук отвечает 503. |
| `SUPERRDP_TELEGRAM_BOT_TOKEN` | Токен бота для проверки Telegram Login. Необязателен — без него `/key/` объясняет, как получить ключ иначе. |
| `SUPERRDP_SMTP_PASSWORD` | Пароль SMTP. Необязателен — без SMTP ключ остаётся в админке и на `/key/`. |

Параметры без секретов (`appsettings.json`, секция `LicenseServer`):
`DatabasePath`, `SigningKeyPath`, `SigningKeyId`, `PublicBaseUrl`, `SiteUrl`,
`ProPriceRub`, `VipPriceRub`, `Tribute:Products:<id>`, `Telegram:BotUsername`,
`Telegram:AuthMaxAgeSeconds`, `Smtp:Host`, `Smtp:Port`, `Smtp:User`, `Smtp:From`,
`Smtp:FromName`, `Smtp:EnableSsl`.

Карта товаров Tribute задаётся в конфигурации без секретов:

```json
{
  "LicenseServer": {
    "Tribute": {
      "Products": { "456": "vip", "457": "pro" }
    }
  }
}
```

## Развёртывание

1. Установите .NET 8 Runtime.
2. Разместите сборку и каталог `data/` вне веб-корня, доступ только сервисному пользователю.
3. Задайте переменные окружения через systemd/Windows-сервис, не в файле в git.
4. Поставьте перед приложением HTTPS-прокси (nginx / IIS / Caddy) и включите TLS.
   Публичный hostname — `lic.rabbitrdp.ru`, проксирует на локальный `:5180`.
   Прокси должен пропускать `/health`, `/webhooks/*`, `/key*` и `/v1/public/*`;
   `/admin*` и `/v1/admin*` дополнительно закрываются allowlist по IP.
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
| `POST` | `/webhooks/payments/{provider}` | Идемпотентный выпуск по `paymentId`; подпись `X-Signature` = HMAC-SHA256 тела. |
| `POST` | `/webhooks/tribute` | Покупки цифровых товаров и разовые донаты Tribute; подпись `trbt-signature` = HMAC-SHA256 тела ключом Tribute API. |
| `GET` | `/v1/public/telegram/config` | Имя бота для виджета Telegram Login (`botUsername`, `enabled`). |
| `POST` | `/v1/public/telegram/keys` | Ключи покупателя по подписи Telegram Login. |
| `GET` | `/key/` | Страница получения ключа (статическая, входит в сборку сервера). |

Админские (`Authorization: Bearer <SUPERRDP_ADMIN_TOKEN>`):

| Метод | Путь | Назначение |
| --- | --- | --- |
| `POST` | `/v1/admin/keys` | Выпуск ключа Pro/VIP. |
| `GET` | `/v1/admin/keys` | Список с поиском и фильтром по редакции. |
| `GET` | `/v1/admin/keys/{id}` | Карточка доната, ключ и аудит. |
| `POST` | `/v1/admin/keys/{id}/issue` | Выпуск ключа для записи без ключа (`{ "edition": "pro" }`). |
| `POST` | `/v1/admin/keys/{id}/email` | Отправка или повторная отправка ключа (`{ "email": "..." }` необязателен). |
| `GET` | `/v1/admin/stats` | Сводка для панели. |

Старые `/v1/trial`, `/v1/activate`, `/v1/refresh`, `/v1/deactivate` и
`/v1/revocations` удалены и отвечают 404.

## Tribute и страница ключа

1. В кабинете Tribute → Settings → API Keys сгенерируйте ключ и укажите webhook
   `https://lic.rabbitrdp.ru/webhooks/tribute`. Ключ положите в
   `SUPERRDP_TRIBUTE_API_KEY`.
2. Создайте цифровые товары Pro и VIP. Редакция определяется по карте
   `Tribute:Products`, затем по названию (`VIP`/`Pro`), затем для донатов в рублях —
   по сумме: не ниже `VipPriceRub` → VIP, не ниже `ProPriceRub` → Pro.
   Нераспознанная покупка сохраняется без ключа, ключ выпускается из админки.
3. Создайте бота у @BotFather, задайте `SUPERRDP_TELEGRAM_BOT_TOKEN` и
   `Telegram:BotUsername`, выполните `/setdomain lic.rabbitrdp.ru`. Покупатель
   открывает `https://lic.rabbitrdp.ru/key/`, входит через Telegram и видит свои ключи.
4. В сообщении товара Tribute укажите ссылку `https://lic.rabbitrdp.ru/key/` —
   Tribute не умеет подставлять уникальный ключ в сообщение товара.
5. SMTP необязателен: при `Smtp:Host` и `Smtp:From` ключ уходит письмом, если у
   покупателя известен email (веб-донаты). Без SMTP ключ доступен в админке и на
   `/key/`.

## Приватность

- Сервер не хранит HWID, IP-адреса устройств и приватный ключ подписи.
- Хранятся email, редакция, сумма, идентификатор платежа, Telegram-идентификатор,
  название товара и выпущенный ключ.
- Ключ хранится, чтобы администратор мог показать его, скопировать и отправить
  повторно; ключ даёт только косметические функции и не является DRM.
- В логах нет ключей, токенов и полных платёжных данных.

## Тесты

```powershell
dotnet test tests\RabbitRDP.LicenseServer.Tests -c Release
dotnet test tests\RabbitRDP.Licensing.Tests -c Release
```
