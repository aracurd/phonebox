# PhoneBox phone bridge

Shows DeepSeek Harness approval prompts on a paired PhoneBox phone, with the same Allow / Deny card used for Claude
Code, Codex, Cursor and Pi. PhoneBox must be running on the same computer with **Ask on the phone** switched on in
**Settings › General › DeepSeek Harness** (under **AI agents**), and a phone must be paired. In that card, **Install
plugin** adds this bundle to a chosen DSH profile through DSH's CLI; DSH's **Plugins** page can also add the
`dsh-plugin` folder directly.

## What it does

- Registers an `approval/request` answerer. When a tool call needs permission, the plugin shows DSH's normal approval
  card on the computer and posts the same request to PhoneBox's current loopback address
  (`http://127.0.0.1:<port>/api/hooks/dsh/permission`). Whoever answers
  first wins, and the other card is withdrawn so it does not linger.
- Allow becomes `allowed-once` in DSH; Deny becomes `rejected`. DSH's own audit records each ask and its decision.
- If PhoneBox is closed, no phone is paired, or nobody answers in time, the plugin delegates to DSH's other answerers:
  the computer card decides. An unreachable phone never grants or blocks a tool call on its own, and a phone that
  cannot answer counts as no answer rather than as a failure of the answerer.
## What the phone shows

DSH's approval seam carries the tool name and the reason DSH gives for asking, but no tool arguments and no session
workspace, so the phone card shows the tool and that reason, and no project: the host process directory is not where
the command runs. Nothing is read from DSH sessions, conversation history or tool arguments.

## Limitations

- DSH has no persistent "always allow" outcome, so the phone card offers Allow and Deny only.
- Withdrawing the losing card is best effort: a failed withdrawal is not logged, and the card expires on its own (DSH's
  approval timeout, or the bundle's `timeoutMs`).
- By default only loopback traffic is involved: the plugin sends nothing but the tool name, the reason DSH gives, DSH's
  approval id and the tool call id to PhoneBox on `127.0.0.1`. It reads the current port from PhoneBox's
  `dsh-bridge.json` before each request. Pointing `phoneboxUrl` at another host sends those values there instead; the
  plugin does not check the host. A non-empty `phoneboxUrl` pins that address and disables discovery.

## When PhoneBox is not running

An unreachable PhoneBox is treated as "the phone will not answer": the computer UI decides, as with `dualPrompt:
false`. One `warn` line names the address and the socket error, then the phone leg is bypassed for
`unreachableCooldownMs` so a stopped PhoneBox costs one connection attempt per window instead of one per approval.
Starting PhoneBox resumes the dual prompt on the next approval after the window ends.

## Configuration

Edit the bundle row's `config` in `cordis.patch.yml`:

- `phoneboxUrl` — empty (default) follows PhoneBox's `dsh-bridge.json`; a URL pins that fixed address.
- `endpointFile` — the discovery file to read when `phoneboxUrl` is empty (default: `dsh-bridge.json` in PhoneBox's
  standard config folder). Set this when PhoneBox runs with `--config` in another directory: the agent writes the file
  beside that config, so the bundle needs that same path.
- `answerTools` — tool names to forward, e.g. `["Bash", "Write"]`; empty forwards every tool.
- `dualPrompt` — race the phone against the computer card (default `true`); `false` uses the computer card only.
- `timeoutMs` — how long to wait for the phone before dropping its card and continuing with the computer card (default
  `80000`).
- `unreachableCooldownMs` — how long the phone leg is bypassed after a failed connection (default `30000`); `0` retries
  on every approval.
