import asyncio
import hmac
import os
from contextlib import asynccontextmanager

import httpx
from fastapi import FastAPI, Header, HTTPException

TELEGRAM_TOKEN = os.getenv("TELEGRAM_BOT_TOKEN", "")
API_BASE_URL = os.getenv("SANTA_API_BASE_URL", "http://api:8080").rstrip("/")
INTERNAL_SECRET = os.getenv("NOTIFICATIONS_SECRET", "")
BOT_PORT = int(os.getenv("BOT_PORT", "8000"))
WEB_BASE_URL = os.getenv("SANTA_WEB_BASE_URL", "").rstrip("/")

waiting_for_name: dict[int, bool] = {}
polling_task: asyncio.Task | None = None
http_client = httpx.AsyncClient(timeout=10)


def require_configuration():
    missing = []
    if not TELEGRAM_TOKEN:
        missing.append("TELEGRAM_BOT_TOKEN")
    if not INTERNAL_SECRET:
        missing.append("NOTIFICATIONS_SECRET")
    if missing:
        raise RuntimeError("Missing environment variables: " + ", ".join(missing))


async def telegram_request(method: str, payload: dict):
    if not TELEGRAM_TOKEN:
        raise RuntimeError("TELEGRAM_BOT_TOKEN is not configured")
    request_timeout = 45 if method == "getUpdates" else 10
    response = await http_client.post(
        f"https://api.telegram.org/bot{TELEGRAM_TOKEN}/{method}",
        json=payload,
        timeout=request_timeout,
    )
    try:
        data = response.json()
    except Exception:
        data = {}
    if not response.is_success:
        description = data.get("description") or f"HTTP {response.status_code}"
        raise RuntimeError(f"Telegram API {response.status_code}: {description}")
    if not data.get("ok"):
        raise RuntimeError(
            f"Telegram API error {data.get('error_code', '')}: "
            f"{data.get('description', 'unknown error')}"
        )
    return data.get("result")


async def send_message(chat_id: int, text: str):
    await telegram_request("sendMessage", {"chat_id": chat_id, "text": text})


async def api_request(path: str, payload: dict):
    response = await http_client.post(
        f"{API_BASE_URL}{path}",
        json=payload,
        headers={"X-Internal-Secret": INTERNAL_SECRET},
    )
    try:
        body = response.json()
    except Exception:
        body = {}
    if not response.is_success:
        detail = body.get("detail") or body.get("title")
        raise RuntimeError(detail or f"API returned HTTP {response.status_code}")
    return body


async def handle_update(update: dict):
    message = update.get("message") or update.get("edited_message")
    if not message:
        return
    chat_id = message["chat"]["id"]
    text = (message.get("text") or "").strip()

    command = text.split(maxsplit=1)[0].lower() if text else ""
    arguments = text.split(maxsplit=1)[1].strip() if len(text.split(maxsplit=1)) > 1 else ""

    if command in ("/start", "/register"):
        if command == "/register" or not arguments:
            waiting_for_name[chat_id] = True
            await send_message(chat_id, "Введите имя для регистрации в Тайном Санте:")
            return

        code = arguments
        try:
            await api_request(
                "/api/telegram/link",
                {"telegramChatId": chat_id, "code": code},
            )
            await send_message(chat_id, "Telegram успешно привязан к вашему аккаунту.")
        except RuntimeError as error:
            await send_message(chat_id, f"Не удалось привязать аккаунт: {error}")
        return

    if command == "/cancel":
        waiting_for_name.pop(chat_id, None)
        await send_message(chat_id, "Регистрация отменена.")
        return

    if command == "/login":
        try:
            await api_request("/api/telegram/login", {"telegramChatId": chat_id})
            await send_message(
                chat_id,
                "Аккаунт найден в Тайном Санте."
                + (f"\nОткрыть приложение: {WEB_BASE_URL}" if WEB_BASE_URL else ""),
            )
        except RuntimeError as error:
            await send_message(chat_id, f"Вход не выполнен: {error}")
        return

    if waiting_for_name.pop(chat_id, None):
        if len(text) < 2 or len(text) > 80:
            await send_message(chat_id, "Имя должно содержать от 2 до 80 символов.")
            return
        try:
            await api_request(
                "/api/telegram/register",
                {"telegramChatId": chat_id, "displayName": text},
            )
            await send_message(
                chat_id,
                "Аккаунт создан и привязан к Telegram."
                + (f"\nОткрыть приложение: {WEB_BASE_URL}" if WEB_BASE_URL else ""),
            )
        except RuntimeError as error:
            await send_message(chat_id, f"Не удалось создать аккаунт: {error}")


async def poll_telegram():
    require_configuration()
    offset = 0
    while True:
        try:
            updates = await telegram_request(
                "getUpdates",
                {"offset": offset, "timeout": 30, "allowed_updates": ["message"]},
            )
            for update in updates:
                offset = max(offset, update["update_id"] + 1)
                await handle_update(update)
        except asyncio.CancelledError:
            raise
        except Exception as error:
            print(
                f"Telegram polling error: {type(error).__name__}: {error}",
                flush=True,
            )
            await asyncio.sleep(3)


@asynccontextmanager
async def lifespan(app: FastAPI):
    global polling_task
    try:
        require_configuration()
        polling_task = asyncio.create_task(poll_telegram())
    except RuntimeError as error:
        print(error, flush=True)
    yield
    if polling_task:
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
        "telegramConfigured": bool(TELEGRAM_TOKEN),
        "apiConfigured": bool(API_BASE_URL),
    }


@app.post("/notify")
async def notify(payload: dict, x_internal_secret: str | None = Header(default=None)):
    if not INTERNAL_SECRET or not hmac.compare_digest(x_internal_secret or "", INTERNAL_SECRET):
        raise HTTPException(status_code=401, detail="Invalid internal secret")

    event = payload.get("Event") or payload.get("event")
    chat_ids = payload.get("TelegramChatIds") or payload.get("telegramChatIds") or []
    accepted = 0
    for chat_id in chat_ids:
        try:
            normalized_chat_id = int(chat_id)
        except (TypeError, ValueError):
            continue
        if event == "draw.completed":
            text = "Жеребьёвка проведена. В приложении можно узнать своего получателя."
        elif event == "chat.message":
            text = "Вам пришло новое анонимное сообщение в Тайном Санте."
        elif event == "exchange.reminder":
            text = "Скоро день вручения подарков! Проверьте статус своего подарка."
        else:
            text = "Новое уведомление в Тайном Санте."
        try:
            await send_message(normalized_chat_id, text)
            accepted += 1
        except Exception as error:
            print(f"Telegram delivery failed for chat {normalized_chat_id}: {error}", flush=True)
    return {"accepted": True, "chatCount": accepted}


if __name__ == "__main__":
    import uvicorn

    uvicorn.run(app, host="0.0.0.0", port=BOT_PORT)
