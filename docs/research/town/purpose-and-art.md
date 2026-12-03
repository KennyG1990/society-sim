# Purpose, free time and the work residents make

Historical research, edited for host-independent terminology. [Research guide](../README.md)


A resident can finish a shift, care for someone, or spend an evening alone and find it rewarding or empty. The town records which experience they had, how it suited them and what they subsequently chose. The economic and clinical systems continue to govern food, money, fatigue and access to care. This is an optional backend experiment on issue #21.

## The rodent studies and the human question

John B. Calhoun reported on rats in 1962. His later Universe 25 used mice. With plentiful food and water and no way to emigrate, the population grew, social and parenting behavior changed, and successful reproduction ended. Some males withdrew from mating and fighting and largely ate, slept and groomed. Treating that behavior as pleasure-seeking assigns a motive the experiment never measured. Provisioning, confinement, crowding and social organization occurred together. The experiment cannot identify lack of hardship as a cause of human social collapse. [Original rat report](https://www.scientificamerican.com/article/population-density-and-social-patho/) · [Original mouse report](https://pmc.ncbi.nlm.nih.gov/articles/PMC1644264/) · [Edmund Ramsden’s historical analysis](https://pmc.ncbi.nlm.nih.gov/articles/PMC3143878/)

A closer source for the human question is the experimental work of Erin Westgate and Timothy Wilson. They found that a mismatch in attention demands or a lack of meaning could each produce boredom. Richard Ryan and Edward Deci describe autonomy, competence and relatedness as influences on intrinsic motivation. Those findings motivate distinguishing chosen rest, blocked opportunity and preferred activity. The numbers and decision rules here are game design parameters. A low mood score describes recent simulated experiences. Clinical depression would require a different model and evidence. [Westgate and Wilson](https://pubmed.ncbi.nlm.nih.gov/29963873/) · [Ryan and Deci](https://pubmed.ncbi.nlm.nih.gov/11392867/)

## Reading shelf

| Book | Question it adds to the game |
|---|---|
| Jon Adams and Edmund Ramsden, *Rat City* | What did Calhoun observe, and how did a mouse enclosure become a story people told about human cities? [Melville House / Penguin Random House](https://www.penguinrandomhouse.com/books/741047/rat-city-by-jon-adams/) |
| Howard S. Becker, *Art Worlds* | Whose cooperation makes a piece possible? An artist, a supplier, a place to meet and a willing audience can face different obstacles. [University of California Press](https://www.ucpress.edu/book/9780520256361/art-worlds-25th-anniversary-edition) |
| Thomas Turino, *Music as Social Life* | What changes when a listener can join in, repeat a rhythm and modify it? Track listeners who later become makers. [University of Chicago Press](https://press.uchicago.edu/ucp/books/book/chicago/M/bo5867463.html) |
| David Graeber and David Wengrow, *The Dawn of Everything* | How might towns of similar size organize authority differently? The authors’ historical argument suggests a design experiment comparing different ways people assemble, leave and share power. [Publisher](https://us.macmillan.com/books/9781250858801/thedawnofeverything/) |

## What the native town does

- **One resident, two timescales.** Each morning, mood moves one third of the way toward the previous day’s average activity fit. Purpose moves one sixth of the way toward its best fit. A paid shift can be satisfying or draining depending on the person and their fatigue. Household care, fieldwork, social evenings and chosen quiet time also contribute. Mood affects initiative. A curious person with low purpose has an additional incentive to experiment. These engineering choices are open to tuning.
- **Free time has alternatives.** Residents use the existing home, plaza, reservations and travel rules. Hunger or fatigue can take precedence, a full plaza can leave a resident at home, and a person can recover, enjoy solitude, try making something or spend the evening unoccupied. Some low-mood residents withdraw. They still have opportunities to return. Earnings and employment status do not supply a purpose score.
- **People learn what they like.** The town gives residents a sensitivity to pattern density. The first choice between drawing and making a rhythm is even. What they make and how much they enjoy the result changes their chance of choosing that medium again. The receipt reports how often that learning flipped a later choice with the same decision draw. People can continue sampling the less familiar medium.
- **A piece has content and an author.** Rhythms have eight beat/rest positions. Prints have sixteen marks in a four-by-four block. A resident at the plaza can see work brought or made by another resident who is actually present. When they later make something in that medium they can copy the witnessed pattern with one changed position. Each variation retains its maker, source author, original pattern, where and when they saw it, and when they made their piece. The artist can recall it through the existing `why` command. The earlier culture prototype explored copying and modifying patterns in two settlements.
- **Storage and execution.** Keep the maker’s latest piece, their latest witnessed piece and the immediate source for the latest variation. Older works can leave memory. This bounds storage per resident and preserves the city’s working memory for grocery and wage decisions. Plaza exchange scans only the people physically present at that venue. Materials are an operator-controlled opportunity in this experiment. Suppliers, instrument-making, enduring collections, ensembles, audiences assigning prestige, and an art market remain open design problems.

## Reproduce the comparison

From the repository root, start with `backend\town\town.cmd world --population 192 --seed 71 --resident-needs supported --creative-life open --until 21600 --resident 1`. Set `--creative-life limited` to withhold materials while leaving ordinary social activity available. Omitting the new setting preserves the previous profile on an older save. A version 11 checkpoint retains its access setting on reload. Store it in a new slot when upgrading from version 10. To ask an artist about their latest piece, use `backend\town\town.cmd why --load FILE --resident ID --kind creative_work`.

The matched test starts both settings from the same version 10 save on day 3 and runs through day 15 on two seeds. It compares residents by ID, exercises reload and reopening, verifies existing money/food conservation, and checks earlier save hashes. It uses one below-normal worker through the operator launcher. Run `python backend/town/check_creative_life.py backend/town/town.cmd --scratch SCRATCH_DIRECTORY`. Machine-readable evidence (source bcd732d2)

These runs isolate creative opportunity over a short interval. General abundance, density, status hierarchies, multigenerational cultural persistence, audio playback and visual presentation require their own comparisons.
