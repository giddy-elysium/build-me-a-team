---
name: refactoring
description: Improve the structure of existing Clubhouse code without changing what it does: remove duplication, split oversized view-models or painters, clarify names, replace a parallel version with the shared one. Use when asked to refactor, tidy, simplify or restructure code, or when a feature is blocked by the shape of existing code.
---

# Refactoring

## When to use

- Asked to refactor, tidy or restructure.
- A change is hard because of how the code is shaped: the same logic in several places, a class doing several jobs, a name that misleads.

Not for: new behaviour (use feature-development), or tidying code nobody is working on. Refactor what a current task touches, or what was asked.

## Workflow

1. **Say what should be better afterwards,** in one sentence: "the three campus pages share one plot picker", not "cleaner code". If you can't, don't start.
2. **Understand the current behaviour.** Read the code and its tests. Find the callers with a targeted search: the type or member name, plus XAML bindings (`{Binding Name}`), JSON catalogue keys and `[JsonDerivedType]` names, which a plain reference search misses.
3. **Check the safety net.** If the behaviour you're keeping has no test, add one first and see it pass on the old code.
4. **Change in small steps,** building and running the area's tests as you go. Prefer moving and renaming to rewriting.
5. **Keep refactoring and behaviour changes apart.** If something should behave differently, make that a separate commit with its own test and a `Changed:` or `Fixed:` message.
6. **Watch the foundations** (AGENTS.md, *Changes that are expensive to undo*):
   - Don't rename `GameCommand` records, their JSON names or fields: old journals must replay.
   - Don't reorder `WorldHash.Compute` or save columns.
   - Keep randomness on the same `Rng.For` purposes, so the world hash doesn't change.
   - A refactor of Core must leave the determinism check and the benchmark unchanged.
7. **Verify** at the right tier in [docs/QUALITY_CHECKS.md](../../../docs/QUALITY_CHECKS.md#how-much-to-run). A refactor of shared code is high risk.

## Judgement

- The architecture is expected to change. Existing code isn't sacred, but replacing it needs a reason in this task.
- Prefer deleting duplication to adding a layer. Add an abstraction only when there is a second real use (AGENTS.md).
- Code that looks unused may be reached by bindings, JSON or reflection. Confirm before deleting, and delete in its own commit.
- Stop when the stated goal is met. List further ideas instead of doing them.

## Outcome

The same behaviour, shown by tests that passed before and after, and code that meets the one-sentence goal. Report what moved, anything left as it was and why, and any trade-offs.
