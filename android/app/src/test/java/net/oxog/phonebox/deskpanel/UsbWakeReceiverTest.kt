package net.oxog.phonebox.deskpanel

import android.app.Activity
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowPowerManager
import java.time.Duration

/** The wake lock the agent's USB reconnect script asks for (#1825): held while it asks, gone when it stops asking. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class UsbWakeReceiverTest {
    private val context: Context = RuntimeEnvironment.getApplication()

    private fun ask(hold: Boolean, action: String = UsbWakeReceiver.ACTION) =
        UsbWakeReceiver().onReceive(context, Intent(action).putExtra(UsbWakeReceiver.EXTRA_HOLD, hold))

    @After
    fun letGo() = ask(false)

    @Test
    fun holdsThenLetsGo() {
        ask(true)
        assertTrue(UsbWakeReceiver.isHeld())
        assertTrue(ShadowPowerManager.getLatestWakeLock().isHeld)
        ask(true) // asked again: still one lock, not counted twice
        ask(false)
        assertFalse(UsbWakeReceiver.isHeld())
    }

    @Test
    fun endsByItselfWhenTheScriptStopsAsking() {
        ask(true)
        shadowOf(android.os.Looper.getMainLooper()).idleFor(Duration.ofMillis(UsbWakeReceiver.TIMEOUT_MS + 1))
        assertFalse(UsbWakeReceiver.isHeld())
    }

    @Test
    fun onlyAdbsShellCanAsk() {
        val info = context.packageManager.getReceiverInfo(ComponentName(context, UsbWakeReceiver::class.java), 0)
        assertEquals(android.Manifest.permission.DUMP, info.permission)
    }

    @Test
    fun itAnswersSoTheScriptKnowsTheLockIsHeld() {
        // "am broadcast" sends an ordered broadcast and prints its result: result=1 is the script's sign of a held lock
        val receiver = UsbWakeReceiver()
        context.registerReceiver(receiver, IntentFilter(UsbWakeReceiver.ACTION), Context.RECEIVER_EXPORTED)
        var result = Activity.RESULT_CANCELED
        val answer = object : BroadcastReceiver() {
            override fun onReceive(c: Context, i: Intent) { result = resultCode }
        }
        try {
            context.sendOrderedBroadcast(Intent(UsbWakeReceiver.ACTION).putExtra(UsbWakeReceiver.EXTRA_HOLD, true),
                null, answer, null, 0, null, null)
            shadowOf(android.os.Looper.getMainLooper()).idle()
            assertEquals(UsbWakeReceiver.RESULT_DONE, result)
            assertTrue(UsbWakeReceiver.isHeld())
        } finally {
            context.unregisterReceiver(receiver)
        }
    }

    @Test
    fun anotherActionDoesNothing() {
        ask(true, action = "something.else")
        assertFalse(UsbWakeReceiver.isHeld())
    }
}
