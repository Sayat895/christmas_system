import asyncio
import hmac
import logging
import os
from contextlib import asynccontextmanager
from urllib.parse import urlencode, urlsplit

import httpx
from fastapi import FastAPI, Header, HTTPException

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s %(levelname)s [%(name)s] %(message)s",
)
logger = logging.getLogger("santa.bot")

TELEGRAM_BOT_TOKEN = os.getenv("TELEGRAM_BOT_TOKEN", "").strip()
SANTA_API_BASE_URL = os.getenv("SANTA_API_BASE_URL", "http://api:8080").rstrip("/")
INTERNAL_SECRET = os.getenv("NOTIFICATIONS_SECRET", "").strip()
BOT_PORT = int(os.getenv("BOT_PORT", "8000"))
WEB_BASE_URL = os.getenv("SANTA_WEB_BASE_URL", "").rstrip("/")

EVENT_MESSAGES = {
    "draw.completed": "🎄 Жеребьёвка проведена! Откройте приложение, чтобы узнать своего получателя.",
    "chat.message": "✉️ Вам пришло новое анонимное сообщение в Тайном Санте.",
    "exchange.reminder": "🎁 Скоро день вручения подарков! Проверьте статус своего подарка.",
}
BOT_COMMANDS = [
    {"command": "start", "description": "Начать работу"},
    {"command": "login", "description": "Войти на сайт"},
    {"command": "register", "description": "Создать аккаунт"},
    {"command": "cancel", "description": "Отменить действие"},
    {"command": "help", "description": "Показать команды"},
]
START_KEYBOARD = {
    "keyboard": [[{"text": "Войти на сайт"}, {"text": "Создать аккаунт"}]],
    "resize_keyboard": True,
    "input_field_placeholder": "Выберите действие",
}
REMOVE_KEYBOARD = {"remove_keyboard": True}

chats_awaiting_display_name: set[int] = set()
http_client: httpx.AsyncClient | None = None
polling_task: asyncio.Task | None = None


def is_bot_polling_configured() -> bool:
    return bool(TELEGRAM_BOT_TOKEN and INTERNAL_SECRET)


def build_web_login_link(web_login_code: str | None) -> str:
    parsed_base_url = urlsplit(WEB_BASE_URL)
    if parsed_base_url.scheme not in {"http", "https"} or not parsed_base_url.netloc:
        return ""
    if parsed_base_url.hostname in {"localhost", "127.0.0.1", "::1"}:
        return ""
    if not web_login_code:
        return WEB_BASE_URL
    return f"{WEB_BASE_URL}/?{urlencode({'tg_login': web_login_code})}"


def parse_command(text: str) -> tuple[str, str]:
    if not text or not text.startswith("/"):
        return "", ""
    parts = text.split(maxsplit=1)
    raw_command = parts[0].split("@", maxsplit=1)[0].lower()
    argument = parts[1].strip() if len(parts) > 1 else ""
    return raw_command, argument


async def call_telegram_api(method: str, payload: dict):
    if http_client is None or not TELEGRAM_BOT_TOKEN:
        raise RuntimeError("Telegram client is not initialized")

    timeout_seconds = 45 if method == "getUpdates" else 10
    response = await http_client.post(
        f"https://api.telegram.org/bot{TELEGRAM_BOT_TOKEN}/{method}",
        json=payload,
        timeout=timeout_seconds,
    )
    try:
        data = response.json()
    except ValueError:
        data = {}

    if not response.is_success or not data.get("ok"):
        description = data.get("description") or f"HTTP {response.status_code}"
        raise RuntimeError(f"Telegram API error: {description}")

    return data.get("result")


async def send_telegram_message(chat_id: int, text: str, reply_markup: dict | None = None) -> None:
    payload = {"chat_id": chat_id, "text": text}
    if reply_markup is not None:
        payload["reply_markup"] = reply_markup
    await call_telegram_api("sendMessage", payload)


def web_login_keyboard(login_url: str) -> dict:
    return {"inline_keyboard": [[{"text": "Открыть сайт", "url": login_url}]]}


async def start_registration(chat_id: int) -> None:
    chats_awaiting_display_name.add(chat_id)
    await send_telegram_message(
        chat_id,
        "Введите имя для аккаунта (от 2 до 80 символов). Для отмены отправьте /cancel.",
        REMOVE_KEYBOARD,
    )


async def call_santa_api(path: str, payload: dict) -> dict:
    if http_client is None:
        raise RuntimeError("HTTP client is not initialized")

    response = await http_client.post(
        f"{SANTA_API_BASE_URL}{path}",
        json=payload,
        headers={"X-Internal-Secret": INTERNAL_SECRET},
    )
    try:
        body = response.json()
    except ValueError:
        body = {}

    if not response.is_success:
        detail = body.get("detail") or body.get("title") or f"HTTP {response.status_code}"
        raise RuntimeError(detail)

    return body


async def handle_link_command(chat_id: int, code: str) -> None:
    chats_awaiting_display_name.discard(chat_id)
    try:
        await call_santa_api("/api/telegram/link", {"telegramChatId": chat_id, "code": code})
        await send_telegram_message(
            chat_id,
            "Telegram успешно привязан к вашему аккаунту Тайного Санты! Теперь уведомления будут приходить сюда.",
            START_KEYBOARD,
        )
    except RuntimeError as error:
        await send_telegram_message(chat_id, f"Не удалось привязать аккаунт: {error}")


async def handle_login_command(chat_id: int) -> None:
    chats_awaiting_display_name.discard(chat_id)
    try:
        auth_result = await call_santa_api("/api/telegram/login", {"telegramChatId": chat_id})
        login_url = build_web_login_link(auth_result.get("webLoginCode"))
        if not login_url:
            await send_telegram_message(
                chat_id,
                "Аккаунт найден, но ссылка на сайт не настроена. Администратору нужно задать "
                "SANTA_WEB_BASE_URL адресом, доступным с вашего устройства.",
                START_KEYBOARD,
            )
            return

        await send_telegram_message(
            chat_id,
            "Аккаунт найден. Нажмите кнопку ниже, чтобы войти на сайт. Ссылка действует 5 минут.",
            web_login_keyboard(login_url),
        )
    except RuntimeError as error:
        await send_telegram_message(
            chat_id,
            f"Вход не выполнен: {error}\nОтправьте /register, чтобы создать новый аккаунт.",
        )


async def handle_display_name_submission(chat_id: int, display_name: str) -> None:
    if len(display_name) < 2 or len(display_name) > 80:
        chats_awaiting_display_name.add(chat_id)
        await send_telegram_message(chat_id, "Укажите имя длиной от 2 до 80 символов (или /cancel для отмены).")
        return

    try:
        auth_result = await call_santa_api(
            "/api/telegram/register",
            {"telegramChatId": chat_id, "displayName": display_name},
        )
        login_url = build_web_login_link(auth_result.get("webLoginCode"))
        if not login_url:
            await send_telegram_message(
                chat_id,
                f"Аккаунт «{display_name}» создан, но ссылка на сайт не настроена. "
                "Администратору нужно задать SANTA_WEB_BASE_URL адресом, доступным с вашего устройства.",
                START_KEYBOARD,
            )
            return

        await send_telegram_message(
            chat_id,
            f"Аккаунт «{display_name}» создан. Нажмите кнопку ниже, чтобы войти на сайт. "
            "Ссылка действует 5 минут.",
            web_login_keyboard(login_url),
        )
    except RuntimeError as error:
        await send_telegram_message(chat_id, f"Не удалось создать аккаунт: {error}")


async def handle_telegram_update(update: dict) -> None:
    message = update.get("message")
    if not message:
        return

    chat_id = message["chat"]["id"]
    text = (message.get("text") or "").strip()
    if not text:
        return

    command, argument = parse_command(text)

    if text == "Войти на сайт":
        await handle_login_command(chat_id)
        return

    if text == "Создать аккаунт":
        await start_registration(chat_id)
        return

    if command == "/start":
        if argument:
            await handle_link_command(chat_id, argument)
            return

        chats_awaiting_display_name.discard(chat_id)
        await send_telegram_message(
            chat_id,
            "Добро пожаловать в Тайного Санту! Выберите, что хотите сделать:",
            START_KEYBOARD,
        )
        return

    if command == "/register":
        await start_registration(chat_id)
        return

    if command == "/login":
        await handle_login_command(chat_id)
        return

    if command == "/cancel":
        chats_awaiting_display_name.discard(chat_id)
        await send_telegram_message(chat_id, "Действие отменено.", START_KEYBOARD)
        return

    if command == "/help":
        await send_telegram_message(
            chat_id,
            "Доступные команды:\n"
            "/start — регистрация или привязка по коду из профиля\n"
            "/login — получить ссылку для входа в веб-приложение\n"
            "/cancel — отменить ввод имени",
            START_KEYBOARD,
        )
        return

    if command:
        await send_telegram_message(chat_id, "Неизвестная команда. Отправьте /help для списка команд.")
        return

    if chat_id in chats_awaiting_display_name:
        chats_awaiting_display_name.discard(chat_id)
        await handle_display_name_submission(chat_id, text)


async def poll_telegram_updates() -> None:
    offset = 0
    while True:
        try:
            updates = await call_telegram_api(
                "getUpdates",
                {"offset": offset, "timeout": 30, "allowed_updates": ["message"]},
            )
            for update in updates or []:
                offset = max(offset, update["update_id"] + 1)
                await handle_telegram_update(update)
        except asyncio.CancelledError:
            raise
        except Exception as error:
            logger.warning("Telegram polling error: %s", error)
            await asyncio.sleep(3)


@asynccontextmanager
async def lifespan(_: FastAPI):
    global http_client, polling_task
    http_client = httpx.AsyncClient(timeout=10)

    if is_bot_polling_configured():
        try:
            await call_telegram_api("setMyCommands", {"commands": BOT_COMMANDS})
        except Exception as error:
            logger.warning("Could not register Telegram commands: %s", error)

        polling_task = asyncio.create_task(poll_telegram_updates())
        logger.info("Telegram polling started")
    else:
        logger.warning(
            "TELEGRAM_BOT_TOKEN or NOTIFICATIONS_SECRET is not set; Telegram polling is disabled."
        )

    try:
        yield
    finally:
        if polling_task is not None:
            polling_task.cancel()
            try:
                await polling_task
            except asyncio.CancelledError:
                pass
        await http_client.aclose()


app = FastAPI(title="Santa Telegram Bot", lifespan=lifespan)


@app.get("/health")
async def health():
    return {
        "status": "ok",
        "telegramConfigured": bool(TELEGRAM_BOT_TOKEN),
        "secretConfigured": bool(INTERNAL_SECRET),
        "webBaseConfigured": bool(build_web_login_link(None)),
    }


@app.post("/notify")
async def notify(payload: dict, x_internal_secret: str | None = Header(default=None)):
    if not INTERNAL_SECRET or not hmac.compare_digest(x_internal_secret or "", INTERNAL_SECRET):
        raise HTTPException(status_code=401, detail="Invalid internal secret")

    if not TELEGRAM_BOT_TOKEN:
        return {"accepted": False, "chatCount": 0}

    event_name = payload.get("Event") or payload.get("event") or ""
    chat_ids = payload.get("TelegramChatIds") or payload.get("telegramChatIds") or []
    message_text = EVENT_MESSAGES.get(event_name, "🔔 Новое уведомление в Тайном Санте.")

    delivered_count = 0
    for raw_chat_id in chat_ids:
        try:
            chat_id = int(raw_chat_id)
        except (TypeError, ValueError):
            continue

        try:
            await send_telegram_message(chat_id, message_text)
            delivered_count += 1
        except Exception as error:
            logger.warning("Telegram delivery failed for chat %s: %s", chat_id, error)

    return {"accepted": True, "chatCount": delivered_count}


if __name__ == "__main__":
    import uvicorn

    uvicorn.run(app, host="0.0.0.0", port=BOT_PORT)
