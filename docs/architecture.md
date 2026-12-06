# Архитектура и запуск

## Структура

Приложение собрано в одном проекте [Fluorite-Eye.csproj](../Fluorite-Eye/Fluorite-Eye.csproj); решение — [Fluorite-Eye.slnx](../Fluorite-Eye.slnx). Целевая платформа — `net11.0`, включена проверка nullable-ссылок, тип результата — `WinExe`.

В проекте используются Avalonia 12.2.1, AvaloniaEdit 12.0.0 и CommunityToolkit.Mvvm 8.4.2. Fluent2 задаёт базовую тему, Inter — шрифт приложения. DiagnosticsSupport подключает инструменты разработки для Debug.

| Каталог | Ответственность |
| --- | --- |
| `Models` | Документ редактора, узлы проекта и данные интерпретатора/проблем |
| `ViewModels` | Наблюдаемое состояние рабочего пространства и команды |
| `Views` | Разметка окон, взаимодействие с пользователем и расширения редактора |
| `Services` | Языковые правила, синтаксическая проверка, процессы и JSON-хранилища |
| `Themes` | Общие ресурсы оформления |

Используется MVVM с обработчиками в представлениях: `MainViewModel` хранит состояние, а `MainWindow` координирует диалоги, вкладки и действия с редактором. Файловые и языковые операции вынесены в модели и сервисы. Отдельный контейнер внедрения зависимостей при запуске не создаётся.

## Инициализация

[Program](../Fluorite-Eye/Program.cs) запускает classic desktop lifetime. `BuildAvaloniaApp` включает определение платформы, Inter и журналирование в Trace; в Debug добавляет инструменты разработчика.

[App](../Fluorite-Eye/App.axaml.cs) загружает AXAML и создаёт `MainWindow` с `MainViewModel` в `DataContext`. [App.axaml](../Fluorite-Eye/App.axaml) подключает тему, стили редактора и `ViewLocator`.

[ViewModelBase](../Fluorite-Eye/ViewModels/ViewModelBase.cs) — общая база моделей представления. [ViewLocator](../Fluorite-Eye/ViewLocator.cs) реализует `IDataTemplate`: заменяет `ViewModel` на `View` в полном имени типа и создаёт представление через reflection. Если тип не найден, показывает текст `Not Found`. Главное окно создаётся явно в `App`; locator не управляет этим шагом. Reflection требует внимания при trimming.

## Сборка

Из корня репозитория при установленном SDK, поддерживающем `net11.0`:

```sh
dotnet restore Fluorite-Eye.slnx
dotnet build Fluorite-Eye.slnx
dotnet run --project Fluorite-Eye/Fluorite-Eye.csproj
```

MiniLang устанавливается отдельно и выбирается в интерфейсе. В решении нет отдельного тестового проекта. Команды здесь приведены как инструкция; изменение документации не требует запуска GUI или интерпретатора.

[К оглавлению](README.md)
