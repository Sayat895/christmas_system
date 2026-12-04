# Тайный Санта

ASP.NET Core 8 Web API, EF Core, MySQL и адаптивный Vanilla JS интерфейс для обмена подарками. Уведомления отправляются Python-сервису, если настроен его адрес.

## Локальный запуск

1. Запустите MySQL и создайте базу `secret_santa`.
2. Задайте строку подключения в `ConnectionStrings__Santa`, например:

   ```powershell
   $env:ConnectionStrings__Santa = "Server=localhost;Database=secret_santa;User=root;Password=ВАШ_ПАРОЛЬ"
   ```

3. При необходимости настройте `Notifications__Url` и `Notifications__Secret`. Если интерфейс работает на отдельном домене, добавьте его адрес в `Cors__AllowedOrigins__0`.
4. Восстановите локальный инструмент, примените миграцию и запустите API:

   ```powershell
   dotnet tool restore
   dotnet ef database update --project src/Santa.Api --startup-project src/Santa.Api
   dotnet run --project src/Santa.Api
   ```

   Интерфейс доступен по `/`, Swagger — в Development по `/swagger`.

`ICurrentUserService` читает GUID из claim `NameIdentifier`. Подключите JWT/Auth middleware перед использованием пользовательских эндпоинтов. Готового модуля авторизации в репозитории нет. Если интерфейс открыт на отдельном домене, укажите адрес API и JWT в настройках.

## Основные маршруты

- `GET/POST /api/groups` — список групп и создание.
- `PUT/DELETE /api/groups/{id}` — изменение и удаление группы до жеребьёвки.
- `POST /api/groups/join`, `GET /api/groups/{id}` — вступление и карточка группы.
- `POST /api/groups/{id}/draw`, `GET /api/groups/{id}/recipient` — жеребьёвка и просмотр своей пары.
- `GET/PUT /api/groups/{id}/wishlist` — чтение и обновление своего вишлиста.
- `POST /api/groups/{id}/exclusions`, `DELETE /api/groups/{id}/exclusions/{exclusionId}` — настройка исключений.
- `PUT /api/groups/{id}/gift-purchased`, `PUT /api/groups/{id}/gift-received` — статусы участника.
- `GET /api/groups/{id}/progress` — агрегированный прогресс без имён и пар.
- `GET/PUT /api/groups/{id}/reveal` — просмотр пар и настройка раскрытия.

## Проверка

```powershell
dotnet test Santa.sln
```
