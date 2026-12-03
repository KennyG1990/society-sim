# Private capital in the unified town

Historical research, edited for host-independent terminology. [Research guide](../README.md)


Resident owners can charter two private payroll lenders in the same save as employers, payroll and the treasury. A firm can borrow against a projected payroll gap after recording workshop or wholesale revenue. Adult subscribers supply the money. Borrowers spend from their ordinary employer accounts, and existing shift and wage rules apply. The city receives a tax when a lender actually collects interest. Bank ownership represents a claim on the institution and its future dividends. [SEC introduction to stocks](https://www.investor.gov/introduction-investing/investing-basics/investment-products/stocks)

## Operator

From the G-drive development checkout run the headless operator in `backend/town`. Load an existing institutional town with `town.cmd world --load DAY90 --capital local --until 141120 --save NEW_SLOT`. The town charters once, at the action minute. For the independent founding scenario use `town.cmd world --population 10000 --seed 71 --capital endowed --until 0 --save NEW_SLOT`. Local capital preserves the original town's money supply. The endowed profile records an additional $1.25 billion inheritance for resident 1 in its opening accounts. This scenario supplies a wealthy resident for testing. It provides no evidence of organic wealth accumulation.

The JSON `capital` section identifies the borrower by employer ID, each lender, its owners by resident ID, outstanding claims at face value, losses, individual wallet balances, and dividends. All amounts are integer cents. A resident's reported stake is their share of book equity rounded down to a cent. Dividend settlement allocates every cent, including the rounding remainder. Wages during a loan are real base-employer payments observed over its term. The matched control measures how many additional shifts the town gained or lost.

## Rules and limits

- Each charter accepts up to 16 adult subscribers with at least $100, a time-preference score below 75, and a $50 personal reserve. An owner invests a quarter of the remainder. Residents with adventure scores of at least 55 apply to the credit fund. Each charter allocates its seats by available cash. This first version has a single subscription round.
- On the daily town clock, each employer compares its unreserved cash with seven rounds of base-roster payroll. It needs a gap of at least one round and a record of customer or wholesale sales. The bank quotes 1% per seven-day loan and requires free cash covering half the requested gap. The fund quotes 3% per seven-day loan and accepts thinner cash coverage. These game rates apply once per term.
- The bank limits each draw to one quarter of its remaining cash and requires at least one payroll round. The fund limits it to one eighth of its cash and accepts a quarter round. Firms apply in stable ID order and take the cheaper eligible quote first. Cash scarcity can therefore privilege early applicants. Roster payroll is an estimate of demand. Firm managers currently accept an eligible offer mechanically.
- At maturity, the lender collects from unreserved borrower cash, principal first. A principal shortfall impairs the owners' equity and excludes the defaulting firm from further draws. A performing borrower can reapply after one term. Collected interest pays the current public investment-income levy (default 15%). `--capital-tax 0..100` sets one city-wide rate and clears any overrides. Target only one legal charter with `--tax-charter bank|fund` to apply different concurrent tax rates. After-tax interest is transferred pro rata to resident wallets. Each loan keeps the rate used at settlement.
- The two lenders start with equity capital. Customer deposits, deposit creation, an interbank settlement system, household credit, construction debt, and transferable stakes in operating firms remain open. Commercial banks in a modern monetary system can also create deposits when lending. [Bank of England explanation](https://www.bankofengland.co.uk/explainers/how-is-money-created)
- The town retains one current or most recently closed contract per employer, alongside cumulative lender accounts. Save version 28 preserves the share register and repayment state. An older town upgrades into a separate slot. Finance-disabled profiles retain their prior format.

## Acceptance

Run `python -B backend/town/check_private_capital.py --entry backend/town/town.cmd --source DAY90 --out RECEIPT.json`. Add `--stress` to the 10,000-resident seed-71 case for a matched tax-policy and borrower-default check. Use `--endowed` in place of `--source DAY90` for the 60-day inheritance scenario. Each test uses one headless worker and isolated slots. The stress operation moves free cash in a scratch copy immediately before maturity and leaves already committed wages reserved. The owning GitHub issue records actual outcomes.

## Headless results

With local capital, the day-90 to day-98 comparison used the same starting save for each pair. In the 5,000-person town, the fund lent $43,837.52. The town finished with 132 additional paid shifts, $18,776.22 more gross wages, 35 additional portions sold and one fewer resident at maximum hunger. In the 10,000-person town the lenders advanced $73,200.08 combined. That town gained 261 paid shifts and $44,282.02 in gross wages, sold 125 fewer portions and ended with 15 more residents at maximum hunger. The higher-risk fund lost $32,337.84 of principal there. These results measure eight days in two specific towns. 5,000-person comparison (source bcd732d2) · 10,000-person comparison, tax and default (source bcd732d2)

The endowed town made no loans through day 30. By day 60, resident 1's bank had originated 52 loans totaling $4,324,551.99. Resident 1 received $18,844.92 in dividends. Firm 10 borrowed $177,985.32 and repaid that principal plus $1,779.85 in interest. Its first recorded payroll recipient during the contract was resident 933. At day 60 the bank still had $2,107,469.21 outstanding. Founding accounts and day-30/day-60 results (source bcd732d2)
