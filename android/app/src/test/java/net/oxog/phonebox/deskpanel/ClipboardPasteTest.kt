package net.oxog.phonebox.deskpanel

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ClipboardPasteTest {
    @Test
    fun onlyTheClipboardRouteAndATextOfAllowedLengthAreAccepted() {
        val path = "/api/dictate/clipboard?widget=p%2Fs"
        assertTrue(ClipboardPaste.accepted(1, path, "x"))
        assertFalse(ClipboardPaste.accepted(0, path, "x"))
        assertFalse(ClipboardPaste.accepted(1, "/api/dictate?widget=p%2Fs", "x"))
        assertFalse(ClipboardPaste.accepted(1, path, ""))
        assertFalse(ClipboardPaste.accepted(1, path, "x".repeat(ClipboardPaste.MAX_TEXT + 1)))
    }

    @Test
    fun theTextReachesTheAgentAsItIs() {
        val text = "line one\nline \"two\" \uD83D\uDE00"
        assertEquals(text, JSONObject(String(ClipboardPaste.requestBody(text), Charsets.UTF_8)).getString("text"))
    }

    @Test
    fun theAnswerIsAQuotedStringInTheScript() {
        val script = ClipboardPaste.resultScript(7, 403, "{\"error\":\"no\"}")
        assertTrue(script.endsWith("window.onClipboardPosted(7, 403, \"{\\\"error\\\":\\\"no\\\"}\")"))
    }
}
