package net.oxog.phonebox.deskpanel

import java.io.File

/**
 * Notices a panel that can no longer draw because the WebView lost the graphics chip, so the app can start again by itself.
 *
 * Seen on a Pixel 6 (Mali, WebView 159): the driver answered VK_ERROR_DEVICE_LOST and the panel stayed white. WebView ends the
 * app on such a loss, but it checks only the context of the thread that draws the window. Here the context of its GPU thread
 * was lost: it made a new one on the same lost device about twelve times a second, forever. Nothing crashed or froze, so
 * neither onRenderProcessGone, [SafeGraphics] nor [MainThreadWatchdog] had anything to react to, and the page is not told.
 * The device belongs to the process, so only a new process gets a working one.
 *
 * What is left to go by is the process's own log, which an app may read without a permission. The text is Chromium's and may
 * change with a WebView update: the watch then sees nothing, it cannot restart by mistake. Two things have to agree:
 *  - at least [LOSSES] lost contexts within [WINDOW_MS]: a single loss the WebView recovers from is not enough;
 *  - the window is one flat colour, twice, at least [CONFIRM_MS] apart, with losses still coming in between. Flat alone would not
 *    do: the white torch and a dark night screen are flat too.
 *
 * [line] is called on one thread only, with every line of the log. [flat] looks at the window and may block; [act] is handed the
 * lines around the first loss, which are what can tell the cause, and starts the app again. A start that works ends this process, so
 * one that is still here a while later was refused, and [act] is asked again.
 */
class GraphicsLoss(
    private val now: () -> Long,
    private val flat: () -> Boolean,
    private val act: (trace: List<String>) -> Unit,
) {
    private val before = ArrayDeque<String>()
    private val trace = ArrayList<String>()
    private val losses = ArrayDeque<Long>()
    private var lastLoss = 0L
    private var flatSince = -1L
    private var quietUntil = Long.MIN_VALUE

    fun line(text: String) {
        val at = now()
        val loss = LOST in text
        // a new failure starts its own trace; the lines of one that goes on are kept from its beginning
        if (trace.isNotEmpty() && at - lastLoss > WINDOW_MS) { trace.clear(); losses.clear(); flatSince = -1L }
        if (trace.isEmpty() && !loss) {
            before.addLast(text)
            if (before.size > LINES_BEFORE) before.removeFirst()
            return
        }
        if (trace.isEmpty()) { trace.addAll(before); before.clear() }
        if (trace.size < LINES_BEFORE + LINES_AFTER) trace.add(text)
        if (!loss) return
        lastLoss = at
        losses.addLast(at)
        while (at - losses.first() > WINDOW_MS) losses.removeFirst()
        if (losses.size > LOSSES) losses.removeFirst()
        if (losses.size < LOSSES || at < quietUntil) return
        if (flatSince >= 0 && at - flatSince < CONFIRM_MS) return
        if (!flat()) { flatSince = -1L; quietUntil = now() + QUIET_MS; return }
        if (flatSince < 0) { flatSince = now(); return }
        act(trace.toList())
        flatSince = -1L
        quietUntil = now() + QUIET_MS
    }

    companion object {
        /** Chromium's words for it (gpu/command_buffer/service/shared_context_state.cc). */
        const val LOST = "SharedContextState context lost via Skia"
        const val WINDOW_MS = 5_000L
        const val LOSSES = 20
        const val CONFIRM_MS = 2_000L
        /** After a look that did not lead to a restart, the next one waits this long: looking costs a copy of the window. */
        const val QUIET_MS = 30_000L
        const val LINES_BEFORE = 60
        const val LINES_AFTER = 60

        /** A restart that did not help is not repeated sooner than this: a panel that restarts in a loop is worse than a white one. */
        const val RESTART_GAP_MS = 10 * 60 * 1000L
        const val TRACES_KEPT = 5
        private const val TRACE_PREFIX = "graphics-lost-"

        /** Whether the last restart ([last], wall clock, 0: never) is long enough ago. A clock set back does not block it forever. */
        fun mayRestart(last: Long, now: Long): Boolean = last <= 0L || last > now || now - last >= RESTART_GAP_MS

        /** Whether every pixel has the same colour. */
        fun oneColour(pixels: IntArray): Boolean = pixels.isNotEmpty() && pixels.all { it == pixels[0] }

        /**
         * The log of process [pid] from now on. The app's own two tags are left out: they can name what is on the panel, and
         * the trace is meant to be shared. Every other tag stays, for the graphics driver logs under its own.
         */
        fun command(pid: Int): List<String> =
            listOf("logcat", "-v", "threadtime", "-T", "1", "--pid=$pid", "PhoneBox:S", "PhoneBoxWeb:S", "*:I")

        /** Writes a trace as graphics-lost-<time>.txt in [dir] and keeps the newest [TRACES_KEPT]. */
        fun save(dir: File, at: Long, header: String, trace: List<String>): File {
            dir.mkdirs()
            val file = File(dir, "$TRACE_PREFIX$at.txt")
            file.writeText(header + "\n\n" + trace.joinToString("\n") + "\n")
            dir.listFiles { f -> f.name.startsWith(TRACE_PREFIX) }.orEmpty()
                .sortedByDescending { it.name.removePrefix(TRACE_PREFIX).removeSuffix(".txt").toLongOrNull() ?: 0L }
                .drop(TRACES_KEPT).forEach { it.delete() }
            return file
        }
    }
}
