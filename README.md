# Запись на вводный урок (LessonRecorder)

Программа для менеджеров онлайн-школы: записи на вводные уроки и перезвоны с напоминаниями. Работает на Windows и Mac без интернета, данные хранятся на компьютере менеджера.

## Скачать

Установщики лежат в разделе [Releases](https://github.com/Yoruichi4to/LessonRecorder/releases/latest):

| Компьютер | Файл |
|---|---|
| Windows | `LessonRecorder_Setup_3.0.1.exe` |
| Mac с чипом Apple (M1 и новее) | `LessonRecorder-3.0.1-mac-apple-silicon.zip` |
| Mac с процессором Intel | `LessonRecorder-3.0.1-mac-intel.zip` |

Windows может показать синее окно «Система Windows защитила компьютер», потому что у программы нет платной подписи: нажмите «Подробнее», затем «Выполнить в любом случае». Для Mac нужна macOS 12 или новее, инструкция лежит внутри архива.

## Есть идеи

Чего не хватает или что неудобно, пишите в [Issues](https://github.com/Yoruichi4to/LessonRecorder/issues) или в Telegram: [@give_pls](https://t.me/give_pls).

## Что умеет

- записи на урок: телефон, дата, время, комментарий, история с поиском
- перезвоны: просроченные, сегодняшние, закрытые, уведомление со звуком
- ссылка на карточку клиента в Bitrix
- перенос данных из прошлой программы LessonForm
- светлая и темная тема

## Как устроено

| Папка | Что внутри |
|---|---|
| корень | версия для Windows: C#, WPF |
| `Mac/` | версия для Mac: Avalonia, .NET |
| `Models/`, `Services/` | записи, хранение, перезвоны, телефоны |

## Сборка

- **Windows:** открыть `LessonRecorder.slnx` в Visual Studio, собрать Release. Установщик: `LessonRecorder.iss` в Inno Setup 6.
- **Mac:** `dotnet publish` для `Mac/LessonRecorder.Mac.csproj` (`osx-arm64` или `osx-x64`), затем `Mac/package_mac.py`.

Базы с клиентами и сборки в репозиторий не попадают, установщики лежат в Releases. Условия использования: `license.txt`.
