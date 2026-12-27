package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

/** A WebView that lost the graphics chip: the panel starts again only when the log and the window agree. */
class GraphicsLossTest {
    @get:Rule val folder = TemporaryFolder()

    private val lost = "E chromium: [ERROR:gpu/command_buffer/service/shared_context_state.cc:1391] SharedContextState context lost via Skia."
    private var clock = 1_000L
    private var flat = true
    private var looks = 0
    private val restarts = ArrayList<List<String>>()
    private val watch = GraphicsLoss({ clock }, { looks++; flat }, { restarts.add(it) })

    /** Losses as the Pixel 6 logged them: about one every 80 ms, with other lines between them. */
    private fun failFor(ms: Long) {
        val end = clock + ms
        while (clock < end) { clock += 80; watch.line("I chromium: Failed vulkan call. Error: -4"); watch.line(lost) }
    }

    @Test fun aBlankPanelThatKeepsLosingTheChipRestarts() {
        failFor(3_000)
        assertTrue("one look is not enough", restarts.isEmpty())
        failFor(5_000)
        assertEquals(1, restarts.size)
    }

    @Test fun aPanelThatStillDrawsNeverRestarts() {
        flat = false
        failFor(120_000)
        assertTrue(restarts.isEmpty())
        assertTrue("the window is not copied all the time: $looks", looks <= 5)
    }

    @Test fun aFlatScreenWithoutLossesIsNeverLookedAt() {
        repeat(5_000) { clock += 80; watch.line("I chromium: something else") }
        assertEquals(0, looks)
    }

    @Test fun lossesFarApartAreNotAFailure() {
        repeat(500) { clock += 1_000; watch.line(lost) }
        assertEquals(0, looks)
    }

    @Test fun aFailureThatEndsAfterTheFirstLookDoesNotRestart() {
        failFor(2_000)
        assertEquals(1, looks)
        clock += 60_000
        repeat(10) { clock += 80; watch.line(lost) }
        assertTrue(restarts.isEmpty())
    }

    @Test fun aRestartThatAndroidRefusedIsAskedAgainLater() {
        failFor(10_000)
        assertEquals(1, restarts.size)
        failFor(20_000)
        assertEquals("not at once", 1, restarts.size)
        failFor(20_000)
        assertEquals(2, restarts.size)
    }

    @Test fun theTraceHoldsWhatCameBeforeTheFirstLoss() {
        repeat(200) { watch.line("line $it") }
        watch.line("W mali: the cause")
        failFor(10_000)
        val trace = restarts.single()
        assertEquals("line 142", trace.first())
        assertEquals("W mali: the cause", trace[GraphicsLoss.LINES_BEFORE - 2])
        assertEquals(GraphicsLoss.LINES_BEFORE + GraphicsLoss.LINES_AFTER, trace.size)
    }

    @Test fun restartsAreLimited() {
        val gap = GraphicsLoss.RESTART_GAP_MS
        assertTrue(GraphicsLoss.mayRestart(0, 5))
        assertFalse(GraphicsLoss.mayRestart(1_000, 1_000 + gap - 1))
        assertTrue(GraphicsLoss.mayRestart(1_000, 1_000 + gap))
        assertTrue("a clock set back", GraphicsLoss.mayRestart(9_000, 1_000))
    }

    @Test fun oneOtherPixelIsNotFlat() {
        assertTrue(GraphicsLoss.oneColour(IntArray(100) { -1 }))
        assertFalse(GraphicsLoss.oneColour(IntArray(100) { if (it == 99) 0 else -1 }))
        assertFalse(GraphicsLoss.oneColour(IntArray(0)))
    }

    @Test fun onlyTheNewestTracesAreKept() {
        val other = folder.newFile("other.txt")
        (1L..8L).forEach { GraphicsLoss.save(folder.root, it, "header", listOf("a", "b")) }
        assertEquals((4L..8L).map { "graphics-lost-$it.txt" }.toSet() + "other.txt", folder.root.list()!!.toSet())
        assertTrue(other.exists())
        assertEquals("header\n\na\nb\n", folder.root.resolve("graphics-lost-8.txt").readText())
    }
}
