package net.oxog.phonebox.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test

class OtherPcsScheduleTest {
    @Test
    fun theOtherComputersAreAskedOneAtATimeInTurn() {
        val s = OtherPcsSchedule()
        val ids = listOf("a", "b", "c")
        assertEquals(listOf("a", "b", "c", "a"), (0 until 4).map { s.pick(ids, 0) })
        assertNull(s.pick(emptyList(), 0))
    }

    @Test
    fun aComputerThatCantBeReachedBacksOffLongerEachTimeUpToFiveMinutes() {
        assertEquals(listOf(30_000L, 60_000L, 120_000L, 240_000L, 300_000L, 300_000L), (1..6).map { OtherPcsSchedule.backOffMs(it) })
        val s = OtherPcsSchedule()
        val ids = listOf("a", "b")
        assertEquals("a", s.pick(ids, 0))
        s.missed("a", 0)
        assertEquals("b", s.pick(ids, 15_000))
        assertEquals("b", s.pick(ids, 29_999)) // a still waits
        assertEquals("a", s.pick(ids, 30_000))
        s.missed("a", 30_000)
        s.missed("b", 30_000)
        assertNull(s.pick(ids, 59_999)) // nobody to ask: no request at all
        assertEquals("b", s.pick(ids, 60_000))
        s.answered("a")
        assertEquals("a", s.pick(ids, 60_001)) // an answer ends the back-off
    }

    @Test
    fun theAnswerReachesThePanelWithTheBannersFieldsOnly() {
        val body = """{"count":2,"items":[
            {"id":"a1","source":"Claude Code","project":"app","tool":"Run a command","kind":"permission","machine":null,"expiresAt":123,"detail":"rm -rf /"},
            {"id":"","tool":"no id"}],"extra":"x"}"""
        val json = OtherPcsSchedule.forPanel("pin", "Ubuntu\u0007 PC", body)!!
        assertEquals("pin", json.getString("pc"))
        assertEquals("Ubuntu PC", json.getString("name"))
        assertEquals(2, json.getInt("count"))
        val items = json.getJSONArray("items")
        assertEquals(1, items.length())
        val a = items.getJSONObject(0)
        assertEquals(setOf("id", "source", "project", "tool", "kind", "machine", "expiresAt"), a.keys().asSequence().toSet())
        assertEquals("", a.getString("machine"))
        assertEquals(123L, a.getLong("expiresAt"))
        assertFalse(json.toString().contains("rm -rf"))
        assertNull(OtherPcsSchedule.forPanel("pin", "x", "<html>"))
    }

    @Test
    fun aRestartedPollWaitsOutTheRestOfTheFifteenSeconds() {
        assertEquals(0L, OtherPcsSchedule.firstDelayMs(null, 1_000))
        assertEquals(15_000L - 50, OtherPcsSchedule.firstDelayMs(1_000, 1_050)) // paused and resumed 50 ms later
        assertEquals(0L, OtherPcsSchedule.firstDelayMs(1_000, 20_000))
    }

    @Test
    fun eachComputersExpiryIsMovedOntoThePhonesClock() {
        val agentNow = OtherPcsSchedule.agentNowFrom("Mon, 21 Dec 2026 14:00:00 GMT")!!
        assertEquals(1797861600000L, agentNow)
        val body = """{"count":1,"items":[{"id":"a","expiresAt":${agentNow + 60_000}}]}"""
        // this phone's clock is two minutes fast: the card still has its minute on the phone's clock
        val phoneNow = agentNow + 120_000
        val item = OtherPcsSchedule.forPanel("pin", "x", body, agentNow, phoneNow)!!.getJSONArray("items").getJSONObject(0)
        assertEquals(phoneNow + 60_000, item.getLong("expiresAt"))
        assertNull(OtherPcsSchedule.agentNowFrom(null))
        assertNull(OtherPcsSchedule.agentNowFrom("yesterday"))
    }

    @Test
    fun theCountIsTheComputersOwnWhenMoreCardsWaitThanArePassedOn() {
        val items = (1..60).joinToString(",") { """{"id":"c$it","tool":"Run a command"}""" }
        val json = OtherPcsSchedule.forPanel("pin", "x", """{"count":60,"items":[$items]}""")!!
        assertEquals(60, json.getInt("count"))
        assertEquals(50, json.getJSONArray("items").length())
    }

    @Test
    fun theCardsPastTheFiftyArePassedOnByTheirExpiryOnThePhonesClock() {
        val items = (1..52).joinToString(",") { """{"id":"c$it","expiresAt":${1_000_000L + it}}""" }
        val json = OtherPcsSchedule.forPanel("pin", "x", """{"count":52,"items":[$items]}""", 1_000_000L, 1_000_500L)!!
        val hidden = json.getJSONArray("hidden")
        assertEquals(2, hidden.length())
        assertEquals(1_000_551L, hidden.getLong(0)) // the 51st card, moved half a second later with the phone's clock
        assertEquals(1_000_552L, hidden.getLong(1))
        assertEquals(0, OtherPcsSchedule.forPanel("pin", "x", """{"count":1,"items":[{"id":"a"}]}""")!!.getJSONArray("hidden").length())
    }

    @Test
    fun aWholeAnswerIsReadAndAnOversizedOneIsNoAnswer() {
        val big = "x".repeat(70_000)
        assertEquals(big, OtherPcsSchedule.readBounded(big.byteInputStream()))
        assertNull(OtherPcsSchedule.readBounded(ByteArray(OtherPcsSchedule.MAX_BODY_BYTES + 1).inputStream()))
    }
}
