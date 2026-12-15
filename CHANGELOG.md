# Changelog

## 0.1.0-beta

Initial public pre-release for Windows x64.

- Added a portable Russian-language WPF interface with monitoring and disk history views.
- Added optional background collection through Windows Task Scheduler, minute aggregates and local retention limits.
- Separated physical disk counters from successful logical file write requests. Excluded paging I/O and rejected attempts from application rankings.
- Added device history, SMART comparisons, imported benchmark results and Markdown export with path masking.
- Added local import of supported WinDiag archives, JSON, benchmark logs and WriteWatch reports.
- Added validation of an existing scheduler task before changes, plus synthetic import and scheduler checks.
