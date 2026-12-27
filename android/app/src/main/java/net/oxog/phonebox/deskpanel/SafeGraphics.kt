package net.oxog.phonebox.deskpanel

import android.content.SharedPreferences

/**
 * Safe graphics: a way to keep the panel alive on phones whose GPU driver crashes inside the WebView.
 *
 * Seen on an Android 11 phone with a Mali GPU: the WebView's in-process GPU thread ("Chrome_InProcGp") dies with a null
 * dereference in the vendor's libGLES_mali.so, called from glCopyTexSubImage2D. The thread lives in the app's own process,
 * so the whole app goes down with a native crash (SIGSEGV), nothing can be caught, and the app crashed again 17 to 47
 * seconds after every launch. The trigger is something the panel draws, and a release build cannot say which rule, so safe
 * graphics keeps the panel away from the paths that copy framebuffers into textures, in two steps:
 *  - first `html.safe-gfx` (safe-gfx.css) turns off filters, backdrop filters, blend modes and will-change, and the WebView
 *    keeps drawing on the GPU. On a Galaxy Tab S6 Lite (Mali-G72, Android 13) this alone stopped the crash, and software
 *    drawing had made every frame take about 250 ms there;
 *  - if the app still crashes [CRASHES_TO_TRIP] times within [WINDOW_MS] with the effects off, the WebView is also drawn in
 *    software (LAYER_TYPE_SOFTWARE) from the next launch.
 *
 * Three modes, chosen in the page overview (Graphics), kept in this phone's own preferences (never in the agent's config:
 * a driver bug belongs to one phone, and the choice has to be known before the WebView exists):
 *  - [Mode.AUTO] (default): safe graphics switch on by themselves after [CRASHES_TO_TRIP] native crashes of this app within
 *    [WINDOW_MS] (read from ApplicationExitInfo, Android 11 and later; older phones never switch by themselves).
 *  - [Mode.HARDWARE]: never switch, whatever the crashes.
 *  - [Mode.SAFE]: always safe; software drawing too after crashes with the effects off, as in Automatic.
 *
 * The one rule for leaving safe graphics: once Automatic has switched, it stays on until the owner chooses a mode again
 * (choosing Automatic again forgets the switch, software drawing included, and tries the effects again; crashes from before
 * that choice do not count).
 * No timer: the bug is in the driver, so trying again by itself would only cost two more crashes a day, and a phone
 * running without effects is fine as a desk panel.
 *
 * Every native crash of the app's own process counts, not only those that mention the GPU: on Android 11 the record of a
 * native crash has no readable trace, a generic description, and this app has no native code of its own, so a native
 * crash is the WebView's (its in-process GPU thread, here).
 */
object SafeGraphics {
    /** ApplicationExitInfo.REASON_CRASH_NATIVE; a constant here so that nothing of API 30 is loaded on older phones. */
    const val REASON_CRASH_NATIVE = 5
    const val WINDOW_MS = 15 * 60 * 1000L
    const val CRASHES_TO_TRIP = 2

    enum class Mode(val value: String) {
        AUTO("auto"), HARDWARE("hardware"), SAFE("safe");

        companion object {
            fun parse(value: String?): Mode = values().firstOrNull { it.value == value } ?: AUTO
        }
    }

    /** One entry of ApplicationExitInfo, reduced to what the rule reads. */
    data class ExitRecord(val timestampMs: Long, val reason: Int, val processName: String?, val description: String? = null)

    /**
     * What is kept between launches. [tripped]: Automatic has switched to safe graphics, at [trippedAtMs]. [modeSetAtMs]: when
     * the owner last chose a mode (0: never); crashes before it are history. [software]: the app crashed again with the
     * effects off, so the WebView is drawn in software too.
     */
    data class State(
        val mode: Mode = Mode.AUTO,
        val tripped: Boolean = false,
        val modeSetAtMs: Long = 0L,
        val trippedAtMs: Long = 0L,
        val software: Boolean = false,
    )

    /**
     * [safe]: the effects are off this run. [software]: the WebView is drawn in software this run. [state]: to be kept.
     * [tellUser]: a step has just been taken (say so once).
     */
    data class Decision(val safe: Boolean, val software: Boolean, val state: State, val tellUser: Boolean) {
        /** The message to show once when a step has just been taken: the effects are off, or the drawing is in software too. */
        val notice: Notice? get() = when {
            !tellUser -> null
            software -> Notice.SOFTWARE
            else -> Notice.EFFECTS_OFF
        }
    }

    /** Which step a [Decision] has just taken, for its message. */
    enum class Notice { EFFECTS_OFF, SOFTWARE }

    /** Native crashes of [packageName]'s own process (not a sandboxed renderer or another app) in the [WINDOW_MS] before [nowMs] and not before [sinceMs]. */
    fun nativeCrashes(exits: List<ExitRecord>, nowMs: Long, packageName: String, sinceMs: Long = 0L): Int =
        exits.count {
            it.reason == REASON_CRASH_NATIVE && it.processName == packageName &&
                it.timestampMs > sinceMs && it.timestampMs <= nowMs && nowMs - it.timestampMs <= WINDOW_MS
        }

    /** Whether [decide] reads the exit history at all, so the caller can skip the system call. */
    fun needsHistory(state: State): Boolean = state.mode != Mode.HARDWARE && !state.software

    /**
     * The point from which crashes count toward the next step: the owner's last choice, or, once Automatic has switched,
     * the switch (the crashes that switched it are at or before it).
     */
    fun since(state: State): Long =
        if (state.mode == Mode.AUTO && state.tripped) maxOf(state.modeSetAtMs, state.trippedAtMs) else state.modeSetAtMs

    fun decide(state: State, exits: List<ExitRecord>, nowMs: Long, packageName: String): Decision {
        fun crashedSince(sinceMs: Long) = nativeCrashes(exits, nowMs, packageName, sinceMs) >= CRASHES_TO_TRIP
        return when {
            state.mode == Mode.HARDWARE -> Decision(false, false, state, false)
            state.mode == Mode.AUTO && !state.tripped ->
                if (crashedSince(since(state))) Decision(true, false, state.copy(tripped = true, trippedAtMs = nowMs), true)
                else Decision(false, false, state, false)
            state.software -> Decision(true, true, state, false)
            // switched by a version that did not keep the time of the switch (before 0.11.8): the crashes that switched it
            // cannot be told apart from newer ones, so this launch is taken as the switch and only later crashes count
            state.mode == Mode.AUTO && state.trippedAtMs == 0L -> Decision(true, false, state.copy(trippedAtMs = nowMs), false)
            // the crashes that switched the effects off are at or before trippedAtMs, so only newer ones count here
            crashedSince(since(state)) -> Decision(true, true, state.copy(software = true), true)
            else -> Decision(true, false, state, false)
        }
    }

    /** The owner chose [mode]: whatever Automatic had learned is forgotten, and earlier crashes no longer count. */
    fun choose(mode: Mode, nowMs: Long): State = State(mode, false, nowMs)

    /** Whether the current state has the effects off without looking at crashes (the state after [choose], or a kept one). */
    fun isSafe(state: State): Boolean = state.mode == Mode.SAFE || (state.mode == Mode.AUTO && state.tripped)

    /** Whether the current state draws the WebView in software (only ever after crashes with the effects off). */
    fun isSoftware(state: State): Boolean = isSafe(state) && state.software

    /** What the panel's page reads (window.Android.graphics): the mode, and whether the effects are off and drawing is in software now. */
    fun json(state: State, safe: Boolean, software: Boolean = false): String =
        """{"mode":"${state.mode.value}","safe":$safe,"software":$software,"tripped":${state.tripped}}"""

    private const val MODE_KEY = "gfx-mode"
    private const val TRIPPED_KEY = "gfx-tripped"
    private const val CHOSEN_AT_KEY = "gfx-chosen-at"
    private const val TRIPPED_AT_KEY = "gfx-tripped-at"
    private const val SOFTWARE_KEY = "gfx-software"

    fun load(prefs: SharedPreferences): State = State(
        Mode.parse(prefs.getString(MODE_KEY, null)),
        prefs.getBoolean(TRIPPED_KEY, false),
        prefs.getLong(CHOSEN_AT_KEY, 0L),
        prefs.getLong(TRIPPED_AT_KEY, 0L),
        prefs.getBoolean(SOFTWARE_KEY, false),
    )

    /**
     * Written to disk before it returns (commit, not apply): a step is taken before the WebView exists, and the native crash
     * it guards against can end the process before an apply() lands, so the next launch would decide from the old state.
     * The state changes only on a step or a choice, so this is not a write per launch.
     */
    fun save(prefs: SharedPreferences, state: State) {
        prefs.edit().putString(MODE_KEY, state.mode.value).putBoolean(TRIPPED_KEY, state.tripped)
            .putLong(CHOSEN_AT_KEY, state.modeSetAtMs).putLong(TRIPPED_AT_KEY, state.trippedAtMs)
            .putBoolean(SOFTWARE_KEY, state.software).commit()
    }
}
