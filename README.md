**English** · [Русский](README.ru.md)

![EXPC WriteWatch — animated disk write activity](docs/assets/writewatch.gif)

# EXPC WriteWatch

A portable Windows utility for tracking disk writes over time. Start a recording, let the PC run through a normal work session, then review the history to see when write activity increased.

**Windows x64** · **Portable EXE** · **0.1 Beta**

![Illustrative chart showing a burst of writes between two quiet periods](docs/assets/writes-en.png)

## Try it on a PC

1. Once a build is published, download `EXPC-WriteWatch.exe` from [Releases](https://github.com/AlexHDman/EXPC-WriteWatch/releases). The portable build includes the .NET runtime.
2. Start collection and wait about a minute for the first sample.
3. Record a few minutes of idle activity. Then run the workload you want to check, such as a backup or a file sync.
4. Compare the two periods in the history. Stop collection when you finish the test.

## Reading the history

A short burst during a backup is easy to explain. Sustained writes after the backup ends deserve a closer look. Use the time of the spike to narrow down which scheduled jobs or applications to investigate.

Write volume alone cannot identify the responsible process or tell you how much life an SSD has left. The chart above uses illustrative data.

## Feedback

[Open an issue](https://github.com/AlexHDman/EXPC-WriteWatch/issues) with your Windows build, the app version and steps to reproduce the problem. Remove computer names, usernames and private paths from screenshots or logs before sharing.
