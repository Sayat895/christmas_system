import sys
import unittest
from pathlib import Path
from unittest.mock import AsyncMock, patch

BOT_DIRECTORY = Path(__file__).resolve().parents[1] / "src" / "Santa.Bot"
sys.path.insert(0, str(BOT_DIRECTORY))

import bot


class TelegramBotTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        bot.chats_awaiting_display_name.clear()

    async def test_start_shows_login_and_registration_buttons(self):
        with patch.object(bot, "send_telegram_message", new_callable=AsyncMock) as send_message:
            await bot.handle_telegram_update({"message": {"chat": {"id": 42}, "text": "/start"}})

        send_message.assert_awaited_once_with(
            42,
            "Добро пожаловать в Тайного Санту! Выберите, что хотите сделать:",
            bot.START_KEYBOARD,
        )

    async def test_login_button_returns_clickable_one_time_web_link(self):
        with (
            patch.object(bot, "WEB_BASE_URL", "http://172.30.10.58:5019"),
            patch.object(bot, "call_santa_api", new_callable=AsyncMock) as call_api,
            patch.object(bot, "send_telegram_message", new_callable=AsyncMock) as send_message,
        ):
            call_api.return_value = {"webLoginCode": "W_TEST123"}
            await bot.handle_telegram_update(
                {"message": {"chat": {"id": 42}, "text": "Войти на сайт"}}
            )

        call_api.assert_awaited_once_with(
            "/api/telegram/login",
            {"telegramChatId": 42},
        )
        send_message.assert_awaited_once_with(
            42,
            "Аккаунт найден. Нажмите кнопку ниже, чтобы войти на сайт. Ссылка действует 5 минут.",
            bot.web_login_keyboard("http://172.30.10.58:5019/?tg_login=W_TEST123"),
        )

    def test_login_link_rejects_loopback_for_mobile_users(self):
        with patch.object(bot, "WEB_BASE_URL", "http://localhost:5019"):
            self.assertEqual("", bot.build_web_login_link("W_TEST123"))

    def test_login_link_accepts_lan_and_public_origins(self):
        with patch.object(bot, "WEB_BASE_URL", "http://172.30.10.58:5019"):
            self.assertEqual(
                "http://172.30.10.58:5019/?tg_login=W_TEST123",
                bot.build_web_login_link("W_TEST123"),
            )
        with patch.object(bot, "WEB_BASE_URL", "https://santa.example.com"):
            self.assertEqual(
                "https://santa.example.com/?tg_login=W_TEST123",
                bot.build_web_login_link("W_TEST123"),
            )