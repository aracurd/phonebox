// Spoken notifications (POST /api/notify): "audio" names a voice clip a program on the computer made, "speak" is read by
// the phone's own text-to-speech, also when the clip can't be played. One voice at a time: the newest wins. Nothing speaks
// until Settings › General › Display › Let notifications speak (display.notifySpeak) is on.
import { API, PANEL_HEADERS, PREVIEW, bridge, cfg, idle, nightOn, playBuffer, soundContext } from './main.js';
import { dictationSessions } from './widgets/dictation-session.js';
import { haVoiceSpeaking } from './widgets/ha-voice.js';

const CLIP_ID = /^[0-9a-f]{32}$/i;
const CLIP_TIMEOUT_MS = 15_000; // a clip is up to 8 MB and may come through a slow Tailscale relay
const MAX_TEXT = 4000;          // what the app's text-to-speech takes

let turn = 0;         // changes with every new voice and every stop, so a clip still loading knows it is no longer wanted
let source = null;    // the clip playing now
let onPhone = false;  // the phone's text-to-speech was last started from here

// Switched off, nobody listens, or somebody else talks: an open microphone would hear the voice and type it on the
// computer, and the Home Assistant widget's answer uses the same text-to-speech engine.
const quiet = () => cfg.display?.notifySpeak !== true || PREVIEW || !!nightOn || idle() || dictationSessions.size > 0 || haVoiceSpeaking();

export function stopNotifyVoice() {
  turn++;
  const playing = source;
  source = null;
  if (playing) { try { playing.stop(); } catch (_) {} }
  if (onPhone && !haVoiceSpeaking()) { try { bridge.stopHaVoice(); } catch (_) {} }
  onPhone = false;
}

async function loadClip(id) {
  const ctx = soundContext();
  if (!ctx) throw new Error('no Web Audio');
  const ctl = new AbortController();
  const timer = setTimeout(() => ctl.abort(), CLIP_TIMEOUT_MS);
  try {
    const r = await fetch(`${API}/voice/${id}`, { signal: ctl.signal,
      headers: { ...PANEL_HEADERS, 'X-PhoneBox-Timeout': String(CLIP_TIMEOUT_MS) } }); // else the app gives up after 4 s
    if (!r.ok) throw new Error('HTTP ' + r.status);
    return await ctx.decodeAudioData(await r.arrayBuffer());
  } finally { clearTimeout(timer); }
}

/** Speaks a notification that asks for it. Call it before the notification wakes the night screen: that one stays silent. */
export async function notifyVoice(d) {
  if (d.stopSpeaking === true) { stopNotifyVoice(); return; }
  const clip = typeof d.audio === 'string' && CLIP_ID.test(d.audio) ? d.audio : '';
  const said = d.speak === true ? d.text || d.title : d.speak;
  const text = typeof said === 'string' ? said.trim().slice(0, MAX_TEXT) : '';
  if ((!clip && !text) || quiet()) return;
  stopNotifyVoice();
  const mine = turn;
  const say = () => {
    if (mine !== turn || quiet() || !text || !bridge?.speakNotification) return;
    try { onPhone = bridge.speakNotification(text, typeof d.lang === 'string' ? d.lang.trim() : '') === true; } catch (_) {}
  };
  if (clip) {
    const buf = await loadClip(clip).catch(() => null);
    if (mine !== turn || quiet()) return;
    if (buf) {
      playBuffer(buf, cfg.display?.finishSoundVolume ?? 70, (src) => {
        // the output can take seconds to wake: by then this clip may have been stopped or replaced
        if (mine !== turn || quiet()) return false;
        source = src;
        src.onended = () => { if (source === src) source = null; };
        return true;
      }, say); // the output did not wake
      return;
    }
  }
  say();
}
