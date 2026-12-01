# SiteAccess

**Site availability widget for Windows 11** — виджет, который следит за доступностью ваших сайтов и TCP-портов и показывает состояние прямо на панели задач.

*A small WPF app that monitors website (HTTP/HTTPS) and TCP port availability: taskbar strip, tray icon, flyout panel and Windows notifications. The UI is in Russian.*

## Скриншоты

Полоса на панели задач:

![Полоса на панели задач](docs/strip.png)

Панель со статусом, временем ответа и историей проверок:

![Панель виджета](docs/panel.png)

Окно настроек:

![Настройки](docs/settings.png)

## Возможности

- проверка сайтов по HTTP/HTTPS и TCP-портов;
- проверка конкретного сервера по IP (имя сайта уходит в `Host`/SNI) — удобно, когда на одном IP несколько сайтов;
- полоса статуса, встроенная в панель задач, слева или рядом с треем;
- панель с временем ответа, кодом HTTP и историей проверок;
- уведомления Windows, звук и мигание значка при сбое, сообщение о восстановлении;
- несколько стилей значка в трее;
- автозапуск вместе с Windows (без прав администратора);
- светлая и тёмная тема по системным настройкам.

## Требования

- Windows 11 (на Windows 10 системные эффекты могут отличаться и не проверялись);
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) для сборки.

## Сборка и запуск

```
git clone https://github.com/anomal3/SiteAccess.git
cd SiteAccess
dotnet publish -c Release -o publish
publish\SiteWidget.exe
```

Ключ `--settings` сразу открывает окно настроек.

## Свой список сайтов

При первом запуске создаётся файл `%AppData%\SiteWidget\monitors.json` с демо-целями (`google.com` и `habr.ru`). Замените их на свои в окне настроек (значок шестерёнки или меню в трее) либо отредактируйте файл вручную — изменения подхватываются на лету. Ваш список хранится только на вашем компьютере.

```json
{
  "targets": [
    { "name": "Мой сайт", "url": "https://example.com" },
    { "name": "Мой сервер", "url": "https://example.com", "ip": "203.0.113.10" },
    { "name": "SSH", "type": "tcp", "ip": "203.0.113.10", "port": 22, "showInStrip": false }
  ]
}
```

| Поле цели | Значение |
|---|---|
| `name` | название |
| `type` | `http` или `tcp` (если не указан: есть `url` — `http`, иначе `tcp`) |
| `url` | адрес сайта |
| `ip` | для `http` — принудительный IP; для `tcp` — IP или имя хоста |
| `port` | порт для `tcp` |
| `ignoreTls` | не проверять сертификат |
| `enabled` | проверять цель |
| `showInStrip` | показывать в полосе (упавшая цель появляется там всегда) |
| `alert` | присылать уведомления |

Общие параметры: `intervalSeconds`, `timeoutSeconds`, `slowMs`, `maxParallel`, `stripRows`, `trayIcon`, `alerts`.

Сайт считается недоступным при ошибке соединения, таймауте или ответе HTTP 5xx. Перенаправления не выполняются: `301` тоже означает, что сайт отвечает.
