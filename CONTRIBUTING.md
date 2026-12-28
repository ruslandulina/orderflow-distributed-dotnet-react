# Contributing

## Commit Message Convention

A well-crafted Git commit message communicates the context of a change to other developers and to your future self.

```shell
git commit -m "Subject" -m "Description..."
```

The first `-m` provides the subject; the second provides the optional extended description.

The subject should be sufficient to understand the change, be no more than **72 characters**, and follow this structure:

```text
<type>(<scope>): <summary>
```

Write the summary in the present tense. The scope is optional: omit the parentheses when the change is global or difficult to assign to one scope.

### Type

| Type | Use |
|---|---|
| `feat` | A new feature, usually with a dedicated user story |
| `fix` | A bug fix, usually with a dedicated bug work item |
| `hotfix` | A bug fix that should be hotfixed |
| `refactor` | A code change that neither fixes a bug nor adds a feature, such as technical debt |
| `test` | Adding missing tests or refactoring tests |
| `revert` | Reverting a previous commit |
| `perf` | A performance improvement |
| `style` | A change that does not affect code meaning, such as formatting or whitespace |
| `deps` | A change to external dependencies; use the `dev` or `prod` scope |
| `docs` | Documentation-only changes |
| `build` | A change to the build system |
| `ci` | A change to CI configuration |
| `chore` | Other changes |

### Scope

A scope adds context, for example `A11y`, a feature name, `dev server`, or `infra`. Multiple scopes are allowed, but use no more than 2-3.

Examples:

```text
feat(A11y, feature): add menu for feature
deps(prod): update React
chore(build): improve reporting for tests
docs(infra): document deployment architecture
```

The extended description has no length limit or required structure.

### AI-Assisted Contributions

Commits created with the help of an AI coding agent (such as Claude Code, GitHub Copilot, Cursor, or OpenAI Codex) must include the agent's `Co-Authored-By` trailer at the end of the commit message, separated from the description by a blank line.

For example:

```text
refactor(Browse): simplify table of contents rendering

Co-Authored-By: Cursor <cursoragent@cursor.com>
```

GitHub Copilot's trailer is:

```text
Co-authored-by: Copilot App <223556219+Copilot@users.noreply.github.com>
```

Automated AI and agent-specific pull request labels require repository automation; the trailer alone does not configure labels.

## Branch Naming Convention

```text
<type>/<description>
```

The type uses the values in [Commit Message Convention](#commit-message-convention). The description is a present-tense summary of **5-7 words**, separated by hyphens.

Examples:

```text
feat/add-date-filter-to-order-list
fix/prevent-duplicate-order-status-events
hotfix/restore-order-creation-after-deployment
```

For a shared branch that is not intended for a pull request, use `users/<userid>/<description>`, for example `users/john.doe/new-header-poc`.
