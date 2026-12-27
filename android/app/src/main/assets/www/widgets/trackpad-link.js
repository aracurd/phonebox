import { bridge } from '../main.js';

// How mouse moves and clicks reach the computer (TrackpadHandler.cs): in the Android app through its own socket (the
// bridge), elsewhere a WebSocket to the agent, and a POST while that socket is down. The Trackpad widget and the Camera
// widget's control of the screen share it.
export function trackpadLink() {
  let ws = null, closed = false, retry = null;
  const url = () => {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    if (location.host && !location.host.includes('androidplatform.net')) return `${proto}//${location.host}/api/trackpad`;
    return 'ws://127.0.0.1:8765/api/trackpad';
  };
  const connect = () => {
    if (closed || (bridge && typeof bridge.trackpad === 'function')) return;
    try {
      ws = new WebSocket(url());
      ws.onclose = () => { if (!closed) retry = setTimeout(connect, 2000); };
      ws.onerror = () => { try { ws.close(); } catch (_) {} };
    } catch (_) {
      if (!closed) retry = setTimeout(connect, 2000);
    }
  };
  connect();
  // POSTs go one at a time and the socket waits for them: a click must never reach the computer before the move it
  // follows. Moves waiting their turn are merged, so a slow link doesn't build up a backlog
  const queue = [];
  let draining = false;
  const open = () => ws && ws.readyState === WebSocket.OPEN;
  const drain = async () => {
    if (draining) return;
    draining = true;
    while (queue.length) {
      const msg = queue.shift();
      if (open()) { ws.send(JSON.stringify(msg)); continue; }
      try {
        await fetch('/api/trackpad', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(msg),
          cache: 'no-store'
        });
      } catch (_) {}
    }
    draining = false;
  };
  return {
    send(msg) {
      if (closed) return;
      if (bridge && typeof bridge.trackpad === 'function') {
        bridge.trackpad(msg.type || '', msg.dx || 0, msg.dy || 0, msg.delta ?? msg.dy ?? 0);
        return;
      }
      if (!draining && !queue.length && open()) { ws.send(JSON.stringify(msg)); return; }
      const last = queue[queue.length - 1];
      if (last?.type === 'moveto' && msg.type === 'moveto') queue[queue.length - 1] = msg;
      else if (last?.type === 'move' && msg.type === 'move') queue[queue.length - 1] = { ...last, dx: (last.dx || 0) + (msg.dx || 0), dy: (last.dy || 0) + (msg.dy || 0) };
      else queue.push(msg);
      drain();
    },
    close() {
      closed = true;
      bridge?.trackpadDrop?.();
      // what was still waiting must not click on a computer nobody is looking at any more; only a button already
      // pressed there is still let go of
      let down = false;
      const letGo = queue.filter(({ type }) => { if (type === 'mousedown') down = true; if (type !== 'mouseup') return false; const held = !down; down = false; return held; });
      queue.splice(0, queue.length, ...letGo);
      if (retry) clearTimeout(retry);
      if (ws) { try { ws.close(); } catch (_) {} ws = null; }
    },
  };
}
