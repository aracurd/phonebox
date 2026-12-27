# dsh-plugin

The DeepSeek Harness side of PhoneBox's DSH integration: a small DSH plugin bundle that shows approval prompts on the
phone and sends the answer back to DSH's approval seam.

User documentation, including how to install it, lives in [DSH.md](../docs/DSH.md). The plugin's own detail page,
which DSH shows in its plugin list, is [docs/DETAIL.md](docs/DETAIL.md).

```sh
npm test        # node --test: the approval race, the fail-open paths and the card bookkeeping
```

MIT licensed, like the rest of PhoneBox.
