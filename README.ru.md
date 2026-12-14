[English](README.md) | **Русский**

<div align="center">

# RabbitRDP

**Каждый удалённый монитор — в отдельном окне.**

RDP-клиент для Windows и Linux: одна сессия, но не один «телевизор», а независимые окна
для каждого удалённого экрана. Таскайте их по любым мониторам, разворачивайте
по одному на весь экран и работайте так, будто это локальные дисплеи.

Один клиент над общим ядром и нативным движком: кросс-платформенный Avalonia
(`RabbitRDP`) для Windows, X11 и Wayland.

[![License](https://img.shields.io/badge/license-AGPL--3.0--or--later-46E36B)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-0078D6)](#быстрый-старт)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)](#быстрый-старт)
[![Release](https://img.shields.io/github/v/release/marikuns/rabbitRDP?color=46E36B&label=release)](https://github.com/marikuns/rabbitRDP/releases)

</div>

<img src="docs/screenshots/hero.png" alt="RabbitRDP: два удалённых монитора в двух независимых окнах">

> **English TL;DR** — RabbitRDP is a Windows/Linux RDP client with an embedded RDP engine
> that shows **each remote monitor in its own window**: one session, N windows, independent
> fullscreen, drag between local displays and correct input remapping. Monitors are
> declared by the client, so the server builds the virtual desktop layout you ask for.
> Free without a license key, AGPLv3-or-later, Pro/VIP are optional cosmetic donations.
> Built with .NET 8 (Avalonia) and a thin C native layer.

## Возможности

| | |
|---|---|
| 🖥 **Окно на каждый монитор** | Одна RDP-сессия, отдельное окно для каждого удалённого экрана. Свой заголовок с drag, ⛶ и ✕, ресайз за края, F11 — развернуть только это окно. |
| 🧩 **Раскладка мониторов** | По умолчанию зеркалит локальные мониторы; либо собирается мышью на канвасе — края магнитно прилипают, превью обновляется на лету. Dock/undock и «Применить» обновляют топологию без переподключения, если сервер это поддерживает. |
| ⚡ **GFX и H.264** | AVC444/AVC420/progressive, frame ack, 60 FPS. Профили качества `LAN` / `Интернет` / `Слабый канал` / `Свой`. |
| 🖱 **Настоящий ввод** | Мышь и клавиатура ремапятся в общие координаты десктопа: drag между окнами, Win, Alt+Tab, удалённые курсоры с hotspot и DPI. |
| 🔐 **Пароли под замком** | AES-256-GCM с мастер-паролем, который не хранится на диске. Ключи лицензий проверяются офлайн. |
| 🎁 **Free без ограничений** | Все мониторы, все профили и чистое изображение — без ключа, без сети. Pro/VIP — необязательные донаты. |
| 🔄 **Автопереподключение (Pro/VIP)** | При неожиданном обрыве клиент сам повторяет подключение 30 секунд по умолчанию, не пересоздавая локальные окна мониторов. Окно и переключатель — в глобальных настройках. |

## Скриншоты

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/connections.png" alt="Менеджер подключений"><br><sub><b>Менеджер подключений:</b> сохранённые машины, последняя помечена «активна»</sub></td>
    <td width="50%"><img src="docs/screenshots/settings-monitors.png" alt="Раскладка мониторов"><br><sub><b>Раскладка мониторов:</b> канвас с превью и числовыми полями</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/monitor-1.png" alt="Окно удалённого монитора 2560×1440"><br><sub><b>Монитор 2560×1440:</b> зелёная рамка-маркер, состояние в заголовке</sub></td>
    <td width="50%"><img src="docs/screenshots/monitor-2.png" alt="Окно удалённого монитора 1920×1080"><br><sub><b>Монитор 1920×1080:</b> второе окно, полностью независимое</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/settings-display.png" alt="Отображение"><br><sub><b>Отображение:</b> вписывание, рамка и ватермарк — на лету</sub></td>
    <td width="50%"><img src="docs/screenshots/settings-network.png" alt="Сеть и качество"><br><sub><b>Сеть и качество:</b> пресеты, GFX-режим, снижение трафика</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/machine-edit.png" alt="Настройки машины"><br><sub><b>Настройки машины:</b> адрес, креды, мастер-пароль</sub></td>
    <td width="50%"><img src="docs/screenshots/license.png" alt="Лицензия"><br><sub><b>Лицензия:</b> режим Free, ключ Pro/VIP, поддержка проекта</sub></td>
  </tr>
</table>

## Быстрый старт

**Windows**

1. Скачайте последний архив `RabbitRDP-<version>-win-x64.zip` из
   [Releases](https://github.com/marikuns/rabbitRDP/releases) и распакуйте в любую папку.
2. Запустите `RabbitRDP.exe` — откроется менеджер
   подключений. «Добавить машину…», адрес сервера и креды, «Подключиться».

**Linux**

1. Скачайте `RabbitRDP-<version>-linux-x64.tar.gz` или
   `RabbitRDP-<version>-x86_64.AppImage` из Releases.
2. Для архива запустите `./rabbitrdp` (лаунчер выставляет `LD_LIBRARY_PATH` для шима и
   его библиотек); AppImage достаточно сделать исполняемым и запустить.

Оба пакета self-contained: отдельно ставить .NET Runtime не нужно.

### Ограничения платформ

- **Windows** — полный набор возможностей, включая глобальный хук Win/Alt+Tab.
- **Linux/X11** — тот же набор; Win и Alt+Tab перехватываются только пока активно окно
  монитора.
- **Linux/Wayland** — базовый режим работает: сессия, рендер, ввод и окна мониторов.
  Wayland-клиент не может позиционировать окна абсолютно и перехватывать глобальные
  клавиши, поэтому позицию выбирает композитор, а Win/Alt+Tab остаются локальными.
  Используйте кнопку с клавиатурой на панели управления окна, чтобы отправить в сессию
  `Win`, `Alt+Tab`, `Ctrl+Esc` или `Ctrl+Alt+Del`. Звук идёт через PulseAudio, если он
  доступен.

### Ярлык приложения

Linux (пункт меню и значок на рабочем столе):

```bash
tools/install-shortcut.sh ~/rabbitrdp-run
# удалить: tools/install-shortcut.sh --remove
```

Windows (меню «Пуск» + рабочий стол):

```powershell
powershell -File tools\install-shortcut.ps1 -AppDir .\dist\RabbitRDP-0.25.0
# удалить: -Remove
```

Настройки лежат в `config.json` в каталоге данных пользователя:
`%APPDATA%\rabbitRDP\config.json` в Windows и `~/.config/rabbitRDP/config.json`
в Linux. Старый портативный `config.json` из папки программы переносится при первом
запуске; если конфига ещё нет, туда копируется `config.example.json`. Переносить
профили можно вместе с этим файлом.

### Автоматические обновления

Для ключей Pro и VIP в окне подключений появляется бейдж обновления. Клиент проверяет
последний стабильный релиз GitHub при запуске и раз в сутки; Free остаётся полностью
офлайн. Если доступна новая версия, бейдж показывает «Обновить». По нажатию клиент
скачивает подходящий пакет (Windows zip, Linux tar.gz или AppImage), сверяет SHA-256 с
GitHub и предлагает перезапуститься. Если перезапуск отложен, подготовленное обновление
устанавливается при следующем штатном выходе. `config.json` и хранилище лицензии не
затрагиваются. В глобальных настройках есть переключатель
«Автоматически проверять обновления (Pro/VIP)».

### Автопереподключение (Pro/VIP)

Если установленная RDP-сессия неожиданно разорвалась, клиенты Pro и VIP по умолчанию
повторяют подключение в течение 30 секунд, не пересоздавая локальные окна мониторов.
В оверлее видны номер попытки, обратный отсчёт и кнопка «Отменить». Терминальные
причины (logoff, перехват другим пользователем, idle timeout, отказ доступа, ошибка
сервера) и ошибка первого подключения не повторяются. В глобальных настройках Pro/VIP
могут выключить автопереподключение или изменить окно (5–300 секунд). В Free остаётся
ручная кнопка «Переподключить».

### Язык интерфейса

Клиент выбирает язык автоматически: русский для систем с русским языком интерфейса,
английский для всех остальных. Переключить его можно в «Глобальных настройках»; выбор
сохраняется в `config.json` в поле `language` (пустая строка — системный выбор, смена
применяется сразу, без перезапуска). Файлы локализации лежат в каталоге `locales` рядом с
exe в виде JSON; новый язык добавляется ещё одним файлом `<код>.json`. Если каталога
нет или в нём нет валидных файлов, приложение использует встроенный английский словарь.
Формат описан в [`RabbitRDP/locales/en.json`](RabbitRDP/locales/en.json).

## Как это работает

- Нативная часть (`native/`) — тонкая C-прокладка над встроенным RDP-движком (software GDI).
  Движок даёт протокол, декодирование и композитинг всего виртуального рабочего стола
  (объединение мониторов) в общий BGRA-фреймбуфер.
- `RabbitRDP.Core` хранит конфигурацию, профили качества, хранилище паролей и общий
  фреймбуфер. Avalonia-клиент (`RabbitRDP/`) создаёт по окну на удалённый
  монитор и рисует в каждом только «свой» кусок фреймбуфера. Ввод (мышь/клавиатура)
  ремапится обратно в общие координаты десктопа.
- Раскладку удалённых мониторов клиент объявляет сам (клиент → сервер). По умолчанию
  она зеркалит локальные мониторы, либо задаётся явно в `config.json`.
- Кадр выводится через `WriteableBitmap`: масштабирование делает GPU, а не GDI+
  на CPU каждый кадр.

## Управление

| Действие | Как |
|---|---|
| Панель управления | `Ctrl+F10` или наведение на верхнюю кромку окна |
| Fullscreen одного окна | `F11`, `Ctrl+F11` или ⛶ в заголовке |
| Fullscreen всех окон | Панель → ⛶ |
| Свернуть текущее окно | `Ctrl+F12` |
| Переключатель окон (Avalonia) | `Ctrl+F9` |
| Окно отладки (превью кадра) | `Ctrl+Shift+F12` |
| Снимок десктопа (в preview) | `F9` → `logs\frame-*.png` |
| `Ctrl+Alt+Del` в сессию | `Ctrl+Alt+End` |
| Win, Alt+Tab и системные сочетания | Уходят в сессию, пока активно окно монитора (Windows/X11) |
| Win, Alt+Tab на Wayland | Панель → кнопка с клавиатурой → выбрать сочетание |
| Закрыть локальное окно | `Alt+F4` или ✕ |
| Переподключиться | Панель → ↻ (мягкий reconnect, раскладка сохраняется) |
| «Поверх всех» | 📌 на панели, запоминается для каждого окна |

Горячие клавиши панели, fullscreen, сворачивания окна и окна отладки меняются в
«Глобальные настройки» → «Горячие клавиши»; они работают, пока активно окно монитора.

Удержание хоткея сворачивания больше не открывает панель: нажатие сразу сворачивает активное
окно. В Avalonia-клиенте `Ctrl+F9` (настраивается) открывает переключатель со всеми окнами
мониторов RabbitRDP по центру экрана под курсором. В каждой строке показывается живое превью
кадра монитора шириной до 300 px. Выбранное окно восстанавливается с прежним
fullscreen-состоянием. В этом клиенте хоткеи сворачивания и переключателя перехватываются
системно на Windows и X11; на Wayland они работают только при активном окне монитора.
Комбинации принимают любую поддерживаемую клавишу (F-клавиши, буквы, цифры, навигацию, NumPad
и OEM-клавиши), но всегда требуют хотя бы один модификатор: Ctrl, Alt, Shift или Win.

## Настройка

<details>
<summary><b>config.json: поля профиля</b></summary>

`config.json` — список машин со своими настройками и последняя выбранная. При запуске
автоматически подключается машина из `lastConnection` (или первая из списка), если
включён автоподключ; иначе открывается менеджер.

```json
{
  "lastConnection": "Мой сервер",
  "debugPreview": false,
  "connections": [
    {
      "name": "Мой сервер",
      "host": "192.168.1.10",
      "port": 3389,
      "username": "user",
      "password": "",
      "domain": "",
      "logLevel": "info",
      "monitorsMode": "auto",
      "fitMode": "contain",
      "audio": true,
      "microphone": false,
      "clipboard": true,
      "udp": false,
      "gfx": true,
      "frameAck": 2,
      "borderOverlay": false,
      "borderColor": "#FF3B30",
      "borderThickness": 3,
      "watermarkText": ""
    }
  ]
}
```

`autoConnectLast`, `debugPreview`, `language`, `controlBarButtons` и `hotkeys` — глобальные
настройки приложения, а не поля профиля; они меняются в «Глобальных настройках».
`language` — код языка интерфейса (`"en"`, `"ru"`); пустая строка означает системный
выбор: русский для русских систем, английский для остальных.
`controlBarButtons` — упорядоченный список кнопок панели:

```json
"controlBarButtons": [
  { "id": "connections", "visible": true },
  { "id": "settings", "visible": true },
  { "id": "fullscreen", "visible": true },
  { "id": "minimize", "visible": true },
  { "id": "alwaysOnTop", "visible": true },
  { "id": "panelAlwaysVisible", "visible": true },
  { "id": "fit", "visible": true },
  { "id": "sizeToWindow", "visible": true },
  { "id": "reconnect", "visible": true },
  { "id": "disconnect", "visible": true }
]
```

`minimize` и `disconnect` всегда видимы — для них настраивается только порядок;
отсутствующие известные `id` добавляются автоматически. `panelAlwaysVisible` включает
для отдельного монитора режим «панель всегда видима»: панель не скрывается автоматически.
Состояние хранится в `windowLayouts[].panelAlwaysVisible`.

`hotkeys` сопоставляет действие с комбинацией (буквы и цифры требуют Ctrl, Alt или Win):

```json
"hotkeys": {
  "toggleControlBar": "Ctrl+F10",
  "toggleFullscreen": "Ctrl+F11",
  "minimizeWindow": "Ctrl+F12",
  "toggleDebugPreview": "Ctrl+Shift+F12"
}
```

Старый «плоский» конфиг (поля на верхнем уровне) автоматически превращается в один
профиль с именем `user@host` — ничего не теряется.

- `monitorsMode: "auto"` — раскладка удалённого десктопа зеркалит локальные мониторы;
  `"custom"` — произвольная раскладка из `customMonitors` (окна режутся по этим прямоугольникам):

```json
"monitorsMode": "custom",
"customMonitors": [
  { "x": 0, "y": 0, "width": 1920, "height": 1080, "primary": true },
  { "x": 1920, "y": 0, "width": 2560, "height": 1440 }
]
```

- `fitMode` — `contain` (вписать с пропорциями, по умолчанию) или `stretch`.
- `audio` — звук с сервера (rdpsnd, бэкенд winmm/waveOut).
- `microphone` — передача микрофона на сервер (audin; серверы часто запрещают политикой).
- `clipboard` — буфер обмена.
- `udp` — RDP-UDP multitransport (experimental, на некоторых линиях даёт паузы).
- `frameAck` — пейсинг кадров GFX (`0` — отключить ожидание подтверждений).
- `gfx` — GFX-конвейер с H.264/AVC444.
- `borderOverlay` / `borderColor` / `borderThickness` / `watermarkText` — визуальный маркер
  «это RDP»: тонкая рамка поверх изображения и (опционально) текстовый бейдж в углу.
  Применяются на лету, без переподключения.

Смена `audio`/кредов и серверных параметров качества требует переподключения —
окно настроек делает его само по кнопке «Применить». Раскладка мониторов
применяется на лету, если сервер поддерживает display control ([MS-RDPEDISP]);
иначе «Применить» откатывается к полному переподключению.

</details>

<details>
<summary><b>Сборка из исходников</b></summary>

Нужны: .NET 8 SDK, MSVC Build Tools (C++), git, CMake + Ninja, StrawberryPerl (для OpenSSL).

Исходники RDP-движка, OpenSSL 3.5.4 и zlib не хранятся в git: их нужно
получить в `native/third_party` по инструкции из `native/third_party/README.md`.
Сборка пишет только в `native/out` — этот каталог в `.gitignore`.
FFmpeg — сторонний бинарный дистрибутив, его скачивает отдельный скрипт.

```powershell
# 0. исходники RDP-движка/OpenSSL/zlib -> native\third_party
#    один раз; команды — в native\third_party\README.md

# 0.1 FFmpeg shared (для H.264/AVC444) -> native\third_party\ffmpeg
#     закреплённая версия + проверка SHA-256; повторный запуск ничего не качает
powershell -File native\fetch-ffmpeg.ps1

# 1. zlib + OpenSSL (no-asm)  -> native\out\deps\
powershell -File native\deps.ps1

# 2. RDP-движок + ffmpeg  -> native\out\deps\freerdp\
powershell -File native\freerdp2.ps1

# 3. нативная прокладка       -> native\out\build\x64\Release\*.dll
powershell -File native\build.ps1

# 4. нативный runtime-пакет (локальный NuGet feed: artifacts/packages)
powershell -File tools\pack-native.ps1 -SkipNative

# 5. приложение
dotnet build RabbitRDP\RabbitRDP.csproj -c Release
# результат: RabbitRDP\bin\Release\net8.0\RabbitRDP.exe
```

Нативные библиотеки поставляются пакетом `RabbitRDP.Native` и копируются в
`runtimes\<rid>\native` в output, поэтому после `dotnet build` приложения
запускаются без ручного копирования DLL.

На Linux прокладка собирается CMake против системных пакетов FreeRDP 3:

```bash
sudo apt-get install -y cmake ninja-build pkg-config \
    freerdp3-dev libwinpr3-dev \
    libavcodec-dev libavutil-dev libswresample-dev libswscale-dev \
    libpulse-dev libasound2-dev libcups2-dev libpcsclite-dev libusb-1.0-0-dev
bash native/build.sh
tools/pack-native.sh --skip-native --version "$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
dotnet publish RabbitRDP/RabbitRDP.csproj \
    -c Release -r linux-x64 --self-contained true -o publish/linux
```

Сборка релиза:

```powershell
# Windows: оба клиента в одном self-contained zip
powershell -File tools\build-release.ps1
# или с явной версией:
powershell -File tools\build-release.ps1 -Version 0.2.0
```

```bash
# Linux: tar.gz с шимом и его несистемными библиотеками
tools/build-release-linux.sh
# дополнительно AppImage (при необходимости скачает appimagetool)
tools/build-release-linux.sh --appimage
```

Windows-скрипт собирает нативный shim и оба клиента, публикует self-contained
`win-x64`-сборку в `dist\RabbitRDP-<version>\` и упаковывает файлы **в корень**
`dist\RabbitRDP-<version>-win-x64.zip`. Linux-скрипт создаёт
`dist\RabbitRDP-<version>-linux-x64.tar.gz` (и при желании `.AppImage`). Версия
берётся из `Directory.Build.props` (`<Version>`); `-SkipNative` / `--skip-native`
используют уже собранный шим.

</details>

<details>
<summary><b>Логирование и типичные ошибки</b></summary>

Каждый запуск пишет лог в `logs\superrdp-ГГГГММДД-ЧЧММСС.log` рядом с exe: параметры
подключения, состояния (`connecting`/`connected`/`disconnected`/`error`), все сообщения
RDP-движок (TLS, NLA, ошибки авторизации), размер фреймбуфера и `desktop resize`,
действия окон.

Уровень задаётся в профиле: `trace`, `debug`, `info` (по умолчанию), `warn`, `error`.

Типичные записи при неудачном входе:

```
[10:07:43.951] [ERROR] [RDP] - [nla_recv_pdu]: ERRCONNECT_LOGON_FAILURE [0x00020014]
[10:07:43.951] [ERROR] RDP connect failed, error=0x00020014
```

`0x00020014` — неверный логин/пароль; `0x00020005` — хост не резолвится;
`0x0002000D` — таймаут TCP.

</details>

<details>
<summary><b>Диагностика: mstsc висит на «Подождите»</b></summary>

Если после сессии RabbitRDP штатный `mstsc` не подключается и бесконечно висит на
«Подождите» (в том числе при параллельном подключении), причина, как правило, на
стороне Windows-сервера. В журнале `Application` появляется Winlogon Event 6003:

> Ошибка обработки критического события уведомления из-за недоступности подписчика
> уведомлений winlogon `<TrustedInstaller>`.

Это значит, что служба Windows Modules Installer (`TrustedInstaller`) не отвечает
Winlogon, и вход/переподключение ждёт её. Настройки GFX, композиции и раскладки
RabbitRDP на это не влияют — диагностическая матрица это подтвердила.

Что сделать на сервере (администратор):

1. Запустить `tools/check-rdp-logon-hang.ps1` — скрипт покажет события Winlogon
   6000/6003/6005/6006, состояние `TrustedInstaller`, сессии `quser` и рекомендации.
   По умолчанию он только читает; `-RestartTrustedInstaller` пытается перезапустить службу.
2. Перезапустить службу:
   `Stop-Service TrustedInstaller -Force` → при необходимости
   `taskkill /IM TrustedInstaller.exe /F` → `Start-Service TrustedInstaller`.
3. Проверить ожидающие обновления Windows и перезагрузить сервер, если требуется.
4. При необходимости выполнить `DISM /Online /Cleanup-Image /RestoreHealth` и
   `sfc /scannow`.
5. Если не помогло — отключить WDDM для RDP (GPO «Use WDDM graphics display driver
   for Remote Desktop Connections = Disabled») и перезагрузить сервер.

После закрытия RabbitRDP сессия должна оставаться в состоянии `Disc` (`quser`):
тогда `mstsc` переподключается к ней, а не создаёт новую.

</details>

<details>
<summary><b>Ограничения</b></summary>

- Звук, креды и серверные параметры качества (цвет, GFX, эффекты) меняются только
  через переподключение (протокол); окно настроек делает это само.
  Раскладка мониторов, FPS и качество масштабирования применяются на лету.
- Живая топология требует поддержки display control на сервере
  ([MS-RDPEDISP], Windows 8+); иначе клиент автоматически переподключается.
- Один экземпляр сессии на процесс.
- Удалённый рабочий стол получит раскладку мониторов из конфига (сервер подстроит
  разрешение сессии под объявленные виртуальные мониторы).
- Громкость звука регулируется системным микшером (клиентский регулятор не экспонируется
  бэкендом rdpsnd).

</details>

## Лицензия и тарифы

RabbitRDP распространяется под **GNU AGPLv3-or-later** (`LICENSE`). Исходники
клиента, нативного слоя, библиотек лицензирования, сервера и тестов открыты;
брендинг и сайт — отдельная собственническая лицензия. Третьи стороны и source offer:
`THIRD_PARTY_LICENSES.md`, `SOURCE.md`.

Тарифы — добровольные донаты, а не DRM:

- **Free** — полный клиент без ключа, без сети и без ограничений: все мониторы,
  все профили качества и чистое изображение.
- **Pro** — подписанный ключ `RBRDP-…`: бейдж Pro, акцентная тема и рамка окон.
  Рекомендуемая цена 500 ₽ (200–1000 ₽), эквиваленты $6 / €5.
- **VIP** — подписанный ключ с бейджем VIP, ранними сборками и приоритетной
  поддержкой. Рекомендуемая цена 1500 ₽ (от 1000 ₽), эквиваленты $17 / €15.

Ключ Pro/VIP проверяется офлайн встроенным публичным ключом ECDSA P-256, не
привязан к компьютеру, не активируется и не продлевается. Free никогда не
обращается к серверу лицензий. Ключ хранится в `%LOCALAPPDATA%\RabbitRDP\license.bin`
через DPAPI текущего пользователя и не попадает в `config.json` или логи.

Пункт **«Лицензия…»** в меню трея показывает режим Free/Pro/VIP, принимает ключ и
содержит ссылки на покупку. Окно не открывается автоматически при старте.

Сервер лицензий — отдельный проект в `server/` (см. `server/README.md`): он только
выпускает подписанные ключи после оплаты или из админки. Активаций, мест, HWID,
trial и CRL нет.

## Для разработчиков

```
RabbitRDP/  клиент (RabbitRDP.exe): окна мониторов, настройки, трей
RabbitRDP.Core/      конфигурация, профили качества, хранилище паролей, общий фреймбуфер
RabbitRDP.Native/    упаковка нативного runtime в NuGet
native/           C-прокладка над RDP-движком + third_party (fetched, not in git)
Licensing/        RabbitRDP.Licensing и RabbitRDP.Licensing.Core
server/           сервер лицензий
tests/            тесты клиента, лицензирования и сервера
tools/            SmokeTest, скрипты сборки и диагностики
```

Проверка без UI:

```powershell
# консольный smoke-тест: подключиться и посмотреть состояния/кадры
dotnet build tools\SmokeTest\SmokeTest.csproj -c Release
tools\SmokeTest\bin\Release\net8.0\SmokeTest.exe <host> 3389 <user> <password> 20
```

Печатает `[state] 1/2/3` (connecting/connected/error), `[size] WxH` и `[frame] ...`.

## Благодарности

Проект использует встроенный RDP-движок, [OpenSSL](https://www.openssl.org/),
[zlib](https://zlib.net/) и [FFmpeg](https://ffmpeg.org/); лицензии и условия — в
`THIRD_PARTY_LICENSES.md`.
