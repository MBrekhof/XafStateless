# Review summary

| Card | Rounds | Findings (B/S/A) | Taken / rejected | Wall time | Tokens | Blind round found anything | Most valuable catch |
|---|---|---|---|---|---|---|---|
| CARD-3652 (DX-262, DevExpress 26.2.3) | 1 implementation (Mistral Vibe) | 0/0/1 | 0 / 0 (1 accepted risk) | 5.8 min | 2,074,664 | no blind round | A role that reads instances but not definitions now sees locked editors enabled; the save is still refused |
| CARD-3656 (graphical designer) | 1 implementation (Mistral Vibe; it also wrote the plan) | 0/2/3 | 3 / 1 (1 accepted risk) | 6.3 min | 2,926,530 | no blind round | An error inside the canvas script after loading would break the circuit |
| CARD-3657 + CARD-3658 (scenarios; Start workflow list) | 1 implementation (Mistral Vibe) | 0/0/1 | 1 / 0 | 4.6 min | 897,398 | no blind round | The scenario test needs a freshly seeded database, not just one without its workflow |
| CARD-3653 (list cells, demo icon) | 1 implementation (agy, gemini-4-neon-high) | 0/3/2 | 4 / 0 (1 accepted risk) | 8.0 min | 171,808 | no blind round | The override could go altogether; the icon test passed on a missing icon |
| CARD-3673 (what a mail may show) | 1 plan, 1 implementation (Anthropic subagent), 1 blind (agy, gemini-4-neon-high) | 6/8/3 | 13 / 1 (3 accepted risks) | 24.7 min | 895,700 | yes: 2 blocking, 3 should-fix | A permission that names a fixed record made the whole mail fail (blind round) |
| CARD-3654 (locked editors without a right on the definition) | 1 implementation (agy, gemini-4-neon-high) | 0/2/2 | 2 / 0 (2 accepted risks) | 16.5 min | 214,539 | no blind round | A deleted definition would have broken the detail view |
| CARD-3681 (write check of Start and Fire) | 1 plan, 1 implementation, 1 blind, 2 on the fixes after it (all agy, gemini-4-neon-high) | 3/11/4 | 12 / 1 (5 accepted risks) | 44.9 min | 1,421,356 | yes: 1 blocking, 3 should-fix | The new check passed over a permission check of the host itself (blind round); of several criteria only the first was judged (round 4) |
