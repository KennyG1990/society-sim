# How we work

For everybody who builds or reviews in this repository. It keeps the way to a merged change short without making it less careful. Permissions, locks and privacy are in [WORKFLOW.md](../WORKFLOW.md) and [AGENTS.md](../AGENTS.md).

## Build

1. **Finish one thing first.** It's finished when it's merged and its card says Done. While a check or a review runs, start the next one, but not a third.
2. **Let chance look for flaws before a reviewer does.** Play some thousand random days or [random stories](random-stories.md) with and without the change, and compare. What used to take three rounds of review often shows in a minute.
3. **If somebody chooses something, put 30 people in the same situation.** If all of them do the same thing at the same moment, it isn't finished, even if it's the best thing to do. People take what's good enough, each to their own taste.
4. **If something can be seen, draw it and look at it.**
5. **A new test has to fail without the change.** Otherwise it shows nothing.
6. **Plant mistakes in the lines you changed,** not in everything around them. A mistake that no test notices needs a test or shows a line that isn't needed.
7. **Never write a number that you haven't measured.**

## Review

- **The same day.** A change that waits gets conflicts.
- **Say everything in the first round,** each with a way to see it happen. Say what has to be fixed: what the change breaks or makes worse, and what a guide says that isn't true. Everything else becomes an issue of its own.
- **In the second round, look at what changed since then** and at what that touches. Not at everything again.
- **Approve one exact commit.** Nobody approves their own work.
- The review and the check on GitHub run at the same time, on the same commit.

## Where tests run

| What | Where |
| --- | --- |
| The test for what you're working on | on your computer: `dotnet run --project tests/HostContract -c Release -- only OwnContract`, with the names of one or more tests |
| All suites, before a merge | on GitHub: the workflow **Verify Candidate**, on the exact commit ([how it works](verifier.md)) |
| Planted mistakes and thousands of random stories | on GitHub: the workflow **Heavy tests**, spread over many computers. It can only be started once it's on `main` as well |

**Planted mistakes** are a list in `tests/mistakes`, one file for each feature:

```json
{"tests": ["NeedDeltasContract"],
 "mistakes": [{"name": "nobody gets hungry", "file": "Hosting/Behavior.cs", "old": "if (decay <= 0) return", "new": "if (decay >= 0) return"}]}
```

`old` has to be in the file exactly once. The tool plants one mistake at a time, runs the tests, and names those that nobody noticed:

```bash
python tools/plant_mistakes.py tests/mistakes/need-levels.json --only "nobody gets hungry"
```

When the code changes so much that a list doesn't fit any more, delete it. The tests stay.
