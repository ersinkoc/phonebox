# Windows active application FPS

The Windows agent reads the foreground process's displayed-frame intervals with Intel PresentMon, which uses Windows ETW and does not inject code into the game. The GPU load metric tile shows current FPS and 1% low on its first secondary line, followed by the existing GPU temperature and power on a second line. The 1% low is calculated from the slowest 1% of displayed frame intervals in a rolling 60-second window; it appears after at least 100 frames have been sampled. RTSS's per-process shared memory and MSI Afterburner's global `Framerate` source remain fallbacks; those fallback sources provide FPS only.

PresentMon is bundled with the Windows agent and started only for the foreground process. Windows permits this ETW capture for accounts in **Performance Log Users**; otherwise the reader fails quietly and falls back to RTSS, then Afterburner. For the RTSS/global fallbacks, RTSS must be running; the Afterburner fallback also needs **Framerate** enabled under Afterburner Settings → Monitoring.

PresentMon reports frames presented to Windows, which can differ slightly from a game's internal FPS counter. If the foreground process is not rendering, no FPS appears. macOS and Linux snapshots leave these Windows-only fields empty.

The Windows agent also reports the active CPU clock. Android displays it beneath the CPU name. FPS is shown in the GPU metric tile and as a cyan line over GPU utilization; the FPS scale starts at 100 and expands with higher readings. A chart that includes GPU utilization also includes the FPS line.
