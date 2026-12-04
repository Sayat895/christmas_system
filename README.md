# Тайный Санта

Backend MVP: ASP.NET Core 8 Web API, EF Core, MySQL, анонимные пары и сервис уведомлений Python. Клиентская часть будет добавлена отдельным этапом.

## Локальный запуск

1. Запустите MySQL и создайте базу `secret_santa`.
2. Задайте строку подключения в `ConnectionStrings__Santa`, например:

   ```powershell
   $env:ConnectionStrings__Santa = "Server=localhost;Database=secret_santa;User=root;Password=ВАШ_ПАРОЛЬ"
   ```

3. При необходимости задайте `Notifications__Url` и `Notifications__Secret`. Без URL уведомления выключены.
4. Восстановите локальный инструмент, примените миграцию и запустите API:

   ```powershell
   dotnet tool restore
   dotnet ef database update --project src/Santa.Api --startup-project src/Santa.Api
   dotnet run --project src/Santa.Api
   ```

   Swagger доступен в Development по `/swagger`.

`ICurrentUserService` читает GUID из claim `NameIdentifier`. Подключите JWT/Auth middleware перед использованием пользовательских эндпоинтов. Готового модуля авторизации в репозитории не было.

## Основные маршруты

- `GET/POST /api/groups` — список групп и создание.
- `POST /api/groups/join`, `GET /api/groups/{id}` — вступление и карточка группы.
- `POST /api/groups/{id}/draw`, `GET /api/groups/{id}/recipient` — жеребьёвка организатором и только своя пара участника.
- `PUT /api/groups/{id}/wishlist` — свой вишлист и запреты для подарков.
- `POST /api/groups/{id}/exclusions` — исключения организатором.
- `PUT /api/groups/{id}/gift-purchased`, `PUT /api/groups/{id}/gift-received` — статусы участника.
- `GET /api/groups/{id}/progress` — общий прогресс без имён и пар.
- `GET/PUT /api/groups/{id}/reveal` — просмотр пар и настройка раскрытия.

## Тесты

```powershell
dotnet test Santa.sln
```
