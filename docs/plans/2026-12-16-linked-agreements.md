# Linked Rights and Recurring Duties Plan (#192)

- **Capability:** `linkedAgreementVersion: 1` on `behavior` (`LinkedAgreementVersion = 1`), preserving bit-identical opt-out parity when omitted.
- **Public Contract (`src/SocietySim/Hosting/LinkedAgreements.cs`, `Agreements.cs`, `Commitments.cs`):**
  - `OfferTerm` optional init fields `Duties` (`LinkedDuty[]`), `Rights` (`LinkedRight[]`), `ValidUntil` (`long?`), `Withdrawal` (`WithdrawalPolicy?`).
  - `Commitment.Until` (`long?`) bounds recurring authorized duties by their agreement horizon.
  - `PendingStep.RightProposalId` / `PendingStep.RightId` trace host-executed agreement rights.
  - New `EngineSession` & CLI operations: `reportEntitlement`, `withdrawAgreement`, `entitlementStatus`.
- **Guarantees:**
  - Exact O(log P) periodic overlap detection (`RecurringOverlap`) checks duties against concurrent offers and commitments over arbitrary horizons.
  - Atomic all-or-nothing activation (`ActivateLinkedTerm`) verifies all duties, rights, eligibility, goal limits (`<= 32`), and exclusive-right non-contention before mutating actor goals or agreement receipts.
  - Host entitlement loss (`reportEntitlement` / `reportFacility`) and withdrawal (`withdrawAgreement`) block future unauthorized work and release exclusive claims while preserving settled history.
  - Full checkpoint capture/restore and digest integrity (`AgreementCheckpoint.cs`, `AutonomyCheckpoint.cs`).
- **Verification:** `tests/HostContract/LinkedAgreements.cs`, `tests/check_linked_agreements.py`, full Release builds (`-warnaserror`), targeted Python regressions + `check_district_handover` + `check_combined_multidecade`, independent Challenger loop to `0H/0M/0L — READY`, and live `Verify Candidate` CI.
