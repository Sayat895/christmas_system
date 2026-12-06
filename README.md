# Secret Santa Circle

Веб-приложение и Telegram-бот для анонимного обмена новогодними подарками («Тайный Санта»): от создания группы и заполнения вишлистов до серверной жеребьёвки, анонимного чата и вручения подарков.

## Возможности

- **Регистрация и вход (Email и Telegram)** — классический вход по email/паролю (JWT), а также регистрация и быстрый вход по одноразовой ссылке через Telegram-бота (`/start`, `/login`) и привязка Telegram к существующему профилю.
- **Профиль и управление данными** — изменение имени и ссылки на аватар с синхронизацией во всех группах, полное удаление аккаунта с передачей прав организатора для групп накануне обмена.
- **Группы и приглашения** — создание неограниченного числа групп с названием, общим бюджетом, датой жеребьёвки и датой вручения; приглашение по коду, прямой ссылке или локально сгенерированному SVG QR-коду.
- **Вишлисты** — позиции с названием, ссылкой, размерами/деталями и комментарием, а также поле «Что точно не дарить».
- **Серверная жеребьёвка с исключениями** — распределение пар выполняется строго на сервере (вручную организатором или автоматически фоновым планировщиком в назначенную дату). Поддерживаются направленные исключения (пара или семья не дарят друг другу); если при заданных ограничениях составить пары невозможно, API возвращает понятную ошибку `422`.
- **Строгая анонимность** — каждый участник (включая организатора) видит только своего получателя и его вишлист; чужие пары защищены проверкой прав на бэкенде.
- **Анонимный чат** — двусторонняя переписка между дарителем и получателем без раскрытия личности Тайного Санты.
- **Статусы и прогресс** — отметки «Подарок куплен» и «Подарок получен», а для организатора — сводная шкала прогресса без имён и пар.
- **Раскрытие пар** — в день вручения организатор по желанию группы может открыть итоговый список «кто кому дарил».
- **Уведомления (в приложении, Telegram и Email)** — уведомления о жеребьёвке, новых анонимных сообщениях и приближении даты вручения приходят в центр уведомлений на сайте, в Telegram-бота и по SMTP (с очередью и повторными попытками при сбоях).
- **Новогодний адаптивный дизайн** — праздничное оформление, удобная вёрстка под телефон и ПК, доступный календарь с навигацией с клавиатуры.

## Стек и структура проекта

- **Backend:** C# 12, ASP.NET Core 8 Web API, Entity Framework Core 8, MySQL 8, MailKit (SMTP), QRCoder.
- **Telegram-бот:** Python 3.12, FastAPI, Uvicorn, HTTPX (`src/Santa.Bot`).
- **Frontend:** адаптивное веб-приложение на нативных ES-модулях (`HTML5`, `CSS3`, `JavaScript`).
- **Тесты:** xUnit, EF Core InMemory (`68` автоматических тестов).

```text
src/
├── Santa.Api/
│   ├── Contracts/       # DTO запросов и ответов API с валидацией
│   ├── Controllers/     # Контроллеры авторизации, Telegram-интеграции, групп, чата и уведомлений
│   ├── Data/            # Контекст EF Core и фабрика миграций
│   ├── Domain/          # Доменные сущности и исключения предметной области
│   ├── Migrations/      # Миграции схемы MySQL
│   ├── Services/        # Бизнес-логика, алгоритм жеребьёвки, почтовая очередь, webhook и планировщик
│   └── wwwroot/         # Веб-интерфейс (index.html, styles.css, app.js, api.js, ui.js, dialogs.js, date-picker.js)
└── Santa.Bot/
    ├── Dockerfile       # Образ сервиса Telegram-бота
    ├── bot.py           # Long-polling Telegram-бота и HTTP-приёмник уведомлений /notify
    └── requirements.txt # Зависимости Python
tests/
└── Santa.Api.Tests/     # Тесты жеребьёвки, авторизации, Telegram-привязки, чата, уведомлений и удаления аккаунта
```

## Быстрый старт в Docker Compose

1. Создайте файл `.env` в корне репозитория на основе `.env.example` (или задайте переменные в терминале). Обязателен только `JWT_SIGNING_KEY` длиной не менее 32 байт:

```powershell
$bytes = New-Object byte[] 48
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$env:JWT_SIGNING_KEY = [Convert]::ToBase64String($bytes)
```

Если вы подключаете Telegram-бота, дополнительно задайте в `.env`:

```env
TELEGRAM_BOT_TOKEN=токен_от_BotFather
TELEGRAM_BOT_USERNAME=имя_вашего_бота_без_@
NOTIFICATIONS_SECRET=случайный_внутренний_секрет
SANTA_WEB_BASE_URL=http://192.168.1.25:5019
```

Замените IP на адрес компьютера, где запущен API (`ipconfig` в Windows), либо укажите публичный HTTPS-адрес. Не используйте `localhost`: ссылка открывается на телефоне пользователя и тогда ведёт на сам телефон. Для запуска только на одном компьютере можно указать `http://localhost:5019`.

2. Соберите и запустите сервисы (`mysql`, `api`, `bot`):

```powershell
docker compose up --build -d
```

При старте API автоматически применит миграции EF Core к MySQL.
- Веб-приложение: `http://localhost:5019/`
- Swagger UI (в окружении `Development`): `http://localhost:5019/swagger`
- Проверка здоровья бота: `http://localhost:8000/health`

Чтобы пригласить участников с телефона в одной локальной сети, укажите `http://<IPv4-компьютера>:5019` в поле «Адрес сайта для приглашения» на карточке группы — ссылка и QR-код перестроятся автоматически.

Остановка контейнеров:

```powershell
docker compose down
```

## Работа с Telegram-ботом

Бот в `src/Santa.Bot` поддерживает регистрацию, вход и привязку существующего аккаунта.

1. На странице входа откройте бота и нажмите Telegram-кнопку «Start». Telegram требует это первое действие от пользователя; бот не может начать переписку сам.
2. В меню бота выберите «Создать аккаунт» или «Войти на сайт». Для создания аккаунта отправьте имя. Для входа бот пришлёт кнопку «Открыть сайт» с одноразовой ссылкой на 5 минут.
3. Ссылка открывает сайт и обменивает одноразовый код на сессию. Если сайт уже открыт в другой вкладке того же браузера и на том же адресе, вкладка автоматически обновит состояние входа. Разные адреса (`localhost`, LAN-IP, публичный домен) имеют отдельные сессии браузера.
4. Для привязки Telegram к существующему email-аккаунту войдите на сайт, откройте «Профиль» → «Привязать Telegram» и откройте ссылку `https://t.me/<бот>?start=КОД` (код действует 15 минут).

Для входа на телефон настройте `SANTA_WEB_BASE_URL` на доступный телефону LAN-IP или публичный HTTPS-адрес. Если переменная пустая или содержит `localhost`, бот сообщит об ошибке настройки, а не отправит заведомо нерабочую ссылку.

## Локальный запуск для разработки

1. Запустите контейнер MySQL 8:

```powershell
docker run --name santa-mysql `
  -e MYSQL_ROOT_PASSWORD=santa-local-pass `
  -e MYSQL_DATABASE=secret_santa `
  -p 127.0.0.1:3306:3306 `
  -d mysql:8.0
```

2. Задайте переменные окружения и запустите API:

```powershell
$bytes = New-Object byte[] 48
[System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
$env:JWT_SIGNING_KEY = [Convert]::ToBase64String($bytes)
$env:ConnectionStrings__Santa = "Server=localhost;Port=3306;Database=secret_santa;User=root;Password=santa-local-pass"

dotnet restore Santa.sln
dotnet run --project src/Santa.Api
```

## Переменные окружения

| Переменная (Compose / `.env`) | Ключ конфигурации ASP.NET | Описание |
|---|---|---|
| `JWT_SIGNING_KEY` | `JWT_SIGNING_KEY` / `Jwt:SigningKey` | Секретный ключ подписи JWT (обязателен, минимум 32 байта) |
| — | `ConnectionStrings__Santa` | Строка подключения к MySQL 8 |
| `TELEGRAM_BOT_TOKEN` | — | Токен Telegram-бота от `@BotFather` (для сервиса `bot`) |
| `TELEGRAM_BOT_USERNAME` | `Telegram__Username` | Имя Telegram-бота для генерации deep-link ссылок |
| `SANTA_WEB_BASE_URL` | — | Публичный адрес веб-приложения для ссылок входа из бота |
| `NOTIFICATIONS_URL` | `Notifications__Url` | Внутренний адрес webhook бота (`http://bot:8000/notify`) |
| `NOTIFICATIONS_SECRET` | `Notifications__Secret` | Общий секрет заголовка `X-Internal-Secret` между `api` и `bot` |
| `EMAIL_SMTP_HOST` | `Email__SmtpHost` | SMTP-сервер для отправки email-уведомлений |
| `EMAIL_SMTP_PORT` | `Email__SmtpPort` | Порт SMTP (`587` по умолчанию) |
| `EMAIL_USERNAME` | `Email__Username` | Логин SMTP-аккаунта |
| `EMAIL_PASSWORD` | `Email__Password` | Пароль приложения SMTP |
| `EMAIL_FROM_ADDRESS` | `Email__FromAddress` | Email отправителя |
| `EMAIL_FROM_NAME` | `Email__FromName` | Имя отправителя (`Тайный Санта` по умолчанию) |
| `EMAIL_USE_SSL` | `Email__UseSsl` | `false` для STARTTLS (`587`), `true` для SSL/TLS (`465`) |

## Тестирование

```powershell
dotnet test Santa.sln
```

Набор .NET содержит 69 тестов: жеребьёвка с исключениями, регистрация и вход, одноразовые Telegram-коды, изоляция пар, чат, уведомления, очередь SMTP и удаление аккаунта.

Для четырёх тестов Python-бота (Python 3.12) создайте виртуальное окружение и установите зависимости:

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r src/Santa.Bot/requirements.txt
.\.venv\Scripts\python.exe -m unittest discover -s tests -p test_telegram_bot.py
```

## Справочник API

### Авторизация, профиль и Telegram (`/api/auth`, `/api/telegram`)

| Метод и маршрут | Назначение |
|---|---|
| `POST /api/auth/register` | Регистрация по email и паролю |
| `POST /api/auth/login` | Вход по email и паролю |
| `GET /api/auth/telegram/bot-info` | Публичная ссылка на Telegram-бота для экрана входа |
| `POST /api/auth/telegram/web-login` | Обмен одноразового кода из Telegram-бота на JWT |
| `GET /api/auth/me` | Профиль текущего пользователя |
| `PUT /api/auth/me` | Обновление имени и аватара во всех группах |
| `POST /api/auth/telegram/link-code` | Генерация 15-минутного кода привязки Telegram |
| `DELETE /api/auth/telegram` | Отвязка Telegram от email-аккаунта |
| `GET /api/auth/me/deletion-impact` | Предварительный расчёт последствий удаления аккаунта |
| `DELETE /api/auth/me` | Удаление аккаунта (с передачей прав организатора при необходимости) |
| `POST /api/telegram/register` | Внутренний маршрут бота (`X-Internal-Secret`): регистрация по `chat_id` |
| `POST /api/telegram/login` | Внутренний маршрут бота (`X-Internal-Secret`): выпуск кода входа по `chat_id` |
| `POST /api/telegram/link` | Внутренний маршрут бота (`X-Internal-Secret`): привязка `chat_id` по коду |

### Группы и обмен подарками (`/api/groups`)

| Метод и маршрут | Назначение |
|---|---|
| `GET /api/groups` | Список групп текущего пользователя |
| `POST /api/groups` | Создание новой группы |
| `POST /api/groups/join` | Вступление в группу по коду или ссылке приглашения |
| `GET /api/groups/{groupId}` | Детали группы, участники, статусы и ограничения |
| `PUT /api/groups/{groupId}` | Изменение настроек группы до жеребьёвки |
| `DELETE /api/groups/{groupId}` | Удаление группы организатором до жеребьёвки |
| `DELETE /api/groups/{groupId}/membership` | Выход участника из группы до жеребьёвки |
| `GET /api/groups/{groupId}/invite-qr?url=...` | Генерация SVG QR-кода приглашения |
| `POST /api/groups/{groupId}/exclusions` | Добавление исключения жеребьёвки |
| `DELETE /api/groups/{groupId}/exclusions/{exclusionId}` | Удаление исключения |
| `POST /api/groups/{groupId}/draw` | Ручной запуск жеребьёвки организатором |
| `GET /api/groups/{groupId}/recipient` | Карточка и вишлист своего получателя |
| `GET / PUT /api/groups/{groupId}/wishlist` | Просмотр и сохранение собственного вишлиста |
| `PUT /api/groups/{groupId}/gift-purchased` | Отметка «Подарок куплен» |
| `PUT /api/groups/{groupId}/gift-received` | Отметка «Подарок получен» |
| `GET /api/groups/{groupId}/progress` | Обезличенный прогресс подарков (только для организатора) |
| `GET / PUT /api/groups/{groupId}/reveal` | Просмотр и переключение раскрытия пар в день вручения |

### Анонимный чат и уведомления

| Метод и маршрут | Назначение |
|---|---|
| `GET /api/groups/{groupId}/chat` | Список доступных анонимных диалогов участника |
| `GET /api/groups/{groupId}/chat/{assignmentId}/messages` | Последние 200 сообщений переписки пары |
| `POST /api/groups/{groupId}/chat/{assignmentId}/messages` | Отправка сообщения в анонимный чат |
| `GET /api/notifications` | Последние уведомления пользователя |
| `GET /api/notifications/unread-count` | Число непрочитанных уведомлений |
| `PUT /api/notifications/{notificationId}/read` | Отметка уведомления прочитанным |
| `POST /api/notifications/test-email` | Отправка проверочного письма по SMTP |

## Безопасность и персональные данные

- Пароли хешируются через `PasswordHasher<UserAccount>`, внутренний канал между API и Telegram-ботом защищён сравнением секрета за константное время (`FixedTimeEquals` / `hmac.compare_digest`), ключи API не хранятся в репозитории.
- Проверка прав доступа к парам, чатам и настройкам групп выполняется на сервере; при удалении аккаунта выпущенные JWT сразу отклоняются через `OnTokenValidated`.
- Собирается минимум персональных данных (`email` или `Telegram chat_id`, отображаемое имя и необязательный URL аватара); предусмотрено полное удаление аккаунта.
