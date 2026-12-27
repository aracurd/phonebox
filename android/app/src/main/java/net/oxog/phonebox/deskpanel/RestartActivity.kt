package net.oxog.phonebox.deskpanel

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.os.Process

/**
 * Starts the app in a new process ([GraphicsLoss]). It runs in a process of its own (android:process in the manifest): an app
 * that ends itself right after starting its own activity can take that start down with it. Nothing outside the app can open it.
 */
class RestartActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val old = intent.getIntExtra(OLD_PID, 0)
        if (old > 0 && old != Process.myPid()) Process.killProcess(old)
        startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_CLEAR_TASK))
        finish()
    }

    companion object {
        private const val OLD_PID = "old-pid"

        fun intent(context: Context): Intent = Intent(context, RestartActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra(OLD_PID, Process.myPid())
    }
}
