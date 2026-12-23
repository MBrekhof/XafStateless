# CARD-3681 round 1 (plan): decisions

- Reviewer: agy, model gemini-4-neon-high (Martin named agy for second opinions on 2026-12-23). A first call with an
  outdated model name was refused at once and reviewed nothing.
- Wall time 9.3 minutes. Tokens: 240,751 input, 57,749 output (46,702 of them thinking), 2,994,091 cache reads.
- Counts: BLOCKING 1, SHOULD-FIX 2, ACCEPTED-RISK 1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| B1 a subject in an additional object space is judged with the outer space's permissions and security switch | TAKEN | Right, and it held for reading as well. The judge now finds the space that holds the type itself | `ReadJudge.Owner` (in CARD-3673); a test for writing here |
| S1 a host that removed a request processor gets a KeyNotFoundException | TAKEN | `IsRequestProcessorRegistered` before both calls, else `CanWrite` | plan, changes 2 |
| S2 missing tests | TAKEN in part | Added: a new unsaved subject, two roles that both have criteria, reference mode AllMembers, unsaved edits. Not added: a stub of a secured space that is no EF Core space (the runtime needs EF Core anyway), GrantedInAllRoles (the reviewer traced the same merge code for both answers) | plan, changes 3 |
| A1 one role's criteria without SQL form refuse what another role grants | ACCEPTED | Fails closed. One sentence in the docs | docs/integrating.md |

Question 4 (other checks with the same fault): none found.
