# Kopche — working rules for Claude Code

- Specs live in `docs/`. Read `docs/architecture.md` and `docs/milestones.md` first; the original brief and the full personal status history are kept outside the repo (private notes on the owner's PC).
- The user does not read code. Talk in plain language, short updates. Code, comments, docs in English.
- **Claude does all testing** (unit, build, E2E via adb on the REDMI Note 15 Pro 5G only — target it by serial `-s`). Ask the user only for
  hands-on steps (cables, developer options, pairing prompts) and for how haptics/sounds/looks *feel*.
- Every milestone ends with something visible on a phone + a "please try this" list (max 5 items).
- New ideas mid-work → `IDEAS.md`, then continue. Don't expand scope without asking.
- Commit after each completed step. Never commit secrets, tokens, `*.local.json`, keystores.
- Protocol rule: any new message type/field goes into `docs/protocol.md` **and** `docs/schemas/` in the same commit,
  with an example in `docs/schemas/examples/`. Tag both-sides work `[PROTOCOL CHANGE]`.
- Run `tools/schema-check` (`npm ci && npm run check`) after touching schemas or config examples.
- Truth rule: the deck never flips a key itself; state only comes from the agent, read from the real source.
- Resume point and current status: `docs/STATUS.md` (update it at the end of each milestone).
- User guide (`docs/guide/`, en/bg/ru, from M14 on) is a living part of the project: any change people can see or
  use updates the guide pages (all three languages) and their screenshots in the same piece of work. Simple
  language, short sentences, an example for every tricky part. Screenshots: `tools/guide-shots.ps1` (clean demo setup);
  `GuideTests` check that the three languages stay in step.
