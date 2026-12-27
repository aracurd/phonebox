package net.oxog.phonebox.deskpanel

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.PowerManager

/**
 * The wake lock of the agent's script that finds the computer again when it starts with the phone plugged in (#1825,
 * phone-usb-reconnect.sh). adb's shell cannot hold one itself, so the script asks here while it decides or tries, and
 * asks again every few seconds; "hold" false lets go. The lock also ends by itself [TIMEOUT_MS] after the last ask, so
 * a script that is stopped or killed cannot keep the phone awake. Only adb's shell can send this (the manifest asks the
 * sender for DUMP, which no ordinary app has). The answer is [RESULT_DONE] ("am broadcast" prints result=1): an app from
 * before this receiver leaves it at 0, and the script then uses Android's own lock where there is one. It does the same
 * when Android turns this lock off, as it does for an app idle in the background ("DISABLED" in dumpsys power).
 */
class UsbWakeReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != ACTION) return
        if (intent.getBooleanExtra(EXTRA_HOLD, false)) hold(context) else release()
        if (isOrderedBroadcast) resultCode = RESULT_DONE // "am broadcast" sends it ordered and prints the result
    }

    companion object {
        const val ACTION = "net.oxog.phonebox.deskpanel.USB_RECONNECT_WAKE"
        const val EXTRA_HOLD = "hold"
        /** What the script looks for in the output of "am broadcast". */
        const val RESULT_DONE = 1
        /** Longer than the script's longest step without an ask (a replug: about 30 s). */
        const val TIMEOUT_MS = 60_000L

        private var lock: PowerManager.WakeLock? = null

        @Synchronized
        private fun hold(context: Context) {
            val l = lock ?: (context.applicationContext.getSystemService(Context.POWER_SERVICE) as PowerManager)
                .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "PhoneBox:usb-reconnect")
                .apply { setReferenceCounted(false) }
                .also { lock = it }
            l.acquire(TIMEOUT_MS) // not reference counted: each ask starts the timeout again
        }

        @Synchronized
        private fun release() {
            lock?.takeIf { it.isHeld }?.release()
        }

        @Synchronized
        internal fun isHeld(): Boolean = lock?.isHeld == true
    }
}
