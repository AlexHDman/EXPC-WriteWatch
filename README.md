**English** · [Русский](README.ru.md)

![EXPC WriteWatch — animated disk write activity](docs/assets/writewatch.gif)

# EXPC WriteWatch

A portable Windows utility for tracking disk writes over time. Start a recording, let the PC run through a normal work session, then review the history to see when write activity increased.

[![Download EXPC-WriteWatch.exe](https://img.shields.io/badge/Download-EXPC--WriteWatch.exe-187F70?style=for-the-badge&logo=github&logoColor=white)](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch.exe)

[![Version 0.1.0-beta](https://img.shields.io/badge/version-0.1.0--beta-447CA5?style=flat-square)](https://github.com/AlexHDman/EXPC-WriteWatch/releases/tag/v0.1.0-beta)
![Windows x64](https://img.shields.io/badge/Windows-x64-2877B5?style=flat-square)
![.NET 10](https://img.shields.io/badge/.NET-10-6656AE?style=flat-square)
![Portable](https://img.shields.io/badge/Portable-EXE-258778?style=flat-square)
[![Downloads](https://img.shields.io/github/downloads/AlexHDman/EXPC-WriteWatch/total?style=flat-square&label=Downloads&color=447CA5)](https://github.com/AlexHDman/EXPC-WriteWatch/releases)

[ZIP](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch-v0.1.0-beta-win-x64.zip) · [Release notes and SHA-256](https://github.com/AlexHDman/EXPC-WriteWatch/releases/tag/v0.1.0-beta) · [Build from source](BUILD.md)

![Illustrative chart showing a burst of writes between two quiet periods](docs/assets/writes-en.png)

## Try it on a PC

1. Download [EXPC-WriteWatch.exe](https://github.com/AlexHDman/EXPC-WriteWatch/releases/download/v0.1.0-beta/EXPC-WriteWatch.exe) and run it from a writable folder. The .NET 10 runtime is included. The application interface is in Russian.
2. Select **Запустить** (Start) and approve the administrator prompt. Allow about a minute for the first sample.
3. Record a few minutes of idle activity. Then run the workload you want to check, such as a backup or a file sync.
4. Compare the two periods in the history. Stop collection when you finish the test.

### How background monitoring works

The viewer runs from a local drive or USB. Enabling collection copies the EXE to `%ProgramFiles%\EXPC-WriteWatch` and registers a Windows startup task running as SYSTEM. Recording continues after the window closes. **Остановить** (Stop) disables collection. **Удалить задачу** (Remove task) removes the scheduled task and leaves the local copy and data in place.

Open **02. История дисков** (Disk history) to compare SMART snapshots and previous test results from supported WinDiag reports. WriteWatch can save and reimport Markdown reports.

## Reading the history

Physical disk counters and application write requests are shown separately. Do not add them together. Windows may attribute a delayed write to System. SMART coverage depends on the controller and permissions.

A short burst during a backup is easy to explain. Sustained writes after the backup ends deserve a closer look. Use the time of the spike to narrow down which scheduled jobs or applications to investigate.

Write volume alone cannot identify the responsible process or tell you how much life an SSD has left. The chart above uses illustrative data.

## Feedback

[Open an issue](https://github.com/AlexHDman/EXPC-WriteWatch/issues) with your Windows build, the app version and steps to reproduce the problem. Remove computer names, usernames, drive serial numbers and private paths from screenshots or logs before sharing.
