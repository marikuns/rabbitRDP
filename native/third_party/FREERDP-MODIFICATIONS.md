# FreeRDP modifications

Проверка выполнена 2026-12-05 для FreeRDP 3.34.1.

- Upstream: <https://github.com/FreeRDP/FreeRDP>
- Коммит: `fe1886e0d4a32b2570d7546c27cf47fb2b58973a`
- Локальная копия: `native/third_party/freerdp` (в git не хранится)
- Сравнение: архив GitHub `FreeRDP-<commit>.tar.gz` против локальной копии

## Результат

| Показатель | Значение |
| --- | --- |
| Файлов в апстриме | 3205 |
| Файлов в локальной копии | 3205 |
| Добавлено файлов | 0 |
| Удалено файлов | 0 |
| Изменено по содержимому | 0 |
| Отличаются только переводом строк | 2970 |

Побайтовое сравнение дало 2970 различающихся файлов. Повторное сравнение с
игнорированием `CR` в конце строк (`git diff --ignore-cr-at-eol`) — пустое:
содержимое совпадает, отличается только CRLF в локальной копии против LF в
архиве апстрима.

**Локальных патчей FreeRDP нет.** `native/srdp_shim.c` — отдельное
произведение RabbitRDP, которое линкуется с FreeRDP, а не изменяет его файлы.

## Что это значит по Apache License 2.0

Apache-2.0 §4(b) требует заметно помечать изменённые файлы. Так как изменённых
по содержимому файлов нет, отдельные change-notices не требуются. Лицензия
FreeRDP и attribution сохраняются в поставке: `LICENSES/FreeRDP-LICENSE.txt` и
`LICENSES/THIRD-PARTY-NOTICES.txt`.

Перевод строк — форматная разница, а не изменение реализации. При получении
исходников из архива GitHub (как описано в `README.md`) локальная копия будет
с LF, то есть побайтово совпадёт с апстримом.

## Как воспроизвести проверку

```powershell
$sha = 'fe1886e0d4a32b2570d7546c27cf47fb2b58973a'
$up = Join-Path $env:TEMP "FreeRDP-$sha"
New-Item -ItemType Directory -Force $up | Out-Null
Invoke-WebRequest "https://github.com/FreeRDP/FreeRDP/archive/$sha.tar.gz" -OutFile "$up.tar.gz" -UseBasicParsing
tar -xzf "$up.tar.gz" --strip-components=1 -C $up

git -c core.autocrlf=false diff --no-index --ignore-cr-at-eol --quiet -- $up native\third_party\freerdp
Write-Output "exit code: $LASTEXITCODE"   # 0 = отличий по содержимому нет
```

## Attribution / NOTICE

В дереве FreeRDP есть отдельный
`winpr/libwinpr/sysinfo/cpufeatures/NOTICE` — код Android Open Source Project
под Apache-2.0. Apache-2.0 §4(d) требует включать содержимое такого NOTICE в
поставку. Сейчас `tools/build-release.ps1` копирует `FreeRDP-LICENSE.txt`, но не
этот файл; при следующей правке релизной упаковки его стоит добавить в
`LICENSES/FreeRDP-NOTICE.txt` или в `THIRD-PARTY-NOTICES.txt`.

## Если появятся патчи

1. Положите патч в `native/patches/freerdp/` и применяйте его при получении
   исходников.
2. Добавьте файл и суть изменения в таблицу выше.
3. В изменённом файле FreeRDP добавьте заметное уведомление об изменении —
   этого требует Apache-2.0 §4(b).
