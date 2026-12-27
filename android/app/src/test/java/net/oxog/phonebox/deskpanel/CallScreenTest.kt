package net.oxog.phonebox.deskpanel

import android.app.Notification
import net.oxog.phonebox.deskpanel.CallScreen.Pick
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CallScreenTest {
    private fun pick(pkg: String = "org.telegram.messenger", dialer: String? = "com.samsung.android.dialer",
                     category: String? = Notification.CATEGORY_CALL, callType: Int = 0, fullScreen: Boolean = true,
                     content: Boolean = true, high: Boolean = true) =
        CallScreen.pick(pkg, "net.oxog.phonebox.deskpanel", dialer, category, callType, fullScreen, content, high)

    @Test
    fun aRingingCallOpensItsFullScreenIntentOrElseItsContentIntent() {
        assertEquals(Pick.FULL_SCREEN, pick())
        assertEquals(Pick.FULL_SCREEN, pick(callType = 1))
        assertEquals(Pick.CONTENT, pick(fullScreen = false))
        assertEquals(Pick.NONE, pick(fullScreen = false, content = false))
    }

    @Test
    fun onlyCallsOnAHighImportanceChannel() {
        assertEquals(Pick.NONE, pick(category = Notification.CATEGORY_MESSAGE))
        assertEquals(Pick.NONE, pick(category = null))
        assertEquals(Pick.NONE, pick(category = "missed_call"))
        assertEquals(Pick.NONE, pick(high = false))
        assertEquals(Pick.NONE, pick(fullScreen = false, high = false))
    }

    @Test
    fun theDialerTheInCallUiThisAppAndACallInProgressAreLeftAlone() {
        assertEquals(Pick.NONE, pick(pkg = "com.samsung.android.dialer"))
        assertEquals(Pick.NONE, pick(pkg = "com.samsung.android.incallui"))
        assertEquals(Pick.NONE, pick(pkg = "net.oxog.phonebox.deskpanel"))
        assertEquals(Pick.NONE, pick(callType = CallScreen.CALL_TYPE_ONGOING))
        assertEquals(Pick.NONE, pick(dialer = null)) // a dialer that cannot be named might be this call's
    }

    private val telegram = "0|org.telegram.messenger|1|null|10123"
    private val atok = "0|com.atok|7|call|10200"

    @Test
    fun aCallOpensOncePerKeyUntilItsNotificationGoes() {
        val keys = CallScreenKeys().apply { replace(emptyList()) }
        assertTrue(keys.open(telegram, inFront = true))
        assertFalse(keys.open(telegram, inFront = true)) // an update while it rings, or the user closed it
        assertTrue(keys.open(atok, inFront = true))
        keys.forget(telegram)
        assertTrue(keys.open(telegram, inFront = true)) // the next call
        keys.clear()
        keys.replace(emptyList()) // the option comes back on with an empty shade
        assertTrue(keys.open(atok, inFront = true))
    }

    @Test
    fun aCallNotedWhileThePanelWasAwayDoesNotOpenOnReturn() {
        val keys = CallScreenKeys().apply { replace(emptyList()) }
        assertFalse(keys.open(telegram, inFront = false)) // rang while another app was in front
        assertFalse(keys.open(telegram, inFront = true))  // answered elsewhere; an update arrives back on the panel
        keys.forget(telegram)
        assertTrue(keys.open(telegram, inFront = true))   // the next call
    }

    @Test
    fun theCallsAlreadyThereAreNotedAndTheOnesGoneAreForgotten() {
        val keys = CallScreenKeys().apply { replace(emptyList()) }
        assertTrue(keys.open(atok, inFront = true))
        keys.replace(listOf(telegram)) // the listener connects again: only Telegram's call is still in the shade
        assertFalse(keys.open(telegram, inFront = true))
        assertTrue(keys.open(atok, inFront = true)) // went away while disconnected: a new call
    }

    @Test
    fun nothingOpensBeforeTheCallsAlreadyThereAreInstalled() {
        val keys = CallScreenKeys()
        assertFalse(keys.open(telegram, inFront = true)) // rang between turning the option on and the snapshot: only noted
        keys.replace(listOf(telegram))
        assertFalse(keys.open(telegram, inFront = true))
        assertTrue(keys.open(atok, inFront = true))
        keys.clear() // the option goes off: nothing opens until the next snapshot
        assertFalse(keys.open(atok, inFront = true))
    }
}
