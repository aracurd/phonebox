package net.oxog.phonebox.deskpanel

import org.json.JSONObject

/** The screen view's Paste: the phone's text for the computer, sent by the app because a WebView keeps a request's body to itself. */
internal object ClipboardPaste {
    const val MAX_TEXT = 100_000 // Dictation.MaxClipboard

    fun accepted(requestId: Int, pathAndQuery: String, text: String): Boolean =
        requestId > 0 && pathAndQuery.startsWith("/api/dictate/clipboard?") && text.length in 1..MAX_TEXT

    fun requestBody(text: String): ByteArray = JSONObject().put("text", text).toString().toByteArray(Charsets.UTF_8)

    fun resultScript(requestId: Int, status: Int, body: String): String =
        "window.onClipboardPosted && window.onClipboardPosted($requestId, $status, ${JSONObject.quote(body)})"
}
