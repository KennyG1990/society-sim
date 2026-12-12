# Ownership, production, trade and finance

[Portable societies](https://github.com/KennyG1990/society-sim/issues/16) · Scope v1 · Priority 3 of 6 · [Previous](2026-12-12-social-intelligence.md) · [Next](2026-12-12-deliberation.md)

## Outcome

The same stock can be acquired, transformed, transported, sold or lost once. Extend the [ledger](../module-api.md) and [workday](../portable-workday.md) to arbitrary goods and owners. A host can opt into inventory without accepting households, currency, a government or credit. Use P1 for physical interruption and optional P2 reputation for supplier choices.

## Build order

1. Define ownership, custody, location, units, lot identity, condition and outstanding reservations. Explicitly bind existing balances to one authority. Reject conflicting providers and incompatible units. Separate title changes from possession. Drain old commitments before switching providers.
2. Add offers, competing suppliers, price limits, partial fills, barter, escrow, cancellation, refunds and transfers. Make wages, side jobs and due dates explicit contract terms. Check affordability and reserve once. Route all monetary effects through the existing currency ledger.
3. Account for input lots, labor, tools, output, waste and transit. Replan interrupted deliveries from the actual cargo state. Use repeated observed shortages and expected margin to let a willing actor start, expand or close a business. Include a no-demand control.
4. Represent lenders, deposits, interest, loans, equity, dividends, taxes and default as funded agreements and balanced entries. Expose losses and priority on insolvency. Avoid automatic bailouts. Keep policy optional and explicit.

## Acceptance and recovery

The economy owner supplies paired runs changing only carrier availability, supplier access and access to capital, one factor at a time. Start with ten units and two simultaneous buyers. Interrupt after pickup, transfer custody, deliver part, refund the remainder and settle the agreed wage. At every step reconcile opening balances plus recorded sources minus sinks to closing balances per currency and product. Track reservations separately. Require zero duplicate transfers, negative spendable balances or unexplained goods. Repeat with a barter-only adapter and an insolvent firm. Reopen before and after each commit, replay receipts and compare outcomes. Require an independent audit of the accounting identities and the actual late-payment path. On mismatch freeze the affected contract and recover the last matched pair.
