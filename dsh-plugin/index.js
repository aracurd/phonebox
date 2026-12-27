/**
 * PhoneBox bridge for DeepSeek Harness.
 *
 * Registers an `approval/request` answerer that races two surfaces for one decision:
 *   - the computer's own DSH approval UI (the downstream GUI answerer, reached through `next()`), and
 *   - a paired PhoneBox phone (POST /api/hooks/dsh/permission, which shows an Allow / Deny card).
 * Whoever answers first wins; the loser's card is withdrawn so it does not linger.
 *
 * DSH's approval seam carries no tool arguments, so the phone card shows the tool and the reason DSH gives for asking.
 *
 * Failure policy: an unreachable phone means "the phone does not answer", never "the answerer failed".
 * `@deepseek-ai/dsh-user-approval` maps a throwing answerer to the fail-closed `unavailable` outcome, which denies the
 * tool call without asking the operator, so this answerer always settles with a vocabulary outcome and never leaves a
 * card behind on the surface that lost.
 */

import { randomUUID } from 'node:crypto'
import { readFileSync } from 'node:fs'
import { homedir } from 'node:os'
import { join } from 'node:path'

const DEFAULT_CONFIG = {
  // Empty = read the agent's dsh-bridge.json from the PhoneBox config folder before each request, so a changed
  // PhoneBox port keeps working. A non-empty value pins a fixed address (for development or another machine).
  phoneboxUrl: '',
  timeoutMs: 80000,
  answerTools: [],
  dualPrompt: true,
  unreachableCooldownMs: 30000,
}

const LOG_PREFIX = '[dsh-phonebox-bridge]'
const DEFAULT_URL = 'http://127.0.0.1:8765'

/** The agent's discovery file, matching AppPaths.ConfigDir on each operating system. */
function discoveryFile(cfg) {
  if (typeof cfg.endpointFile === 'string' && cfg.endpointFile.trim()) return cfg.endpointFile.trim()
  const home = homedir()
  let dir
  if (process.platform === 'win32') dir = join(process.env.APPDATA || join(home, 'AppData', 'Roaming'), 'PhoneBox')
  else if (process.platform === 'darwin') dir = join(home, 'Library', 'Application Support', 'PhoneBox')
  else dir = join(process.env.XDG_CONFIG_HOME || join(home, '.config'), 'PhoneBox')
  return join(dir, 'dsh-bridge.json')
}

/** Read only a loopback http URL from the discovery file; a malformed file falls back to the default. */
function discoveredBase(cfg) {
  try {
    const data = JSON.parse(readFileSync(discoveryFile(cfg), 'utf8'))
    const url = new URL(typeof data.url === 'string' ? data.url : `http://127.0.0.1:${data.port}`)
    if (url.protocol !== 'http:' || !['127.0.0.1', 'localhost'].includes(url.hostname)) return null
    return url.origin
  } catch { return null }
}

/** Empty/auto follows the discovery file; an explicit value keeps the old fixed-address behavior. */
function resolveBase(cfg) {
  const configured = String(cfg.phoneboxUrl ?? '').trim().replace(/\/$/, '')
  if (configured && configured !== 'auto') return configured
  return discoveredBase(cfg) || DEFAULT_URL
}

/** Only these tools are forwarded; an empty list forwards every tool. */
function shouldForward(toolName, answerTools) {
  if (!Array.isArray(answerTools) || answerTools.length === 0) return true
  return answerTools.includes(toolName)
}

const OUTCOMES = new Set(['allowed-once', 'rejected', 'cancelled', 'unavailable'])
const normalize = (v) => OUTCOMES.has(v) ? v : 'unavailable'

/** A short machine-readable cause for one log line; a rejected fetch hides the real reason in `cause`. */
function describeFailure(error) {
  if (error == null) return 'unknown'
  return String(error.cause?.code ?? error.cause?.message ?? error.code ?? error.message ?? error)
}

export function apply(ctx, config = {}) {
  const cfg = { ...DEFAULT_CONFIG, ...config }
  const cooldownMs = Number(cfg.unreachableCooldownMs) > 0 ? Number(cfg.unreachableCooldownMs) : 0

  ctx.effect(() => {
    // Phone reachability, owned by this plugin instance rather than module state. While the phone is known unreachable
    // the phone leg is bypassed, so a stopped PhoneBox costs one socket attempt per cooldown window instead of one per
    // approval; the computer UI alone decides, which is exactly `dualPrompt: false` behaviour for that window.
    let phoneDownUntil = 0
    let phoneDownLogged = false
    let phoneDownBase = ''

    const phoneReachable = (base) => {
      if (phoneDownBase && phoneDownBase !== base) { phoneDownUntil = 0; phoneDownLogged = false; phoneDownBase = '' }
      return Date.now() >= phoneDownUntil
    }

    const notePhoneUnreachable = (error, base) => {
      phoneDownBase = base
      phoneDownUntil = Date.now() + cooldownMs
      if (phoneDownLogged) return
      phoneDownLogged = true
      console.warn(
        `${LOG_PREFIX} PhoneBox at ${base} is unreachable (${describeFailure(error)}); `
        + `approvals fall back to the computer UI for the next ${cooldownMs}ms.`,
      )
    }

    const notePhoneAnswered = (base) => {
      if (phoneDownLogged) console.warn(`${LOG_PREFIX} PhoneBox at ${phoneDownBase || base} is reachable again.`)
      phoneDownUntil = 0
      phoneDownLogged = false
      phoneDownBase = ''
    }

    // prepend: the GUI bridge is a downstream listener that never calls next() on its own, so a listener registered
    // after it would never run. Sitting first lets us start the phone request and explicitly call next() to show the
    // computer card at the same time; whoever answers first wins.
    const off = ctx.on('approval/request', async (req, next) => {
      if (!shouldForward(req.toolName, cfg.answerTools)) return next()
      if (req.signal?.aborted) return 'cancelled'

      const base = resolveBase(cfg)
      const approvalId = randomUUID()
      const controller = new AbortController()
      const timer = setTimeout(() => controller.abort(), cfg.timeoutMs)
      const onAbort = () => controller.abort()
      req.signal?.addEventListener('abort', onAbort, { once: true })

      // The GUI bridge is a downstream listener. We swap in a derived signal so that, when the phone wins, aborting
      // it makes the Gateway send a cancel frame that removes the computer card. The waterfall passes the same req
      // object to every listener, so this must happen synchronously before next(). The original signal still aborts
      // our derived signal, so tool cancellation keeps working.
      const guiSignal = new AbortController()
      const originalSignal = req.signal
      const onOriginalAbort = () => guiSignal.abort()
      try {
        Object.defineProperty(req, 'signal', { value: guiSignal.signal, configurable: true, writable: true })
        originalSignal?.addEventListener('abort', onOriginalAbort, { once: true })
      } catch { /* a frozen req: the computer card just times out on a phone win, the decision is still correct */ }

      const gui = Promise.resolve().then(() => next())
      // The computer surface always produces an outcome: a GUI answerer that throws or returns something outside the
      // vocabulary must not turn into a host-level fail-closed `unavailable`, and must not reject this answerer.
      const guiOutcome = gui.then((v) => normalize(v), () => 'unavailable')

      // One card per surface: withdrawing twice (timeout and loser path both fire) is a no-op.
      let phoneAsked = false
      let withdrawn = false
      let onCancelAbort = null
      const withdrawPhoneCard = () => {
        if (!phoneAsked || withdrawn) return
        withdrawn = true
        void fetch(`${base}/api/hooks/dsh/approval/${encodeURIComponent(approvalId)}`, { method: 'DELETE' })
          .catch(() => { /* best effort: the card expires on its own if the agent is gone */ })
      }

      try {
        if (!cfg.dualPrompt) {
          // Single-surface mode: the computer UI decides, no phone card.
          return await guiOutcome
        }

        const phone = (async () => {
          // Circuit open: the phone is known unreachable, so skip a request that cannot succeed. `phoneAsked` stays
          // false, which keeps the withdrawal path off a card the phone never showed.
          if (!phoneReachable(base)) return null
          const payload = {
            hook_event_name: 'PermissionRequest',
            approval_id: approvalId,
            tool_name: req.toolName,
            // DSH's approval seam carries no tool arguments, so the reason for asking is the only detail there is, and
            // `tool_input.description` is the field the agent shows under the card title. Omitting the whole object
            // when there is no reason keeps the card clean instead of showing "{}".
            ...req.reason ? { tool_input: { description: req.reason } } : {},
            // No `cwd`: the seam carries neither the tool arguments nor the session's workspace, and the host process
            // cwd is not where the command runs (a desktop DSH runs from its install folder). The card shows no
            // project rather than a wrong one.
            session_id: req.callId ?? '',
          }
          phoneAsked = true
          const response = await fetch(`${base}/api/hooks/dsh/permission`, {
            method: 'POST',
            headers: { 'content-type': 'application/json' },
            body: JSON.stringify(payload),
            signal: controller.signal,
          })
          notePhoneAnswered(base)
          if (!response.ok) return null
          const text = await response.text()
          if (!text.trim()) return null
          let answer
          try { answer = JSON.parse(text) } catch { return null }
          const behavior = answer?.hookSpecificOutput?.decision?.behavior
          if (behavior === 'allow') return 'allowed-once'
          if (behavior === 'deny') return 'rejected'
          return null
        })().catch((error) => {
          // Unreachable, timed out or aborted: the phone has no answer, which is not an answerer failure.
          if (controller.signal.aborted) {
            // This request is over (timeout or tool cancellation), so its phone card can no longer decide anything.
            withdrawPhoneCard()
          } else {
            notePhoneUnreachable(error, base)
          }
          return null
        })

        // Neither surface having an answer is not a decision either: wait on both.
        const never = () => new Promise(() => {})
        // A phone "null" (no phone / no card / no answer) is not a decision: wait for the computer UI in that case.
        const guardedPhone = phone.then(v => v === null ? never() : v)
        // `unavailable` from the computer is not a decision: it means no computer answerer claimed the request (a
        // headless DSH, or one whose answerer threw), and the phone may still answer. Waiting on the phone is what makes
        // a phone-only deployment work; if the phone has no answer either, the request stays unanswered (fail-closed).
        const guardedGui = guiOutcome.then(v => v === 'unavailable' ? never() : v)
        const noSurface = Promise.all([guiOutcome, phone]).then(([computer, mobile]) =>
          computer === 'unavailable' && mobile === null ? 'unavailable' : never())
        // Tool cancellation must settle as `cancelled` and release both cards; without this the answerer would keep
        // waiting on a GUI that may never answer, holding the timer and the listeners open.
        const cancelled = new Promise((resolve) => {
          if (!originalSignal) return
          if (originalSignal.aborted) { resolve('cancelled'); return }
          onCancelAbort = () => resolve('cancelled')
          originalSignal.addEventListener('abort', onCancelAbort, { once: true })
        })

        let winner
        try {
          winner = await Promise.race([
            guardedGui.then(v => ({ source: 'gui', value: v })),
            guardedPhone.then(v => ({ source: 'phone', value: v })),
            cancelled.then(v => ({ source: 'cancel', value: v })),
            noSurface.then(v => ({ source: 'empty', value: v })),
          ])
        } catch {
          // Defensive: a future branch that rejects here must degrade to the computer surface, never to fail-closed.
          winner = { source: 'gui', value: await guiOutcome }
        }

        if (winner.source === 'phone') {
          // Phone won: abort the GUI bridge's derived signal. The Gateway observes the abort, sends a cancel frame,
          // and PendingApproval.abort() removes the computer card.
          guiSignal.abort()
          return winner.value
        }
        if (winner.source === 'cancel') {
          guiSignal.abort()
          withdrawPhoneCard()
          return 'cancelled'
        }
        // Nobody answered: leave DSH's own answerers to it (an unreachable phone never grants permission).
        if (winner.source === 'empty') return winner.value
        // Computer UI won: withdraw the exact phone card by id; the phone fetch settles with no decision.
        withdrawPhoneCard()
        return winner.value
      } finally {
        clearTimeout(timer)
        // Release a still-pending phone request; an aborted one withdraws its card.
        controller.abort()
        originalSignal?.removeEventListener('abort', onAbort)
        originalSignal?.removeEventListener('abort', onOriginalAbort)
        if (onCancelAbort) originalSignal?.removeEventListener('abort', onCancelAbort)
        try { Object.defineProperty(req, 'signal', { value: originalSignal, configurable: true, writable: true }) } catch { /* keep derived */ }
      }
    }, { prepend: true })
    return () => {
      off()
    }
  })
}
