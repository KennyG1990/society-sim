# Speaking about preferences v1

With memory and retrieval enabled, check preferenceVersion 1 on retrieval. Register the speaker and listener. Use learn to submit a direct preference.

```json
{"recordId":"shade","domain":"persona","basis":"belief","source":"a","knownTo":["a"],"discloseTo":["b"],"tick":5,"selfPreference":true,"text":"I prefer cool places."}
```

Use prepareReply with presentation spoken, resolveReply with the selected choice and line, then confirmReply with the ordinary support review. A supported answer speaks the stored words verbatim. The citation retains basis belief, kind selfPreference, source, record ID and tick. The engine ignores any added model wording. Rejected or invalid review gives no assertion. Account mode and ordinary beliefs keep their attribution.

Only a trusted adapter can attest a person's own taste. Validate the source and truth of this classification before submission. One registered knower must be the source. Leave public off, omit links and originId and restrict disclosure explicitly. v1 accepts one short English statement beginning with I like, I prefer, I enjoy, I dislike or I love. Use words, spaces, digits, apostrophes or hyphens with an optional final period. Split compound statements into separate cards. This grammar limits rendering and cannot determine whether an arbitrary sentence is true. Keep other languages, disputed claims and secondhand beliefs in the existing attributed format. No new provider calls.
