package net.oxog.phonebox.deskpanel

import java.io.Closeable

/**
 * Keeps one live connection to the agent's /api/stream (server-sent events) and hands every event to [deliver].
 * Reconnects after errors. On Wi-Fi it reconnects every minute (unless [rotateOnWifi] is false) so a freshly plugged-in
 * USB cable is preferred again. "open" / "close" pseudo-events tell the panel when to stop or resume its polling fallback.
 */
class AgentStream(
    private val link: AgentLink?,
    private val path: String = "/api/stream",
    /** How long a silent connection may stay open. The panel's stream sends every second; the bridge's only pings every 15 s. */
    private val readTimeoutMs: Int = AgentLink.STREAM_READ_TIMEOUT,
    /** Wait before asking again after a failure: it starts at [retryMinMs], doubles up to [retryMaxMs], and starts over after a
     *  connection that opened. The defaults give a fixed 2 s; the panel's stream backs off to 30 s (#1035). */
    private val retryMinMs: Long = 2000,
    private val retryMaxMs: Long = 2000,
    /** The first failures in a row that wait only a second, before those waits: a restarted agent is back in seconds (#2441). */
    private val quickRetries: Int = 0,
    /** Wait after the agent answers 403 (the computer's bridge switch is off). */
    private val refusedRetryMs: Long = 2000,
    /** Called for every failed attempt with the HTTP status the agent answered, or null when it could not be reached. */
    private val onFailure: ((Int?) -> Unit)? = null,
    /** Drop a Wi-Fi stream after [wifiRotateMs] so a USB cable plugged in meanwhile is used. The panel's stream does (its
     *  data comes every second, a reconnect costs nothing); the bridge's does not: each reconnect is a TLS handshake, and
     *  what is copied in the gap would be lost. */
    private val rotateOnWifi: Boolean = true,
    private val wifiRotateMs: Long = WIFI_ROTATE_MS,
    /** Dynamic check for whether a Wi-Fi stream should rotate to look for USB (defaults to true). */
    private val shouldRotateWifi: () -> Boolean = { true },
    /** Where the last SSE `id:` this stream delivered is kept, for a `Last-Event-ID` header on the next connection (the
     *  agent then replays what came in between). Null for the panel's stream: no ids are kept and no header is sent. One
     *  [EventIds] can outlive the stream, so a replacement stream in the same process resumes where this one ended. */
    private val eventIds: EventIds? = null,
    /** Overridable stream opener and monotonic clock/cooldown for JVM unit tests. */
    private val openStream: (String, Int, (String) -> String?) -> AgentLink.Stream? = { p, t, r -> requireNotNull(link).stream(p, t, r) },
    private val minReconnectGapNs: Long = MIN_RECONNECT_GAP_NS,
    private val clockNs: () -> Long = { System.nanoTime() },
    private val deliver: (event: String, data: String) -> Unit,
) {

    /**
     * The last event id received from each computer; written only for an event delivered while its stream was current. An id
     * numbers the events of one computer's agent, so it is only ever sent back to that computer: a USB cable can lead to one
     * Mac while Wi-Fi is paired with another, and the other would replay what it copied meanwhile.
     */
    class EventIds {
        private val ids = java.util.concurrent.ConcurrentHashMap<String, String>()
        fun get(computer: String): String? = ids[computer]
        fun set(computer: String, id: String) { ids[computer] = id }
        fun clear() = ids.clear()
    }

    private val gate = Any()
    @Volatile private var running = false
    @Volatile private var forceReconnect = false
    private var reconnectSeq = 0L
    private var lastReconnectNs = 0L
    private var pendingDeferred = false
    private var deferredScheduled = false
    /** The route of the currently attached live SSE stream, or null when disconnected or stopped. */
    @Volatile var activeRoute: AgentLink.Route? = null
        private set
    // each start() / stop() advances generation; a thread from an earlier one (still connecting or closing)
    // sees the change and ends without touching replacement state or firing post-stop callbacks
    @Volatile private var generation = 0
    @Volatile private var current: Closeable? = null
    private var thread: Thread? = null

    fun start() {
        val worker: Thread
        synchronized(gate) {
            if (running) return
            running = true
            val gen = ++generation
            worker = Thread({ loop(gen) }, "agent-stream").apply { isDaemon = true }
            thread = worker
        }
        worker.start()
    }

    fun stop() {
        val active: Closeable?
        val worker: Thread?
        synchronized(gate) {
            running = false
            ++generation
            forceReconnect = false
            pendingDeferred = false
            deferredScheduled = false
            activeRoute = null
            active = current
            current = null
            worker = thread
            thread = null
        }
        try { active?.close() } catch (_: Exception) {}
        worker?.interrupt()
    }

    /**
     * Closes the active connection and wakes the loop to reconnect immediately on the best route (USB preferred).
     * Requests arriving within [minReconnectGapNs] are coalesced and deferred until the gap expires so a loose
     * cable cannot spin a reconnect loop while the latest handoff (e.g. an unplug) is still honored promptly.
     */
    fun reconnectNow() = requestReconnect(null)

    private fun requestReconnect(timerGeneration: Int?) {
        val active: Closeable?
        synchronized(gate) {
            if (!running) return
            if (timerGeneration != null) {
                if (generation != timerGeneration) return
                deferredScheduled = false
                if (!pendingDeferred) return
                // A newer reconnect may have moved the deadline while this timer slept.
            }
            val now = clockNs()
            val elapsed = now - lastReconnectNs
            if (lastReconnectNs != 0L && elapsed < minReconnectGapNs) {
                pendingDeferred = true
                if (!deferredScheduled) {
                    deferredScheduled = true
                    val scheduledGen = generation
                    val waitMs = maxOf(1L, ((minReconnectGapNs - elapsed) + 999_999L) / 1_000_000L)
                    Thread({
                        try { Thread.sleep(waitMs) } catch (_: InterruptedException) { return@Thread }
                        requestReconnect(scheduledGen)
                    }, "agent-stream-reconnect-defer").apply { isDaemon = true }.start()
                }
                return
            }
            lastReconnectNs = now
            pendingDeferred = false
            reconnectSeq++
            forceReconnect = true
            active = current
            thread?.interrupt()
        }
        closeOffCallingThread(active)
    }

    private fun closeOffCallingThread(active: Closeable?) {
        if (active == null) return
        Thread({
            try { active.close() } catch (_: Exception) {}
        }, "agent-stream-close").apply { isDaemon = true }.start()
    }

    /**
     * Delivers only while generation [gen] is current. The check and the delivery happen under [gate], so stop() waits
     * for a delivery in flight and nothing is delivered after it returns. [deliver] must not block (it only posts).
     */
    private fun dispatch(gen: Int, event: String, data: String) {
        synchronized(gate) { if (running && gen == generation) deliver(event, data) }
    }

    /**
     * The end of one frame: delivers its data, then remembers its id, both only while generation [gen] is current, so an id
     * is never kept for an event that was not handed over (the agent would not replay it). A frame with an id and no data
     * still moves the id on, as in the SSE spec.
     */
    private fun endFrame(gen: Int, computer: String, event: String, data: String?, id: String?) {
        synchronized(gate) {
            if (!running || gen != generation) return
            if (data != null) deliver(event, data)
            if (id != null) eventIds?.set(computer, id)
        }
    }

    private fun loop(gen: Int) {
        val alive = { running && gen == generation }
        var failures = 0 // in a row, for the backoff
        while (alive()) {
            var opened = false
            var failedWith: Int? = null // the HTTP status of a refused attempt; null with failed = no route
            var failed = false
            var body: Closeable? = null
            val usbGeneration = link?.currentUsbGeneration()
            val seqBeforeAttempt = synchronized(gate) {
                if (!alive()) return
                Thread.interrupted() // Consume the previous wakeup before opening a new socket.
                forceReconnect = false
                reconnectSeq
            }
            try {
                // the link asks for the id of the computer each attempt reaches (USB first, then Wi-Fi): they can differ
                val reached = openStream(path, readTimeoutMs) { computer -> eventIds?.get(computer) } ?: run { failed = true; throw java.io.IOException("offline") }
                val route = reached.route
                val reply = reached.reply
                val computer = reached.computer
                if (reply.code != 200) {
                    failed = true
                    failedWith = reply.code
                    reply.body.close()
                    throw java.io.IOException("HTTP ${reply.code}")
                }
                var reconnect = false
                val attached = synchronized(gate) {
                    if (!alive()) false
                    else if (forceReconnect || reconnectSeq != seqBeforeAttempt ||
                        (route == AgentLink.Route.USB && usbGeneration != link?.currentUsbGeneration())
                    ) {
                        forceReconnect = false
                        reconnect = true
                        false
                    } else {
                        body = reply.body
                        current = body
                        activeRoute = route
                        opened = true
                        true
                    }
                }
                if (!attached) {
                    reply.body.close()
                    if (reconnect) { failures = 0; continue }
                    break
                }
                reply.body.bufferedReader(Charsets.UTF_8).use { r ->
                    if (!alive()) return@use
                    dispatch(gen, "open", "{\"route\":\"${route.name.lowercase()}\"}")
                    val since = System.currentTimeMillis()
                    var event = "message"
                    val data = StringBuilder()
                    var id: String? = null // this frame's, kept only once the frame is complete (a cut frame is replayed)
                    while (alive()) {
                        val line = r.readLine() ?: break
                        if (!alive()) break
                        when {
                            line.isEmpty() -> {
                                if (data.isNotEmpty() || id != null) endFrame(gen, computer, event, data.takeIf { it.isNotEmpty() }?.toString(), id)
                                event = "message"
                                data.setLength(0)
                                id = null
                                if (rotateOnWifi && route == AgentLink.Route.WIFI && shouldRotateWifi() && System.currentTimeMillis() - since > wifiRotateMs) break
                            }
                            line.startsWith("event:") -> event = line.substring(6).trim()
                            line.startsWith("data:") -> {
                                // append's third argument is an end index, not a length
                                val from = if (line.length > 5 && line[5] == ' ') 6 else 5
                                data.append(line, from, line.length)
                            }
                            line.startsWith("id:") -> parseEventId(line)?.let { id = it }
                        }
                    }
                }
            } catch (_: Exception) {
                if (!opened) failed = true // an error before the connection was usable counts as unreachable
            } finally {
                synchronized(gate) {
                    if (current === body) {
                        current = null
                        activeRoute = null
                    }
                } // a newer thread may own it already
            }
            if (opened) dispatch(gen, "close", "{}")
            val reconnectRequested = synchronized(gate) {
                if (alive() && (forceReconnect || reconnectSeq != seqBeforeAttempt)) {
                    forceReconnect = false
                    true
                } else false
            }
            if (reconnectRequested) {
                failures = 0
                continue
            }
            if (opened) failures = 0
            // under the gate, like dispatch: stop() then waits for a report in flight, and none is made after it returns (a late
            // one would overwrite the state of a stopped or replacement stream). [onFailure] must not block either.
            else if (failed) synchronized(gate) { if (alive()) onFailure?.invoke(failedWith) }
            val wait = retryWait(opened, failedWith, failures, retryMinMs, retryMaxMs, refusedRetryMs, quickRetries)
            if (!opened) failures++
            if (alive()) try { Thread.sleep(wait) } catch (_: InterruptedException) {}
        }
    }

    companion object {
        /** The wait before the next attempt: short after a connection that opened, [refusedMs] after a 403, a second for
         *  the first [quick] failures in a row ([failures] before this one), else [minMs] doubled per failure, at most [maxMs]. */
        fun retryWait(opened: Boolean, failedWith: Int?, failures: Int, minMs: Long, maxMs: Long, refusedMs: Long, quick: Int = 0): Long = when {
            opened -> 300L
            failedWith == 403 -> refusedMs
            failures < quick -> 1000L
            else -> minOf(maxMs, minMs shl minOf(failures - quick, 16))
        }

        /** How long the panel's stream stays on Wi-Fi before it looks for USB again. */
        const val WIFI_ROTATE_MS = 60_000L

        /** Minimum interval between forced reconnects to prevent tight loops on flaky/loose cables. */
        private const val MIN_RECONNECT_GAP_NS = 2_000_000_000L

        /**
         * The value of an SSE `id:` line, or null when it is not one this app sends back: the agent numbers its events in
         * decimal, so anything else (empty, a sign, letters, more than 18 digits) is ignored and the previous id stays.
         */
        fun parseEventId(line: String): String? {
            if (!line.startsWith("id:")) return null
            val value = line.substring(3).removePrefix(" ")
            return value.takeIf { it.length in 1..18 && it.all { c -> c in '0'..'9' } }
        }
    }
}
