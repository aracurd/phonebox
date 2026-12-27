// The approval race, the fail-open paths and the card bookkeeping, against a stand-in PhoneBox agent.
// Run: node --test test/bridge.test.mjs

import assert from 'node:assert/strict'
import http from 'node:http'
import { mkdtemp, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import test, { after, before } from 'node:test'
import { apply } from '../index.js'

/** What the stand-in agent does with the next PermissionRequest. */
const agent = { mode: 'allow', phoneDelayMs: 0 }
/** Every PermissionRequest body the stand-in agent received, in order. */
const posted = []
/** Every approval id the bridge asked the agent to withdraw, in order. */
const withdrawn = []

const OUTCOMES = ['allowed-once', 'rejected', 'cancelled', 'unavailable']

let server
let url
let deadUrl

before(async () => {
  server = http.createServer(async (req, res) => {
    res.on('error', () => {}) // an aborted client is expected in the cancellation test
    if (req.method === 'DELETE' && req.url.startsWith('/api/hooks/dsh/approval/')) {
      withdrawn.push(decodeURIComponent(new URL(req.url, 'http://localhost').pathname.split('/').pop()))
      res.writeHead(200).end()
      return
    }
    if (req.method === 'POST' && req.url === '/api/hooks/dsh/permission') {
      let body = ''
      for await (const chunk of req) body += chunk
      posted.push(JSON.parse(body))
      if (agent.mode === 'reset') { req.socket.destroy(); return } // a socket that dies without an answer
      if (agent.phoneDelayMs) await new Promise(resolve => setTimeout(resolve, agent.phoneDelayMs))
      if (agent.mode === 'empty') { res.writeHead(200).end(); return }
      res.writeHead(200, { 'content-type': 'application/json' })
      res.end(JSON.stringify({ hookSpecificOutput: { decision: { behavior: agent.mode } } }))
      return
    }
   res.writeHead(404).end()
  })
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve))
  url = `http://127.0.0.1:${server.address().port}`

  // A port that is certainly closed: bind one, keep the number, close it. Connecting to it fails immediately.
  const probe = http.createServer(() => {})
  await new Promise(resolve => probe.listen(0, '127.0.0.1', resolve))
  deadUrl = `http://127.0.0.1:${probe.address().port}`
  await new Promise(resolve => probe.close(resolve))
})

after(() => { server.close() })

/** The parts of a DSH plugin context this bundle uses. */
function fakeCtx() {
  const listeners = []
  const tools = new Map()
  return {
    on(_event, fn) { listeners.push(fn); return () => listeners.splice(listeners.indexOf(fn), 1) },
    effect(fn) { fn(); return () => {} },
    tools: { register(def) { tools.set(def.name, def); return () => tools.delete(def.name) } },
    listeners,
    tools_: tools,
  }
}

/**
 * Run one approval through the bundle the way the host does: our answerer first, the computer's answerer behind it.
 * `guiDecision` is what the operator answers on the computer; `guiDelayMs` is when. `scope` is the waterfall's `this`
 * (the scoped Agent), which is where the session's working directory comes from.
 */
async function ask(ctx, req, guiDecision, guiDelayMs = 0, scope = undefined) {
  assert.equal(ctx.listeners.length, 1, 'the bundle registers exactly one answerer')
  const seen = { guiCalled: false, guiSignal: null, guiSignalAborted: false }
  const next = () => {
    seen.guiCalled = true
    seen.guiSignal = req.signal
    req.signal?.addEventListener('abort', () => { seen.guiSignalAborted = true })
    if (guiDelayMs >= 100000) return new Promise(() => {}) // the operator never answers
    return new Promise(resolve => setTimeout(() => resolve(guiDecision), guiDelayMs))
  }
  const result = await ctx.listeners[0].call(scope, req, next)
  return { result, ...seen }
}

/** One approval request as DSH builds it: tool name, reason, live signal, no arguments. */
function request(overrides = {}) {
  return { toolName: 'Bash', callId: 'call-1', reason: 'This command deletes files outside the workspace.', signal: undefined, ...overrides }
}

test('the phone answers first and the computer card is cancelled', async () => {
  agent.mode = 'allow'
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  const { result, guiCalled, guiSignalAborted } = await ask(ctx, request(), 'unavailable', 300)

  assert.equal(result, 'allowed-once')
  assert.ok(guiCalled, 'the computer card is shown at the same time')
  assert.ok(guiSignalAborted, 'a phone win aborts the derived signal, which removes the computer card')
})

test('the request carries the tool and the reason, and nothing else', async () => {
  agent.mode = 'allow'
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  posted.length = 0
  await ask(ctx, request(), 'unavailable', 300)
  const body = posted.at(-1)
  assert.equal(body.hook_event_name, 'PermissionRequest')
  assert.equal(typeof body.approval_id, 'string')
  assert.equal(body.tool_name, 'Bash')
  assert.deepEqual(body.tool_input, { description: 'This command deletes files outside the workspace.' })
  assert.equal(body.session_id, 'call-1')

  posted.length = 0
  await ask(ctx, request({ reason: undefined }), 'unavailable', 300)
  assert.ok(!('tool_input' in posted.at(-1)), 'no reason, no empty tool_input object on the card')
})

test('the card carries no project, because the seam names no workspace', async () => {
  agent.mode = 'allow'
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  // DSH's approval seam has no tool arguments and no session workspace, and the host process cwd is not where the
  // command runs: the card shows no project rather than a wrong one. A `this` the host might bind changes nothing.
  posted.length = 0
  await ask(ctx, request(), 'unavailable', 300, { session: { header: { cwd: '/work/proj' } } })
  assert.ok(!('cwd' in posted.at(-1)), JSON.stringify(posted.at(-1)))
})

test('the computer answers first and the phone card is withdrawn by id', async () => {
  agent.mode = 'allow'
  agent.phoneDelayMs = 300
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  posted.length = 0
  withdrawn.length = 0
  const { result } = await ask(ctx, request(), 'rejected', 60)
  assert.equal(result, 'rejected')

  await new Promise(resolve => setTimeout(resolve, 200))
  assert.equal(posted.length, 1, 'the phone was offered the same prompt')
  assert.deepEqual(withdrawn, [posted[0].approval_id], 'and that exact card was withdrawn')
})

test('a denial on the phone becomes rejected in DSH', async () => {
  agent.mode = 'deny'
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  const { result } = await ask(ctx, request(), 'unavailable', 300)
  assert.equal(result, 'rejected')
})

test('a phone that shows no card leaves the decision to the computer', async () => {
  agent.mode = 'empty'
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  const { result } = await ask(ctx, request(), 'allowed-once', 50)
  assert.equal(result, 'allowed-once')
})

test('dualPrompt: false asks the phone nothing and hands the signal back', async () => {
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, dualPrompt: false })

  posted.length = 0
  const req = request()
  const { result } = await ask(ctx, req, 'allowed-once', 0)
  assert.equal(result, 'allowed-once')
  assert.equal(posted.length, 0, 'no phone card in single-surface mode')
  assert.equal(req.signal, undefined, 'the derived signal does not outlive the request')
})

test('an unreachable phone leaves the question to the computer, with one warning', async (t) => {
  const warn = t.mock.method(console, 'warn')
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: deadUrl, answerTools: [] })

  // The regression this suite exists for: with PhoneBox closed, the answerer used to throw, and the approval seam
  // turns a throwing answerer into the fail-closed 'unavailable', which denies the call without asking anyone.
  const first = await ask(ctx, request(), 'allowed-once', 80)
  assert.equal(first.result, 'allowed-once', 'the operator decision reaches the tool call')
  assert.ok(first.guiCalled, 'the computer card is still there')

  assert.equal(warn.mock.callCount(), 1, 'one warning per outage, not one per approval')
  assert.match(String(warn.mock.calls[0].arguments[0]), new RegExp(deadUrl.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')))
  assert.match(String(warn.mock.calls[0].arguments[0]), /unreachable/)

  // Still inside the cooldown: the phone leg is skipped, so even a second approval never dials it.
  const second = await ask(ctx, request(), 'rejected', 40)
  assert.equal(second.result, 'rejected')
  assert.equal(warn.mock.callCount(), 1, 'no second warning while the outage lasts')
})

test('a dropped connection trips the breaker instead of failing the call', async (t) => {
  t.mock.method(console, 'warn')
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  agent.mode = 'reset'
  agent.phoneDelayMs = 0
  posted.length = 0

  const first = await ask(ctx, request(), 'allowed-once', 100)
  assert.equal(first.result, 'allowed-once', 'a socket that dies mid-request is no answer, not a failure')
  assert.equal(posted.length, 1, 'the phone was tried once')

  const second = await ask(ctx, request(), 'allowed-once', 40)
  assert.equal(second.result, 'allowed-once')
  assert.equal(posted.length, 1, 'the breaker is open, so the phone is skipped')
})

test('a cancelled tool call settles as cancelled and clears both cards', async () => {
  agent.mode = 'allow'
  agent.phoneDelayMs = 200
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [], timeoutMs: 5000 })

  const abort = new AbortController()
  const req = request({ signal: abort.signal })
  posted.length = 0
  withdrawn.length = 0

  const pending = ask(ctx, req, 'allowed-once', 100000) // the computer never answers
  setTimeout(() => abort.abort(), 60)
  const { result, guiSignalAborted } = await pending

  assert.equal(result, 'cancelled', 'cancellation is not a fail-closed denial')
  assert.ok(guiSignalAborted, 'the computer card is cancelled')

  await new Promise(resolve => setTimeout(resolve, 250))
  assert.equal(posted.length, 1)
  assert.deepEqual(withdrawn, [posted[0].approval_id], 'the phone card can no longer decide, so it goes')
})

test('a throwing computer-side answerer leaves the request unavailable without a phone decision', async () => {
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: deadUrl, answerTools: [] })

  const result = await ctx.listeners[0](request(), () => Promise.reject(new Error('the GUI answerer broke')))
  assert.equal(result, 'unavailable', `got ${String(result)}`)
})

test('the approval seam containment never turns a phone outage into unavailable', async () => {
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: deadUrl, answerTools: [] })

  // What @deepseek-ai/dsh-user-approval does with any answerer's return: a throw becomes the fail-closed outcome.
  const outcome = await Promise.resolve()
    .then(() => ctx.listeners[0](request(), () => new Promise(resolve => setTimeout(() => resolve('allowed-once'), 50))))
    .then(value => (OUTCOMES.includes(value) ? value : 'unavailable'), () => 'unavailable')

  assert.equal(outcome, 'allowed-once')
})
test('a computer with no answerer still lets the phone decide', async () => {
  // DSH resolves a request to `unavailable` when no computer answerer claimed it (headless, or one that threw). That is
  // not a decision: without waiting for the phone, a phone-only deployment could never approve anything.
  agent.mode = 'allow'
  agent.phoneDelayMs = 150
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })
  posted.length = 0
  withdrawn.length = 0

  const { result } = await ask(ctx, request(), 'unavailable', 0)
  assert.equal(result, 'allowed-once')
  assert.equal(withdrawn.length, 0, 'the computer never decided, so the phone card stays')
})

test('neither surface answering leaves DSH its own answerers', async () => {
  agent.mode = 'empty' // the phone has no card to show or no answer to give
  agent.phoneDelayMs = 0
  const ctx = fakeCtx()
  apply(ctx, { phoneboxUrl: url, answerTools: [] })

  const { result } = await ask(ctx, request(), 'unavailable', 0)
  assert.equal(result, 'unavailable')
})

test('the bridge follows a changed discovery-file address and sends no runtime report', async () => {
  const dir = await mkdtemp(join(tmpdir(), 'phonebox-bridge-'))
  const endpointFile = join(dir, 'dsh-bridge.json')
  await writeFile(endpointFile, JSON.stringify({ url }))
  const ctx = fakeCtx()
  apply(ctx, { endpointFile })

  posted.length = 0
  agent.mode = 'allow'
  agent.phoneDelayMs = 300
  await ask(ctx, request(), 'unavailable', 100)
  assert.equal(posted.length, 1, 'the approval follows the address in the discovery file')
  assert.equal('runtime' in posted.at(-1), false, 'the approval does not attach runtime metadata')

  // A port change only rewrites the discovery file: the next approval must use the new address.
  await writeFile(endpointFile, JSON.stringify({ url: deadUrl }))
  posted.length = 0
  const { result } = await ask(ctx, request(), 'allowed-once', 200)
  assert.equal(result, 'allowed-once')
  assert.equal(posted.length, 0, 'the old address is not called again after the discovery file changes')
})

test('an already-aborted signal settles as cancelled without prompting either surface', async () => {
  for (const dualPrompt of [false, true]) {
    posted.length = 0
    const ctx = fakeCtx()
    apply(ctx, { phoneboxUrl: url, dualPrompt })
    const abort = new AbortController()
    abort.abort()
    const req = request({ signal: abort.signal })
    const { result, guiCalled } = await ask(ctx, req, 'allowed-once', 0)
    assert.equal(result, 'cancelled')
    assert.equal(guiCalled, false)
    assert.equal(posted.length, 0)
    assert.equal(req.signal, abort.signal)
  }
})
