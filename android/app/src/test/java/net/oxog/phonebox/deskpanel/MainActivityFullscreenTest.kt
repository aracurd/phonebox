package net.oxog.phonebox.deskpanel

import android.content.pm.ActivityInfo
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebChromeClient
import android.webkit.WebView
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotSame
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.android.controller.ActivityController
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainActivityFullscreenTest {
    private class Hidden : WebChromeClient.CustomViewCallback {
        var count = 0
        override fun onCustomViewHidden() { count++ }
    }

    private fun withPanel(check: (ActivityController<MainActivity>, MainActivity, ViewGroup, WebView) -> Unit) {
        val controller = Robolectric.buildActivity(MainActivity::class.java).setup()
        try {
            val activity = controller.get()
            val content = activity.findViewById<ViewGroup>(android.R.id.content)
            check(controller, activity, content, content.getChildAt(0) as WebView)
        } finally {
            controller.pause().stop().destroy()
        }
    }

    @Test
    fun backClosesTheVideoBeforeNavigatingThePanel() = withPanel { _, activity, content, web ->
        val client = web.webChromeClient!!
        val video = View(activity)
        val hidden = Hidden()
        activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_USER_PORTRAIT
        val orientation = activity.requestedOrientation
        val flag = WindowManager.LayoutParams.FLAG_FULLSCREEN
        activity.window.clearFlags(flag)
        val accessibility = web.importantForAccessibility
        client.onShowCustomView(video, hidden)
        val overlay = content.getChildAt(1) as ViewGroup
        assertSame(web, content.getChildAt(0))
        assertSame(video, overlay.getChildAt(0))
        assertEquals(ViewGroup.LayoutParams.MATCH_PARENT, overlay.layoutParams.width)
        assertEquals(ViewGroup.LayoutParams.MATCH_PARENT, overlay.layoutParams.height)
        assertTrue(activity.window.attributes.flags and flag != 0)
        assertEquals(orientation, activity.requestedOrientation)
        assertEquals(0, hidden.count)
        val previousScript = shadowOf(web).lastEvaluatedJavascript
        activity.onBackPressed()
        assertEquals(previousScript, shadowOf(web).lastEvaluatedJavascript)
        assertEquals(1, content.childCount)
        assertSame(web, content.getChildAt(0))
        assertNull(video.parent)
        assertEquals(accessibility, web.importantForAccessibility)
        assertEquals(0, activity.window.attributes.flags and flag)
        assertEquals(orientation, activity.requestedOrientation)
        assertEquals(1, hidden.count)
        client.onHideCustomView() // the callback can subsequently arrive from the player
        assertEquals(1, hidden.count)
        activity.onBackPressed()
        assertEquals("window.onAndroidBack && window.onAndroidBack()", shadowOf(web).lastEvaluatedJavascript)
    }

    @Test
    fun playerExitAndRepeatedRequestsDoNotLeaveAnOverlay() = withPanel { _, activity, content, web ->
        val client = web.webChromeClient!!
        val flag = WindowManager.LayoutParams.FLAG_FULLSCREEN
        activity.window.addFlags(flag)
        val first = View(activity)
        val hidden = Hidden()
        val rejected = Hidden()
        client.onShowCustomView(first, hidden)
        client.onShowCustomView(View(activity), rejected)
        assertEquals(1, rejected.count)
        assertSame(first, (content.getChildAt(1) as ViewGroup).getChildAt(0))
        client.onHideCustomView()
        client.onHideCustomView()
        assertEquals(0, hidden.count) // the player already exited; do not request another exit
        assertEquals(1, content.childCount)
        assertTrue(activity.window.attributes.flags and flag != 0)
        val next = View(activity)
        client.onShowCustomView(next, Hidden())
        assertSame(next, (content.getChildAt(1) as ViewGroup).getChildAt(0))
        client.onHideCustomView()
    }

    @Test
    fun pauseAndReloadReturnToThePanel() = withPanel { controller, activity, content, web ->
        val client = web.webChromeClient!!
        val paused = Hidden()
        client.onShowCustomView(View(activity), paused)
        controller.pause()
        assertEquals(1, paused.count)
        assertEquals(1, content.childCount)
        val background = Hidden()
        client.onShowCustomView(View(activity), background)
        assertEquals(1, background.count)
        assertEquals(1, content.childCount)
        controller.resume()
        val reloaded = Hidden()
        client.onShowCustomView(View(activity), reloaded)
        web.webViewClient.onPageStarted(web, "http://appassets.androidplatform.net/assets/www/index.html", null)
        assertEquals(1, reloaded.count)
        assertEquals(1, content.childCount)
    }

    @Test
    fun deadRendererDropsItsOverlayAndCannotAffectTheReplacement() = withPanel { _, activity, content, web ->
        val client = web.webChromeClient!!
        val hidden = Hidden()
        client.onShowCustomView(View(activity), hidden)
        val gone = object : RenderProcessGoneDetail() {
            override fun didCrash() = true
            override fun rendererPriorityAtExit() = 0
        }
        assertTrue(web.webViewClient.onRenderProcessGone(web, gone))
        assertEquals(1, content.childCount)
        val fresh = content.getChildAt(0) as WebView
        assertNotSame(web, fresh)
        val video = View(activity)
        fresh.webChromeClient!!.onShowCustomView(video, Hidden())
        client.onHideCustomView()
        val stale = Hidden()
        client.onShowCustomView(View(activity), stale)
        assertEquals(1, stale.count)
        assertSame(video, (content.getChildAt(1) as ViewGroup).getChildAt(0))
        fresh.webChromeClient!!.onHideCustomView()
        assertEquals(1, content.childCount)
    }
}
