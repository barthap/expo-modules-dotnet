# Lific Roadmap

Read this before any mode that reads or writes roadmap items. The Lific
project `EMC` is the only backlog and status tracker. The repo keeps only
the public `docs/roadmap.md` (direction, shipped, planned) and the living
specs in `docs/specs/`.

The user-level `lific` skill has the common workflow: briefing, claims,
handoff, waits, and closing with evidence. This file has only what is specific
to this project.

## Where things live

| Content | Location |
| --- | --- |
| Status, priority, effort, area, milestone, dependencies | Fields, labels, and relations of the issue |
| Summary for the owner | Issue description |
| Links to the brief, delta spec, branch, and PR | Footer list of the issue description |
| Brief | Page `Brief: <item title>` in the folder `Briefs` |
| Delta spec | Page `Delta spec: <item title>` in the folder `Delta specs` |
| Audit findings checked and rejected | Lific page "Considered and rejected" |
| Local copies of summary, brief, and delta spec | `docs/work/EMC-<n>-<slug>/summary.md`, `brief.md`, `spec.md` (git-ignored) |
| Implementation plan | `docs/work/EMC-<n>-<slug>/plan.md` (git-ignored, never in Lific) |
| Accepted behavior | `docs/specs/` (committed, merged in the item's PR) |

Lific is the source of truth for the brief and the delta spec. When a local
copy and the page differ, Lific wins: pull again before you plan.

## Connection

The tools are `mcp__lific__*`, from the MCP server `lific`. Open a session
with `get_briefing(project="EMC", since="last")`.

The git-ignored `AGENTS.local.md` has a "Lific tracking" section with this
label:

- `Lific owner username:` (for waits on the owner)

Never write a private hostname, a URL of the Lific server, or a Notion ID or
URL into a committed file. Refer to the tracker as "the Lific project `EMC`".

On a machine of the owner: if the label is missing or no Lific MCP tool is
available, stop and tell the owner. Do not fall back to tracking in git. Do
not create a new project or folder.

A contributor without access to the tracker skips the tracker steps, as
`AGENTS.md` says: the delta spec and the plan stay in `docs/work/`, and the
PR describes the change.

## Issue fields

| Field | Where in Lific | Values |
| --- | --- | --- |
| ID | issue identifier | `EMC-<n>`, set by Lific in creation order |
| Status | status | see below |
| Priority | priority | `high`, `medium`, `low` |
| Effort | label | `effort-s`, `effort-m`, `effort-l` (round a range up) |
| Milestone | milestone `EMC-MS-<n>` | find them with `list_resources(resource_type="milestone", project="EMC")` |
| Area | module | `Modules and compatibility`, `Platform adapters`, `ABI and codecs`, `Runtime and tooling`, `CI` |
| Depends on | relation: the other issue `blocks` this one | other issues |
| Branch | footer line `Branch:` | `impl/EMC-<n>-<slug>` |
| PR | footer line `PR:` | GitHub PR |
| Approval of the delta spec | comment of kind `decision` | the owner approved the delta spec |
| Waits for the owner | wait on the owner | the note says what the owner must do; see "Owner Attention" in `SKILL.md` |

| State | In Lific |
| --- | --- |
| Idea | `backlog`, and the description has no `Brief:` line. |
| Not scheduled | `backlog`, and the description has a `Brief:` line. |
| Scheduled | `todo`, with a brief. |
| In progress | `active`, with a claim by the working agent. |
| In review | `active` with the label `in-review` and a wait on the owner whose note starts with `Merge:` and gives the PR. No claim. |
| Blocked | Label `blocked-external` and a wait. The item waits on something outside it. |
| Done | `done`, closed with evidence. The PR is merged. |
| Rejected | `cancelled`. Decided not to build. |

A follow-up is a new issue that the old one blocks. There is no "open with
follow-up" status.

`update_issue` with `labels` replaces all labels, so send the present labels
too. `create_issue` accepts a batch of up to 50 issues with an `op_key`.

Some issues start with `Former repo ID: NNN`. Old three-digit IDs in briefs
and notes refer to that line. To find the issue, use `search` with
`project="EMC"` for `Former repo ID: NNN`. Former 041 matches two issues (the
call-path benchmark and the shared-object composites). Former IDs 001–021
have no issue.

## Page layout

The issue description is for the owner, a human. It holds a short
plain-English summary and ends with the footer list. Agent material lives on
pages.

```markdown
Former repo ID: NNN          (some issues only)

...owner summary, see "Issue summary" in references/brief-template.md...

- Brief: EMC-DOC-<n>
- Delta spec: EMC-DOC-<n>
- Branch: impl/EMC-<n>-<slug>
- PR: <url>
```

Leave out a footer line that has no value. An idea has only the summary, with
no brief page.

The first line of a brief page and of a delta spec page is
`Roadmap item: EMC-<n>`. The content comes after it: the brief from
[brief-template.md](brief-template.md), or the delta spec from deliver mode.
Their headings start at `###`.

A delta spec page is `draft` until the owner approves it, then `active`.

Local copies keep the heading levels of the page: in `brief.md` and `spec.md`,
the top headings are `###`. They do not have the `Roadmap item:` line; the
tracker agent removes it on a pull and adds it on a push. `summary.md` is the
summary without the footer list. Write a new `spec.md` the same way, so
`push-spec` copies it without changes.
Do not hard-wrap paragraphs or list items in these files.

`create_page` refuses an unknown folder. `get_page` returns only the start of
a page over 30,000 characters; read the rest by section or offset.

## The `lific-tracker` agent

Do large Lific reads and writes through the `lific-tracker` agent
(`.claude/agents/lific-tracker.md`, Haiku). It keeps page content out of the
main context and returns short summaries. Operations:

| Operation | Effect |
| --- | --- |
| `pull <EMC-n>` | Writes `docs/work/EMC-<n>-<slug>/brief.md` and, if present, `spec.md`. Lific wins. |
| `push-brief <EMC-n> <path>` | Replaces or creates the brief page with the file, and the summary in the issue description with `summary.md` from the same folder, if present. |
| `push-spec <EMC-n> <path>` | Replaces or creates the delta spec page with the file. |
| `set <EMC-n> "<field>=<value>" ...` | Updates fields, labels, relations, and footer lines. Quote each pair. |
| `create <status> <title> [brief-file]` | Creates an issue. The file is the brief, put on a brief page, with `summary.md` from the same folder as the description. Returns `EMC-<n>` and the link. |
| `create-idea <title> <summary-file>` | Creates a `backlog` issue with the file as its description and no brief page. Returns `EMC-<n>` and the link. |
| `list <filter>` | One line per issue: ID, title, status, labels, and for `active` issues the branch and PR. |

If the agent type is not available (a new definition needs a Claude Code
restart), dispatch a general-purpose agent on the Haiku model and tell it to
read `.claude/agents/lific-tracker.md` and act as that agent. Small field
changes, and reads and one-line additions on the "Considered and rejected"
page, may use the Lific MCP tools directly (`get_page`, `update_page`,
`update_issue`).

The main session handles claims, waits, and `decision` comments itself, not
through the tracker agent.

## Two machines

One machine drives an item from start to PR. Its `docs/work/` folder holds
the plan. When the Mac drives and Windows only verifies, the Windows agent
gets its tasks by message and code through the `development` branch; it does
not need the plan. Moving an item to the other machine in the middle of
delivery is not supported: the new machine pulls the Lific pages and writes a
new plan. A machine without the Lific MCP server can still verify, but it
cannot run discover, brief, reconcile, or deliver.
