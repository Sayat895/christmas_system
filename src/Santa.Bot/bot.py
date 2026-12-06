import asyncio
import hmac
import logging
import os
from contextlib import asynccontextmanager
from urllib.parse import urlencode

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

chats_awaiting_display_name: set[int] = set()
http_client: httpx.AsyncClient | None = None
polling_task: asyncio.Task | None = None


def is_bot_polling_configured() -> bool:
    return bool(TELEGRAM_BOT_TOKEN and INTERNAL_SECRET)


def build_web_login_link(web_login_code: str | None) -> str:
    if not WEB_BASE_URL:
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


async def send_telegram_message(chat_id: int, text: str) -> None:
    await call_telegram_api("sendMessage", {"chat_id": chat_id, "text": text})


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
        )
    except RuntimeError as error:
        await send_telegram_message(chat_id, f"Не удалось привязать аккаунт: {error}")


async def handle_login_command(chat_id: int) -> None:
    chats_awaiting_display_name.discard(chat_id)
    try:
        auth_result = await call_santa_api("/api/telegram/login", {"telegramChatId": chat_id})
        login_url = build_web_login_link(auth_result.get("webLoginCode"))
        reply = "Ваш аккаунт найден."
        if login_url:
            reply += f"\nОдноразовая ссылка для входа в веб-приложение (действует 5 минут):\n{login_url}"
        await send_telegram_message(chat_id, reply)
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
        reply = f"Аккаунт «{display_name}» готов и привязан к Telegram!"
        if login_url:
            reply += f"\nОткройте приложение по одноразовой ссылке (действует 5 минут):\n{login_url}"
        await send_telegram_message(chat_id, reply)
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

    if command in ("/start", "/register"):
        if command == "/start" and argument:
            await handle_link_command(chat_id, argument)
            return

        chats_awaiting_display_name.add(chat_id)
        await send_telegram_message(
            chat_id,
            "Добро пожаловать в Тайного Санту! Введите ваше имя (от 2 до 80 символов) для регистрации или отправьте /login, если аккаунт уже создан:",
        )
        return

    if command == "/login":
        await handle_login_command(chat_id)
        return

    if command == "/cancel":
        chats_awaiting_display_name.discard(chat_id)
        await send_telegram_message(chat_id, "Действие отменено.")
        return

    if command == "/help":
        await send_telegram_message(
            chat_id,
            "Доступные команды:\n"
            "/start — регистрация или привязка по коду из профиля\n"
            "/login — получить ссылку для входа в веб-приложение\n"
            "/cancel — отменить ввод имени",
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
