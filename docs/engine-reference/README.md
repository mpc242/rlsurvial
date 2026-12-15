# Engine Reference Documentation

This directory contains curated, version-pinned documentation snapshots for the
game engine(s) used in this project. These files exist because **LLM knowledge
has a cutoff date** and game engines update frequently.

## Why This Exists

LLM training data often predates recent engine releases (such as **Unity 6.6 / `6000.6.0f1`**,
URP 17.6 Render Graph, and unified `6.6.0` UPM packages). Without curated
version-pinned reference files, agents will suggest deprecated APIs or legacy compatibility patterns.

## Structure

This workspace is specialized for **Unity (`docs/engine-reference/unity/`)**, matching `engine.name: "Unity"` in `project.yaml`:

```
unity/
├── VERSION.md              # Pinned version (6000.6.0f1), installed binary check, bundled package table
├── breaking-changes.md     # API changes between Unity 2022/6.0 and Unity 6.6
├── deprecated-apis.md      # "Don't use X → Use Y" lookup tables
├── current-best-practices.md  # Modern Unity 6.6 C#, RenderGraph, NUnit, Domain Reload patterns
├── PLUGINS.md              # Index of core & bundled UPM plugin pages
├── plugins/                # DOTS/Entities, Addressables, Cinemachine
└── modules/                # Rendering, Physics, Input, UI, Audio, Animation, Networking, Navigation
```

## How Agents Use These Files

Engine-specialist agents are instructed to:

1. Read `VERSION.md` to confirm the current engine version
2. Check `deprecated-apis.md` before suggesting any engine API
3. Consult `breaking-changes.md` for version-specific concerns
4. Read relevant `modules/*.md` for subsystem-specific work

## Maintenance

### When to Update

- After upgrading the engine version
- When the LLM model is updated (new knowledge cutoff)
- After running `/setup-engine refresh`
- When you discover an API the model gets wrong

### How to Update

1. Update `VERSION.md` with the new engine version and date
2. Add new entries to `breaking-changes.md` for the version transition
3. Move newly deprecated APIs into `deprecated-apis.md`
4. Update `current-best-practices.md` with new patterns
5. Update relevant `modules/*.md` with API changes
6. Set "Last verified" dates on all modified files

### Quality Rules

- Every file must have a "Last verified: YYYY-MM-DD" date
- One subsystem per module file; there is no fixed length
- Include code examples showing correct/incorrect patterns
- Link to official documentation URLs for verification
- Only document things that differ from the model's training data
