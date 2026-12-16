# Cross-system retrieval qualification

[Stage 6 of 6](https://github.com/KennyG1990/society-sim/issues/202) · [Contract v1](https://github.com/KennyG1990/society-sim/issues/203) · [Engineering evidence](https://github.com/KennyG1990/society-sim/issues/204)

## Outcome

Exercise the five earlier slices together through the packaged host boundary. Include deterministic distractors, conflicting sources, delayed outcomes, old promises, scoped transmission, save recovery, stale proposals and a headless population workload. Separate single-query latency from population simulation and rendering.

## Reproduction

Build a fresh starter with `python tools/build_starter.py candidate.zip`. Run `python -B tests/portable_retrieval.py candidate.zip --large` with the verifier's psutil dependency installed. The standard `check_rag_domains.py --starter candidate.zip` suite includes a smaller version. Use only disposable saves. Run `dotnet run --project tests/HostContract -c Release` for the controlled rank comparison and in-process lineage checks.

The large probe requests a decision and a dialogue context for each of 10,000 distinct actors with one personal observation per actor and 24 public distractors. Latency includes local JSON-lines round trips. RSS samples cover the host, excluding the Python client. No inference, simulation tick throughput, game rendering or extended endurance claim follows from this workload.

## Acceptance

Record revision, artifact hash, command, environment, p50/p95, memory, counts and every failed assertion. No private disclosures, unauthorized actions, unsupported causes or duplicate effects. Compare two restored continuations, test opt-out and run the existing regression gate. Independent review and protected verdict remain required for acceptance.
