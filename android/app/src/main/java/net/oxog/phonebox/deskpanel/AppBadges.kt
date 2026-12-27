package net.oxog.phonebox.deskpanel

import android.app.Notification
import android.content.Context
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.Process
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import java.security.MessageDigest

/**
 * How many notifications each app has in the phone's shade, for the badges of the Apps (this device) widget (#1541).
 * Off until the owner turns on its switch ([BridgePrefs.badgesEnabled]); [PhoneNotificationListener] feeds it. Only an app's
 * package name and a number are kept, in memory: never a title, a text or a sender, nothing is stored, logged or sent to the
 * computer. A notification that is read or cleared leaves the shade, and its count goes with it.
 *
 * Every change runs on the main thread and checks the switch there, in the same order as the switch's own changes: below
 * Android 7 the listener's callbacks may arrive on other threads, and one that started before the switch went off must not
 * put a count back afterwards.
 */
object AppBadges {
    private val main = Handler(Looper.getMainLooper())
    private val counts = BadgeCounts()
    private var recount: Runnable? = null

    /** Tells the panel on screen that a count changed; null while it is paused. */
    @Volatile var onChange: (() -> Unit)? = null

    fun current(): Map<String, Int> = counts.perApp()

    /**
     * Counts what is in the shade now: the listener connected, or the switch was turned on while it was connected. Those two
     * always tell the panel ([announce]), even with nothing counted: its widget then stops asking for notification access.
     */
    fun seed(listener: NotificationListenerService, announce: Boolean = true) = onMain(listener) {
        val ranking = try { listener.currentRanking } catch (_: Exception) { null }
        val active = try { listener.activeNotifications } catch (_: Exception) { null }
        counts.replace(active.orEmpty().map { Triple(idOf(it), it.packageName, count(it, ranking)) }) || announce
    }

    fun posted(context: Context, sbn: StatusBarNotification, ranking: NotificationListenerService.RankingMap?) {
        val id = idOf(sbn)
        val n = count(sbn, ranking)
        onMain(context) { counts.set(id, sbn.packageName, n) }
    }

    fun removed(context: Context, sbn: StatusBarNotification) {
        val id = idOf(sbn)
        onMain(context) { counts.remove(id) }
    }

    /**
     * Android's badge setting of an app or a channel changed, or anything else in the ranking: count the shade again within a
     * second of the first update. Every post and removal also updates the ranking, so the updates that follow join that
     * recount instead of putting it off: a steady stream of notifications can't hold it back.
     */
    fun rankingChanged(listener: NotificationListenerService) = main.post {
        if (recount == null) recount = Runnable { recount = null; seed(listener, announce = false) }.also { main.postDelayed(it, 1_000) }
    }

    /**
     * Forgets every count: the switch went off or the listener went away. The panel is always told, even with nothing counted,
     * so its widget asks for the switch or the access again.
     */
    fun clear() = main.post {
        recount?.let(main::removeCallbacks)
        recount = null
        counts.replace(emptyList())
        onChange?.invoke()
    }

    private fun onMain(context: Context, change: () -> Boolean) {
        val app = context.applicationContext
        main.post { if (BridgePrefs.badgesEnabled(app)) tell(change()) }
    }

    private fun tell(changed: Boolean) { if (changed) onChange?.invoke() }

    /**
     * What matches a removal to its post. Android's key holds the tag the app chose, which can carry a conversation's name, so
     * only a digest of it is kept.
     */
    private fun idOf(sbn: StatusBarNotification) = BadgeCounts.digest(sbn.key ?: "${sbn.packageName}|${sbn.id}|${sbn.tag}")

    private fun count(sbn: StatusBarNotification, ranking: NotificationListenerService.RankingMap?): Int {
        val n = sbn.notification ?: return 0
        // the widget lists this user's apps: a work profile's or a cloned app's notification is not this app's
        return BadgeCounts.of(n.flags, n.number, sbn.user == Process.myUserHandle(), badgeAllowed(sbn.key, ranking))
    }

    /** Android's own "app icon badges" setting of the app and the channel (Android 8 and later). */
    private fun badgeAllowed(key: String?, ranking: NotificationListenerService.RankingMap?): Boolean {
        if (Build.VERSION.SDK_INT < 26 || key == null || ranking == null) return true
        val r = NotificationListenerService.Ranking()
        return !ranking.getRanking(key, r) || r.canShowBadge()
    }
}

/** The counting of [AppBadges], kept apart from Android's services so the unit tests can check it. */
class BadgeCounts {
    private class Held(val pkg: String, val count: Int)
    private val held = HashMap<String, Held>()

    /** Each of these says whether an app's count changed. A [count] of 0 is a notification that gets no badge. */
    @Synchronized
    fun set(id: String, pkg: String, count: Int): Boolean = changes {
        if (count > 0) held[id] = Held(pkg, count) else held.remove(id)
    }

    @Synchronized
    fun remove(id: String): Boolean = changes { held.remove(id) }

    @Synchronized
    fun replace(all: List<Triple<String, String, Int>>): Boolean = changes {
        held.clear()
        for ((id, pkg, count) in all) if (count > 0) held[id] = Held(pkg, count)
    }

    @Synchronized
    fun perApp(): Map<String, Int> = held.values.groupBy { it.pkg }.mapValues { (_, list) -> list.sumOf { it.count }.coerceAtMost(MAX) }

    private inline fun changes(change: () -> Unit): Boolean {
        val before = perApp()
        change()
        return perApp() != before
    }

    companion object {
        private const val MAX = 999
        // a running call, download or service is not something to read, and its badge could not be cleared
        private const val STAYS = Notification.FLAG_ONGOING_EVENT or Notification.FLAG_NO_CLEAR or Notification.FLAG_FOREGROUND_SERVICE

        /** What one notification adds: the number its app gives it (a chat's unread messages), else 1; 0 for one without a badge. */
        fun of(flags: Int, number: Int, ownUser: Boolean, allowed: Boolean): Int =
            if (!ownUser || !allowed || flags and (STAYS or Notification.FLAG_GROUP_SUMMARY) != 0) 0 else number.coerceIn(1, MAX)

        /** A notification's key as 16 bytes of its SHA-256 in hex: the same key gives the same id, and the key can't be read back. */
        fun digest(key: String): String =
            MessageDigest.getInstance("SHA-256").digest(key.toByteArray()).take(16).joinToString("") { "%02x".format(it) }
    }
}
