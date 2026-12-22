# What do free time and hazards cost per tick?

Free time and hazards can interrupt somebody at any moment, so the engine has to ask before every event whether anybody must stop. Until [#384](https://github.com/KennyG1990/society-sim/issues/384) it asked everybody each time. With 1,000 people and hundreds of events per tick, that took most of the time.

Now it asks everybody once per tick. After that it asks only the people whose own state changed since the last question. The answers are the same.

| 1,000 people, milliseconds per tick | Before | Now |
| --- | ---: | ---: |
| Neither free time nor hazards | 7 to 9 | 6 to 7 |
| One hazard at one site | 169 to 241 | 10 to 11 |
| Free time | 258 to 365 | 25 to 32 |
| Free time and one hazard | 555 to 635 | 28 to 42 |
| Free time and one lent item | 249 to 328 | 23 to 31 |
| Free time and one open shortage | 226 to 288 | 22 to 31 |

**How it was measured:** a town with 40 sites in a row, three needs and three actions, run by the engine for 25 ticks. Free time covers visits, gatherings and self-maintenance. The first 5 ticks don't count. Each row shows the lowest and highest of three runs, before and now in turn, on Windows 11 with 32 threads, a Release build and `DOTNET_TieredCompilation=0`. "Before" is [PR 394](https://github.com/KennyG1990/society-sim/pull/394) with the fix for #396. Both versions produced the same events in every run.

**What still grows with the number of people:** the one full question per tick, and a hazard that is reported or ends, because that concerns everybody.
