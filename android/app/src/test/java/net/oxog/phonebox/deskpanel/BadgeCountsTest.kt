package net.oxog.phonebox.deskpanel

import android.app.Notification
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class BadgeCountsTest {
    private fun of(flags: Int = 0, number: Int = 0, ownUser: Boolean = true, allowed: Boolean = true) =
        BadgeCounts.of(flags, number, ownUser, allowed)

    @Test
    fun aNotificationCountsOnceOrByTheNumberItsAppGivesIt() {
        assertEquals(1, of())
        assertEquals(4, of(number = 4))
        assertEquals(1, of(number = -3))
        assertEquals(999, of(number = Int.MAX_VALUE))
        assertEquals(1, of(flags = Notification.FLAG_AUTO_CANCEL))
    }

    @Test
    fun whatStaysOrIsNotThisUsersGetsNoBadge() {
        for (flag in listOf(Notification.FLAG_ONGOING_EVENT, Notification.FLAG_NO_CLEAR, Notification.FLAG_FOREGROUND_SERVICE,
                Notification.FLAG_GROUP_SUMMARY)) assertEquals(0, of(flags = flag, number = 5))
        assertEquals(0, of(ownUser = false))
        assertEquals(0, of(allowed = false)) // badges are off for the app or the channel in Android's settings
    }

    @Test
    fun readingANotificationTakesItsCountAway() {
        val counts = BadgeCounts()
        assertTrue(counts.set("a1", "chat", 2))
        assertTrue(counts.set("a2", "chat", 1))
        assertTrue(counts.set("b1", "mail", 1))
        assertEquals(mapOf("chat" to 3, "mail" to 1), counts.perApp())
        assertTrue(counts.remove("a1"))
        assertEquals(mapOf("chat" to 1, "mail" to 1), counts.perApp())
        assertTrue(counts.remove("a2"))
        assertEquals(mapOf("mail" to 1), counts.perApp())
        assertTrue(counts.replace(emptyList()))
        assertEquals(emptyMap<String, Int>(), counts.perApp())
    }

    @Test
    fun anUpdateReplacesTheNotificationAndOnlyAChangedCountIsTold() {
        val counts = BadgeCounts()
        counts.set("a", "chat", 1)
        assertFalse(counts.set("a", "chat", 1)) // the same notification posted again
        assertTrue(counts.set("a", "chat", 2))
        assertEquals(mapOf("chat" to 2), counts.perApp())
        assertTrue(counts.set("a", "chat", 0))  // it became ongoing
        assertFalse(counts.remove("a"))
        assertFalse(counts.remove("never seen"))
    }

    @Test
    fun connectingCountsWhatIsAlreadyThere() {
        val counts = BadgeCounts()
        counts.set("old", "gone", 1)
        assertTrue(counts.replace(listOf(Triple("a", "chat", 1), Triple("b", "chat", 1), Triple("c", "player", 0))))
        assertEquals(mapOf("chat" to 2), counts.perApp())
    }

    @Test
    fun aKeyIsKeptOnlyAsADigest() {
        val key = "0|org.telegram.messenger|1|Alice and Bob|10123"
        val id = BadgeCounts.digest(key)
        assertEquals(id, BadgeCounts.digest(key))
        assertEquals(32, id.length)
        assertFalse(id.contains("Alice"))
        assertTrue(id != BadgeCounts.digest(key.replace("Bob", "Carol")))
    }

    @Test
    fun anAppsTotalIsCapped() {
        val counts = BadgeCounts()
        counts.replace(listOf(Triple("a", "chat", 999), Triple("b", "chat", 999)))
        assertEquals(mapOf("chat" to 999), counts.perApp())
    }
}
