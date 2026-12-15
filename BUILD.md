# Building EXPC WriteWatch

Use Windows x64 with the .NET 10 SDK and access to NuGet. The WPF application uses Microsoft TraceEvent, System.Management and TaskScheduler. Versions are specified in [WriteWatch.csproj](src/WriteWatch.csproj).

Run these commands from the repository root in PowerShell.

```powershell
dotnet restore tests/Checks.csproj -r win-x64 --source https://api.nuget.org/v3/index.json
dotnet build tests/Checks.csproj -c Release --no-restore -warnaserror
./tests/bin/Release/net10.0-windows/win-x64/Checks.exe
./tests/bin/Release/net10.0-windows/win-x64/Checks.exe --scheduler-checks
dotnet publish src/WriteWatch.csproj -c Release -r win-x64 --self-contained true --no-restore -o dist
Get-FileHash ./dist/EXPC-WriteWatch.exe -Algorithm SHA256
```

The tests generate sample data in a temporary directory. The scheduler checks use local Task Scheduler definitions in memory and do not register tasks. The published executable includes the .NET runtime and extracts native libraries at launch.

Only distribute the executable. Launching it creates local reports that may contain computer names, disk identifiers and process names. Keep those reports private. Background recording is optional and needs administrator approval.

## Сборка

Нужны Windows x64, .NET 10 SDK и доступ к NuGet. Выполни команды выше из корня репозитория в PowerShell. Результат сборки — `dist/EXPC-WriteWatch.exe`. Тесты используют синтетические данные. Проверка планировщика создаёт описания в памяти без регистрации задач.

Переноси только EXE. При запуске программа создаёт локальные отчёты с именем компьютера, идентификаторами дисков и именами процессов. Для фонового мониторинга нужны права администратора.
