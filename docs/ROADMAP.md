# EXPC WriteWatch Roadmap

## Planned · Scheduled diagnostics through MCP

No release assigned. During recording, persist disk write samples independently of AI queries. Expose local history through a read-only MCP interface for scheduled analysis alongside WinDiag and IntelliBSOD 3.0.

- Query a time range for total bytes written, peak write rate, peak time, sustained load duration and top contributing processes where attribution is available.
- Allow the client to compare activity before a crash, thermal event or BSOD with the preceding baseline. Preserve timestamps and indicate recording gaps explicitly.
- The scheduled client resumes from the last successful check and reports each incident once. No AI client needs to remain open during recording.

Acceptance check — capture a short burst and a sustained write between two scheduled checks. Verify that the next report distinguishes them, marks missing samples and avoids inferring a crash cause from timing alone.
