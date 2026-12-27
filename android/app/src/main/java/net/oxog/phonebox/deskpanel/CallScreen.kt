package net.oxog.phonebox.deskpanel

import android.app.ActivityOptions
import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification

/**
 * Opens an app's call screen when it rings while the panel is in front (#2112). Android launches a call's full-screen intent
 * by itself only while the screen is off or locked; a desk panel's screen is always on, so an internet call (Telegram, a VoIP
 * app) would otherwise stay a heads-up notification. Off by default (Settings › Kiosk). Reads only the category, the call type,
 * the channel importance and the intents: never the text, and nothing is sent to the computer.
 */
object CallScreen {
    private val main by lazy { Handler(Looper.getMainLooper()) }
    private val keys = CallScreenKeys()

    /**
     * Called for every posted notification; does nothing unless the option is on. A ringing call is noted whether or not the
     * panel is in front, and opened only if it is at that moment: a call that began elsewhere does not jump up later, when an
     * update of its notification arrives after the user came back to the panel.
     */
    fun posted(listener: NotificationListenerService, sbn: StatusBarNotification, ranking: NotificationListenerService.RankingMap?, dialer: () -> String?) {
        val context: Context = listener
        if (!BridgePrefs.callScreenEnabled(context)) return
        val n = sbn.notification ?: return
        if (n.category != Notification.CATEGORY_CALL) return // cheap first: almost every notification stops here
        val pick = pick(
            pkg = sbn.packageName, own = context.packageName, dialer = dialer(), category = n.category,
            callType = callType(n),
            hasFullScreen = n.fullScreenIntent != null, hasContent = n.contentIntent != null,
            importanceHigh = importanceHigh(sbn, n, ranking),
        )
        val intent = when (pick) { Pick.FULL_SCREEN -> n.fullScreenIntent; Pick.CONTENT -> n.contentIntent; Pick.NONE -> null } ?: return
        // a screen only: from Android 12 the intent says what it starts, and one that would send a broadcast or start a service
        // is left alone (below that Android cannot tell, and these two intents start the app's activity by convention)
        if (Build.VERSION.SDK_INT >= 31 && !intent.isActivity) return
        val key = keyOf(sbn)
        val app = context.applicationContext
        // on the main thread, in order with the removals, the clear and the seed, and in the same step as the check that the
        // panel is in front: apps update the notification while it rings, and a call closed by the user stays closed
        main.post {
            if (!BridgePrefs.callScreenEnabled(app) || !keys.open(key, MainActivity.panelInFront)) return@post
            // the call may have been declined or ended since it was posted (its removal is queued behind this), or answered: not
            // opened then. An answered one stays noted, so a later update does not open it either.
            val now = current(listener, key)
            if (now == null) keys.forget(key) else if (callType(now) != CALL_TYPE_ONGOING) send(intent)
        }
    }

    private fun current(listener: NotificationListenerService, key: String): Notification? =
        try { listener.activeNotifications?.firstOrNull { keyOf(it) == key }?.notification } catch (_: Exception) { null }

    private fun callType(n: Notification): Int = n.extras?.getInt("android.callType", 0) ?: 0

    /** The call notification went away: the next call under the same key is a new call. */
    fun removed(sbn: StatusBarNotification) {
        val key = keyOf(sbn)
        main.post { keys.forget(key) }
    }

    /** The option was turned off: forget the calls (anything still queued checks the option before it opens). */
    fun clear() { main.post { keys.clear() } }

    /**
     * Notes the calls already in the shade without opening them, when the listener connects or the option is turned on: these
     * calls began before they could be noted. Read and installed in one main-thread task, in order with the opens; until it
     * has run, nothing opens ([CallScreenKeys.open]). Replaces what was kept, so a call that went away while the listener
     * was disconnected is forgotten and one that is still there stays closed.
     */
    fun seed(listener: NotificationListenerService) {
        main.post {
            // a read that fails keeps what was noted: an empty snapshot would let a call still ringing open again
            val active = try { listener.activeNotifications } catch (_: Exception) { return@post }
            keys.replace(active.orEmpty().filter { it.notification?.category == Notification.CATEGORY_CALL }.map { keyOf(it) })
        }
    }

    enum class Pick { NONE, FULL_SCREEN, CONTENT }

    /**
     * Which intent opens the call screen: the full-screen intent of a ringing CATEGORY_CALL notification, or its content intent
     * when it has none and is on a high-importance channel. Never this app's own, the default dialer's or the in-call UI's (it
     * opens its screen itself), and never a call already in progress (CallStyle's ongoing type).
     */
    fun pick(pkg: String, own: String, dialer: String?, category: String?, callType: Int,
             hasFullScreen: Boolean, hasContent: Boolean, importanceHigh: Boolean): Pick {
        if (category != Notification.CATEGORY_CALL) return Pick.NONE
        // a dialer that cannot be named (Android 5, or the lookup failed) might be this call's: leave every call to Android then
        if (dialer == null || pkg == own || pkg == dialer || pkg in NotificationFilter.IN_CALL_UIS) return Pick.NONE
        if (callType == CALL_TYPE_ONGOING) return Pick.NONE
        if (!importanceHigh) return Pick.NONE
        return when { hasFullScreen -> Pick.FULL_SCREEN; hasContent -> Pick.CONTENT; else -> Pick.NONE }
    }

    /** Notification.CallStyle's type for a call in progress (1 is incoming, 3 screening). */
    const val CALL_TYPE_ONGOING = 2

    private fun keyOf(sbn: StatusBarNotification) = sbn.key ?: "${sbn.packageName}|${sbn.id}|${sbn.tag}"

    @Suppress("DEPRECATION")
    private fun importanceHigh(sbn: StatusBarNotification, n: Notification, map: NotificationListenerService.RankingMap?): Boolean {
        if (Build.VERSION.SDK_INT < 26) return n.priority >= Notification.PRIORITY_HIGH
        val ranking = NotificationListenerService.Ranking()
        return try { map?.getRanking(sbn.key, ranking) == true && ranking.importance >= NotificationManager.IMPORTANCE_HIGH }
        catch (_: Exception) { false }
    }

    private fun send(intent: PendingIntent) {
        try {
            if (Build.VERSION.SDK_INT >= 34) {
                // from Android 14 the sender has to say it lends its foreground state (the panel in front) to the app's activity
                val options = ActivityOptions.makeBasic()
                    .setPendingIntentBackgroundActivityStartMode(ActivityOptions.MODE_BACKGROUND_ACTIVITY_START_ALLOWED).toBundle()
                intent.send(null, 0, null, null, null, null, options)
            } else intent.send()
        } catch (_: Exception) {} // the call ended (cancelled intent) or the app refused: the heads-up stays as before
    }
}

/**
 * The calls already seen, by notification key: each is opened at most once, the first time it is seen, until its notification
 * goes away. Nothing opens before the calls already in the shade are installed ([replace]): a call ringing before that is only
 * noted, as the snapshot would have noted it.
 */
class CallScreenKeys {
    private val seen = HashSet<String>()
    private var ready = false

    /** Notes [key] and says whether to open it: only the first time it is seen, and only if the panel [inFront] then. */
    @Synchronized fun open(key: String, inFront: Boolean): Boolean = seen.add(key) && inFront && ready
    @Synchronized fun forget(key: String) { seen.remove(key) }
    @Synchronized fun clear() { seen.clear(); ready = false }
    @Synchronized fun replace(keys: Collection<String>) { seen.clear(); seen.addAll(keys); ready = true }
}
