---
name: commit
description: Create Git commits following this repository's contribution conventions. Use when asked to commit changes or prepare a commit message.
---

# Commit workflow

1. Read the repository root `CONTRIBUTING.md`, especially the commit message and AI-assisted contribution sections. Treat it as the source of truth for the message convention.
2. Inspect the working tree and staged changes. Determine the intended commit scope; do not include unrelated changes or overwrite the user's staged work. Ask if the intended scope is unclear.
3. Review the intended changes and run appropriate focused checks when needed. Report any validation that could not be completed.
4. Choose a subject that describes the actual changes, follows the documented type and optional scope, and is at most 72 characters. Add a body when it provides useful context.
5. When creating a Copilot-assisted commit, append the Copilot trailer documented in `CONTRIBUTING.md` at the end of the message, separated by a blank line.
6. Create a commit only when authorized by the user or task. Do not amend, rewrite history, or push unless explicitly requested.
7. Report the resulting commit and any material limitations.
