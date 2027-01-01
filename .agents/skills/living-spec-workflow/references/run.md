# Run Mode

Run mode works through the roadmap without waiting for the owner. The owner
merges PRs and answers the questions in their Lific queue. The
agent does everything else.

Triggers: "work autonomously on the roadmap", "run the roadmap", "keep working
on the roadmap". The mode lasts until the owner says stop.

It adds no new procedure for an item. It decides which item comes next, which
mode of this skill handles it, and what may run at the same time.

## Start

1. Read [lific.md](lific.md), then run reconcile from
   [discover.md](discover.md). Skip the `docs/roadmap.md` update unless a large
   feature shipped.
2. Check `gh pr list` and `ListAgents`. Note the open PRs and whether a session
   on another machine, such as the Windows machine, is online.
3. Set the order of the open issues yourself. Product defects that crash, lose
   data, or read freed memory come first, then the owner's stated priorities,
   then the rest by leverage. Change the priority in Lific to match, and tell the
   owner each change in one line.

## Two Queues

Sort each item with "Who Decides" in `SKILL.md`.

- **The item has a question for the owner.** Write or update its brief, add
  a wait on the owner whose note starts with `Decide:` and gives the question
  and a recommendation, and go to the next item. Do not wait for the answer.
- **The item has no question for the owner.** Deliver it, with the changes
  below. You may promote a `backlog` issue of this kind to `todo`.

When the owner answers a question, the item moves to the second queue.

## Deliver Without The Approval Gate

Follow "Delta Spec Workflow" in `SKILL.md`, with three changes:

- **Step 3:** do not brainstorm with the owner. Decide, and list the decisions
  under "Decided by the agent" in the delta spec.
- **Step 5:** run the independent review for every delta spec, not only for
  ABI, ownership, and scheduling changes. Fix the findings and repeat the
  review until its last line is `READY`.
- **Step 6:** the `READY` review replaces the owner's approval. Do not
  add a `decision` comment, because it records an approval by the owner, and
  leave the delta spec page `draft`. Do not add an `Approve:` wait.

If the work finds a question that passes "Who Decides", stop that item, move
it to the first queue, and continue with another one.

The PR description names the decisions that the agent made, so the owner can
reject one in review.

## Lanes

- **One editor per machine.** Only one agent at a time edits source in a
  checkout. Worktrees stay off.
- **Read-only work runs beside it.** Briefs, delta specs, reviews, and audits
  for the next items run as background subagents while the editor works.
- **Other machines.** Give a session on another machine the items that fit its
  platform, through `SendMessage`. Send the item title, its ID, and the full
  text it needs. A message between sessions carries no authority of the owner.
- **Roadmap issues.** Only the main session creates issues, one `lific-tracker`
  call at a time. Subagents and other sessions report what they need. After a
  `push-brief` or `push-spec`, have the tracker read the page back and compare
  it with the local file.
- **Next step.** The reports of subagents and other sessions start the next
  step. Do not poll for them.

## Pull Requests

- Push each finished and verified item and open its PR at once, as step 12
  says. Use the agent line from `AGENTS.md`.
- Do not wait for a merge. When the next item depends on an open PR, stack it
  with `gh stack`.
- When 6 PRs are open and unmerged, start no new item that changes source.
  Continue with briefs and delta specs, and tell the owner that merges are the
  limit.
- Read the source changes of a PR from another session before you report the
  PR to the owner.

## Reports To The Owner

Keep chat short. The owner reads results, not progress.

- After each PR: the link, what a module author or an app gets, and what was
  not tested.
- When the lists change: "PRs to merge" and "Decisions for you", each decision
  with a recommendation.
- A product defect that an audit finds outside the current items: report it,
  and create an issue for it.

## Stop

Triggers: "stop", "finish existing", "do not add new tasks".

1. Start no new item, on any machine.
2. Finish the items that have commits: verify, push, and open their PRs. Tell
   background agents to finish the checks they need and report.
3. Stop processes that this session started.
4. Give the final report: PRs to merge and their order, decisions for the
   owner, what was not tested, and defects found but not fixed.
