package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TrackpadQueueTest {
    private fun kept(vararg types: String) =
        AgentLink.releasesOnly(types.map { AgentLink.TrackpadEvent(it, 0f, 0f, 0f) }).map { it.type }

    @Test
    fun onlyAButtonAlreadyPressedIsLetGoOfAfterTheViewCloses() {
        assertEquals(emptyList<String>(), kept("moveto", "click", "scroll"))
        assertEquals(emptyList<String>(), kept("moveto", "mousedown", "moveto", "mouseup"))
        assertEquals(listOf("mouseup"), kept("moveto", "mouseup"))
        assertEquals(listOf("mouseup"), kept("mouseup", "mousedown", "mouseup"))
    }

    @Test
    fun aPlayerThatKeepsTheSurfaceIsInTheWayOfEveryLaterOne() {
        val first = SurfaceTurn(null)
        val second = SurfaceTurn(first)
        assertFalse(second.await(10))
        second.end() // gave up
        val third = SurfaceTurn(second)
        assertFalse(third.await(10))
        first.end()
        assertTrue(third.await(10))
    }
}
