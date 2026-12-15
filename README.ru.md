[English](README.md) · **Русский**

![EXPC WriteWatch — анимация записи на диск](docs/assets/writewatch.gif)

# EXPC WriteWatch

Портативная утилита для Windows, которая ведёт историю записи на диск. Запусти сбор на время обычной работы за компьютером, а затем посмотри, когда и насколько вырос объём записи.

[![Скачать EXPC-WriteWatch.exe](https://img.shields.io/badge/%D0%A1%D0%BA%D0%B0%D1%87%D0%B0%D1%82%D1%8C-EXPC--WriteWatch.exe-187F70?style=for-the-badge&logo=github&logoColor=white)](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch.exe)

[![Version 0.1.0-beta](https://img.shields.io/badge/version-0.1.0--beta-447CA5?style=flat-square)](https://github.com/AlexHDman/EXPC-WriteWatch/releases/tag/v0.1.0-beta)
![Windows x64](https://img.shields.io/badge/Windows-x64-2877B5?style=flat-square)
![.NET 10](https://img.shields.io/badge/.NET-10-6656AE?style=flat-square)
![Portable](https://img.shields.io/badge/Portable-EXE-258778?style=flat-square)
[![Downloads](https://img.shields.io/github/downloads/AlexHDman/EXPC-WriteWatch/total?style=flat-square&label=Downloads&color=447CA5)](https://github.com/AlexHDman/EXPC-WriteWatch/releases)

[ZIP](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch-v0.1.0-beta-win-x64.zip) · [Описание и SHA-256](https://github.com/AlexHDman/EXPC-WriteWatch/releases/tag/v0.1.0-beta) · [Инструкция по сборке](BUILD.md)

![Пример графика с кратковременным всплеском записи между двумя периодами простоя](docs/assets/writes-ru.png)

## Как провести замер

1. Скачай [EXPC-WriteWatch.exe](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch.exe) и запусти его из папки с правом записи. Среда .NET 10 уже включена.
2. Нажми **Запустить** и подтверди запрос прав администратора. Первая запись появится примерно через минуту.
3. Оставь компьютер в покое на несколько минут. Затем запусти задачу, которую хочешь проверить, например резервное копирование или синхронизацию файлов.
4. Сравни оба периода в истории. После проверки останови сбор.

### Как работает фоновый сбор

Окно запускается с диска или флешки. При включении сбора программа копирует EXE в `%ProgramFiles%\EXPC-WriteWatch` и создаёт задание от SYSTEM при загрузке Windows. Закрытие окна не останавливает запись. Кнопка **Остановить** отключает сбор, а **Удалить задачу** удаляет задание. Локальная копия и данные сохраняются.

На вкладке **02. История дисков** можно сравнить SMART и результаты прошлых тестов из поддерживаемых отчётов WinDiag. Отчёты WriteWatch сохраняются в Markdown и подходят для повторного импорта.

## Как читать историю

Физические счётчики диска и запросы приложений показаны отдельно. Их нельзя складывать. При отложенной записи Windows может показывать процесс System. Доступность SMART зависит от контроллера и прав.

Всплеск записи во время резервного копирования ожидаем. Если копирование давно завершилось, а запись остаётся высокой, проверь, какие программы и задания планировщика работали в это время.

По одному объёму записи нельзя определить конкретный процесс или остаточный ресурс SSD. На иллюстрации выше показаны условные данные.

## Обратная связь

[Создай обращение](https://github.com/AlexHDman/EXPC-WriteWatch/issues) и укажи сборку Windows, версию программы и шаги для воспроизведения ошибки. Перед отправкой скриншотов или журналов скрой имена компьютеров и пользователей, серийные номера дисков и личные пути к файлам.
