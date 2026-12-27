package net.oxog.phonebox.deskpanel

import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream
import java.util.Locale
import java.util.TimeZone
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

/**
 * Which of the other paired computers to ask next for its waiting cards, and when (#2169): one computer per tick, in
 * turn, and a computer that can't be reached waits longer each time (30 s, 1, 2, 4, then 5 minutes) before it is asked
 * again, so a computer that is off costs nothing more than a try every few minutes.
 */
internal class OtherPcsSchedule {
    private val misses = HashMap<String, Int>()
    private val notBefore = HashMap<String, Long>()
    private var last: String? = null

    /** The computer to ask now: the one after the last asked, among [ids] in their stored order, that is not waiting
     *  out a back-off. Null when there is none. */
    @Synchronized
    fun pick(ids: List<String>, nowMs: Long): String? {
        misses.keys.retainAll(ids.toSet())
        notBefore.keys.retainAll(ids.toSet())
        if (ids.isEmpty()) return null
        val start = ids.indexOf(last) + 1
        for (i in ids.indices) {
            val id = ids[(start + i) % ids.size]
            if ((notBefore[id] ?: 0L) <= nowMs) { last = id; return id }
        }
        return null
    }

    @Synchronized
    fun answered(id: String) { misses.remove(id); notBefore.remove(id) }

    @Synchronized
    fun missed(id: String, nowMs: Long) {
        val n = (misses[id] ?: 0) + 1
        misses[id] = n
        notBefore[id] = nowMs + backOffMs(n)
    }

    companion object {
        const val INTERVAL_MS = 15_000L
        private const val LONGEST_MS = 5 * 60_000L

        fun backOffMs(misses: Int): Long = minOf(2 * INTERVAL_MS shl (misses - 1).coerceIn(0, 4), LONGEST_MS)

        /** How long a (re)started poll waits for its first tick: whatever is left of the 15 s since the last one started,
         *  so a pause and resume, or the night screen going on and off, never asks sooner. */
        fun firstDelayMs(lastStartMs: Long?, nowMs: Long): Long =
            if (lastStartMs == null) 0L else (lastStartMs + INTERVAL_MS - nowMs).coerceIn(0L, INTERVAL_MS)

        private const val MAX_ITEMS = 50
        private const val MAX_TEXT = 120
        private const val MAX_HIDDEN = 9_999
        /** A whole answer is read and parsed, never cut: one this long (thousands of cards) counts as no answer. */
        const val MAX_BODY_BYTES = 1 shl 20

        /** The body, whole, or null when it is longer than [MAX_BODY_BYTES]. */
        fun readBounded(body: InputStream): String? {
            val bytes = body.readNBytesCompat(MAX_BODY_BYTES + 1)
            return if (bytes.size > MAX_BODY_BYTES) null else String(bytes, Charsets.UTF_8)
        }

        private fun InputStream.readNBytesCompat(limit: Int): ByteArray {
            val out = java.io.ByteArrayOutputStream()
            val buf = ByteArray(8192)
            while (out.size() < limit) {
                val n = read(buf, 0, minOf(buf.size, limit - out.size()))
                if (n < 0) break
                out.write(buf, 0, n)
            }
            return out.toByteArray()
        }

        /** The other computer's clock from its answer's Date header (to the second), or null without one. */
        fun agentNowFrom(dateHeader: String?): Long? = try {
            dateHeader?.let {
                java.text.SimpleDateFormat("EEE, dd MMM yyyy HH:mm:ss zzz", Locale.US)
                    .apply { timeZone = TimeZone.getTimeZone("GMT") }.parse(it)?.time
            }
        } catch (_: Exception) { null }

        /**
         * The agent's answer, checked and cut down for the panel: the computer's id and the name stored on this phone,
         * and per card only id, source, project, tool, kind, machine and expiresAt, each text short and plain. Each
         * card's expiry is moved onto this phone's clock with that computer's own clock ([agentNowMs], from its answer,
         * against [phoneNowMs]): the panel compares it with the phone's. `count` is the computer's own count, also when
         * more cards wait than are passed on. Null when it is not such an answer.
         */
        fun forPanel(pcId: String, pcName: String, body: String, agentNowMs: Long? = null, phoneNowMs: Long = 0L): JSONObject? = try {
            val root = JSONObject(body)
            val items = root.getJSONArray("items")
            val skew = if (agentNowMs == null) 0L else agentNowMs - phoneNowMs
            val out = JSONArray()
            for (i in 0 until minOf(items.length(), MAX_ITEMS)) {
                val a = items.getJSONObject(i)
                fun text(name: String) = a.optString(name, "").takeIf { !a.isNull(name) }.orEmpty()
                    .filter { !it.isISOControl() }.take(MAX_TEXT)
                val id = text("id")
                if (id.isEmpty()) continue
                val expires = a.optLong("expiresAt", 0L)
                out.put(JSONObject().put("id", id).put("source", text("source")).put("project", text("project"))
                    .put("tool", text("tool")).put("kind", text("kind")).put("machine", text("machine"))
                    .put("expiresAt", if (expires > 0) expires - skew else 0L))
            }
            // the cards past the first MAX_ITEMS are passed on by their expiry alone, so "+N more" drops each
            // of them when it runs out, as it does the cards it names
            val hidden = JSONArray()
            for (i in MAX_ITEMS until minOf(items.length(), MAX_HIDDEN)) {
                val expires = items.optJSONObject(i)?.optLong("expiresAt", 0L) ?: 0L
                hidden.put(if (expires > 0) expires - skew else 0L)
            }
            JSONObject().put("pc", pcId).put("name", pcName.filter { !it.isISOControl() }.take(MAX_TEXT))
                .put("count", root.optInt("count", items.length()).coerceIn(0, MAX_HIDDEN)).put("items", out)
                .put("hidden", hidden)
        } catch (_: Exception) { null }
    }
}

/**
 * Asks the other paired computers, one per tick and at most every 15 s, how many cards wait there, while the panel
 * asks for it ([want]: the Display switch is on and the night screen is off) and is on screen ([onScreen]: resumed and
 * not released by standby). Each answer goes to the panel through [deliver]; a computer that stops answering is cleared
 * there. Only the count and the banner's fields are asked for, never a card's text, and nothing is answered from here.
 */
internal class OtherPcsWatch(
    private val link: AgentLink,
    private val onScreen: () -> Boolean,
    private val deliver: (JSONObject) -> Unit,
) {
    private val schedule = OtherPcsSchedule()
    private val worker = Executors.newSingleThreadScheduledExecutor()
    private var task: ScheduledFuture<*>? = null
    @Volatile private var wanted = false
    // Each start gets a new generation: a poll from a stopped run sees it changed and tries no further address
    @Volatile private var generation = 0
    @Volatile private var lastStart: Long? = null
    // the computers whose answer reached the panel, by id with their name: one that leaves the list (unpaired, or the
    // panel now on the cable) is cleared there instead of keeping its banner
    private val delivered = java.util.concurrent.ConcurrentHashMap<String, String>()

    /** The panel's half: on while its switch is on and the night screen is off. */
    @Synchronized
    fun want(on: Boolean) {
        wanted = on
        update()
    }

    /** The activity's half, called on resume, pause and standby changes. */
    @Synchronized
    fun update() {
        val run = wanted && onScreen()
        if (run && task == null) {
            val mine = ++generation
            task = try {
                worker.scheduleWithFixedDelay({ tick(mine) }, OtherPcsSchedule.firstDelayMs(lastStart, now()),
                    OtherPcsSchedule.INTERVAL_MS, TimeUnit.MILLISECONDS)
            } catch (_: java.util.concurrent.RejectedExecutionException) { null }
        } else if (!run && task != null) {
            generation++
            task?.cancel(false)
            task = null
        }
    }

    fun close() {
        synchronized(this) { generation++; task?.cancel(false); task = null }
        worker.shutdownNow()
    }

    private fun now() = System.nanoTime() / 1_000_000L

    private fun live(mine: Int) = mine == generation && wanted && onScreen()

    private fun tick(mine: Int) {
        try {
            if (!live(mine)) return
            lastStart = now()
            val others = link.otherPcs()
            for ((goneId, goneName) in delivered.entries.toList()) {
                if (others.none { it.id == goneId }) {
                    delivered.remove(goneId)
                    deliver(JSONObject().put("pc", goneId).put("name", goneName).put("count", 0).put("items", JSONArray()))
                }
            }
            val id = schedule.pick(others.map { it.id }, System.currentTimeMillis()) ?: return
            val pc = others.first { it.id == id }
            val json = try {
                link.waitingOn(pc) { live(mine) }?.let { r ->
                    // the phone's time as the answer's headers arrive, the moment its Date stands for: reading
                    // the body afterwards must not move the cards' expiry later
                    val answeredAt = System.currentTimeMillis()
                    try {
                        if (r.code != 200) null
                        else OtherPcsSchedule.readBounded(r.body)?.let {
                            OtherPcsSchedule.forPanel(pc.id, pc.name, it, OtherPcsSchedule.agentNowFrom(r.headers["Date"]), answeredAt)
                        }
                    } finally { runCatching { r.body.close() } }
                }
            } catch (_: Exception) { null } // a body that breaks off is no answer, like no reply at all
            if (!live(mine)) return // turned off meanwhile: nothing more reaches the panel
            if (json == null) {
                schedule.missed(id, System.currentTimeMillis())
                // what the panel showed for it may be gone by now: it is cleared until the computer answers again
                deliver(JSONObject().put("pc", pc.id).put("name", pc.name).put("count", 0).put("items", JSONArray()))
            } else {
                schedule.answered(id)
                delivered[pc.id] = pc.name
                deliver(json)
            }
        } catch (_: Exception) {
            // the next tick tries again
        }
    }
}
