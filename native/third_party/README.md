# Third-party native sources

Исходники FreeRDP, OpenSSL и zlib **не хранятся в git**. Каталоги
`freerdp/`, `openssl/` и `zlib/` перечислены в `.gitignore`; их нужно получить
из апстрима по зафиксированным коммитам перед первой сборкой. Скрипты
`native/deps.ps1` и `native/freerdp2.ps1` работают с уже распакованными
исходниками в этих каталогах.

| Каталог | Версия | Коммит | Источник |
| --- | --- | --- | --- |
| `freerdp/` | 3.34.1 | `fe1886e0d4a32b2570d7546c27cf47fb2b58973a` | https://github.com/FreeRDP/FreeRDP |
| `openssl/` | openssl-3.5.4 | `c1eeb9406b6142148f267594197d853403d10208` | https://github.com/openssl/openssl |
| `zlib/` | 1.3.x (`a28e8d5`) | `a28e8d5acad59823917e4e556a87584a803ac15e` | https://github.com/madler/zlib |

## Получение исходников

Выполните из корня репозитория (нужен `tar`; в Windows 10/11 он уже есть):

```powershell
$tmp = Join-Path $env:TEMP 'rabbitrdp-third-party'
New-Item -ItemType Directory -Force $tmp | Out-Null

# FreeRDP 3.34.1
Invoke-WebRequest 'https://github.com/FreeRDP/FreeRDP/archive/fe1886e0d4a32b2570d7546c27cf47fb2b58973a.tar.gz' -OutFile "$tmp\freerdp.tar.gz" -UseBasicParsing
New-Item -ItemType Directory -Force native\third_party\freerdp | Out-Null
tar -xzf "$tmp\freerdp.tar.gz" --strip-components=1 -C native\third_party\freerdp

# OpenSSL 3.5.4
Invoke-WebRequest 'https://github.com/openssl/openssl/archive/c1eeb9406b6142148f267594197d853403d10208.tar.gz' -OutFile "$tmp\openssl.tar.gz" -UseBasicParsing
New-Item -ItemType Directory -Force native\third_party\openssl | Out-Null
tar -xzf "$tmp\openssl.tar.gz" --strip-components=1 -C native\third_party\openssl

# zlib
Invoke-WebRequest 'https://github.com/madler/zlib/archive/a28e8d5acad59823917e4e556a87584a803ac15e.tar.gz' -OutFile "$tmp\zlib.tar.gz" -UseBasicParsing
New-Item -ItemType Directory -Force native\third_party\zlib | Out-Null
tar -xzf "$tmp\zlib.tar.gz" --strip-components=1 -C native\third_party\zlib
```

Если нужна побайтовая воспроизводимость, вместо архивов GitHub можно сделать
`git archive` из клона на указанном коммите — содержимое будет тем же, но без
зависимости от формата сжатия GitHub.

## Изменения относительно апстрима

FreeRDP в этом каталоге — чистый экспорт коммита `fe1886e0…` без локальных
патчей. Перечень и методика проверки: `FREERDP-MODIFICATIONS.md`.

## FFmpeg

FFmpeg сюда не входит: это сторонний бинарный дистрибутив. Его скачивает
`native/fetch-ffmpeg.ps1` в `native/third_party/ffmpeg` (каталог в `.gitignore`).
Используется LGPL shared-сборка BtbN; GPL/nonfree-флаги и x264/x265 запрещены —
скрипт проверяет `LICENSE.txt` и вывод `ffmpeg -version`. В поставку попадают
только `avcodec`, `avutil` и `swresample` (их импортирует FreeRDP).

## Обновление версии

1. Получите новый коммит апстрима в соответствующий каталог (команды выше).
2. Обновите таблицу версий и коммитов в этом файле и в
   `FREERDP-MODIFICATIONS.md` (для FreeRDP).
3. Пересоберите `native/out` с нуля и проверьте приложение.

Не правьте файлы в этих каталогах вручную: они не отслеживаются git и будут
потеряны при следующем получении исходников. Если нужен патч — оформите его
отдельным `.patch` в `native/patches/` и опишите в перечне изменений.
