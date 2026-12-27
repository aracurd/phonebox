package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.util.concurrent.ExecutorService

/** Every background executor owned by [MainActivity] must be shut down in onDestroy. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainActivityChatLifecycleTest {
    @Test
    fun onDestroyShutsDownChatExecutor() {
        val controller = Robolectric.buildActivity(MainActivity::class.java).create().resume()
        val activity = controller.get()
        val chatField = MainActivity::class.java.getDeclaredField("chatExecutor").apply { isAccessible = true }
        val chatExec = chatField.get(activity) as ExecutorService
        assertFalse(chatExec.isShutdown)
        controller.pause().destroy()
        assertTrue("chatExecutor must be shut down in onDestroy", chatExec.isShutdown)
    }
}
