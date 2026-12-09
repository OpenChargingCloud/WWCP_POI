# WWCP POI Roadmap

This document tracks the open specification, implementation, operational, and ecosystem work packages across
[WWCP_POI](https://github.com/OpenChargingCloud/WWCP_POI) (`SPECIFICATION.md`, `WWCP_POI3`),
[WWCP_POI.TS](https://github.com/OpenChargingCloud/WWCP_POI.TS),
[WWCPPOIConformanceTests](https://github.com/OpenChargingCloud/WWCPPOIConformanceTests),
`RoamingHubCLI`, `CSMSCLI`, and `ChargyWebApp`.

It was derived by checking the end-to-end WWCP/POI trust story — quorum-governed roaming networks without political
root CAs, quorum onboarding of charging station operators and e-mobility providers with proof of possession, autonomous
party-signed infrastructure/meter/tariff publication, and offline driver verification — against the specification and
codebase.

> [!NOTE]
> All 20 known cross-implementation deviations (`D1`–`D20` in
> [implementation-deviations.md](https://github.com/OpenChargingCloud/WWCPPOIConformanceTests/blob/master/docs/implementation-deviations.md)),
> all 23 C# porting review findings
> ([csharp-review.md](https://github.com/OpenChargingCloud/WWCPPOIConformanceTests/blob/master/docs/csharp-review.md)),
> and the security audit findings `S1`–`S41` and `E1`–`E5` (`POI3-ISSUES.md` in `RoamingHubCLI`) are already resolved
> and pinned by golden vectors. The work packages below focus strictly on remaining architectural, specification, and
> integration milestones.

---

## Overview and Dependencies

```mermaid
flowchart TD
    WP1["WP 1: Tariff, Publication & Session Proofs"] --> WP4["WP 4: Discovery, Trust Lists & Long-Term Archives"]
    WP1 --> WP5["WP 5: TypeScript Parity, Merge Vectors & EV Taler"]
    WP2["WP 2: Multi-Hub Quorum & Witness Operations"] --> WP4
    WP3["WP 3: Meter Cryptography, QI-Digital & Status Proofs"] --> WP5
```

| Priority | Work Package | Repositories | Core Outcome | Status |
|---|---|---|---|---|
| **P1** | **WP 1:** Tariff, Pre-Session Publication & Roaming Proofs | `WWCP_POI`, `WWCP_POI.TS`, `WWCPPOIConformanceTests`, `ChargyWebApp` | Proves that tariffs and commercial offers are authentic, unwithheld, pre-published, deterministically priced, and bilaterally consented to | ✅ Done (`1.1`–`1.4` ✅) |
| **P2** | **WP 2:** Multi-Hub Quorum & Witness Operations | `WWCP_POI`, `RoamingHubCLI` | Eliminates single-hub operational bottlenecks in quorum co-signing, checkpointing, and witnessing | ✅ Done (`2.1`–`2.3` ✅) |
| **P3** | **WP 3:** Metrology, Meter Keys, QI-Digital & Status Proofs | `WWCP_POI`, `WWCP_POI.TS`, `ChargyCore`, `ChargyWebApp` | Expands meter verification beyond the P-256 pilot and elevates QI-Digital & signed status statements | ✅ Done (`3.1`–`3.3` ✅) |
| **P4** | **WP 4:** Discovery, Key Lifecycle & Long-Term Evidence | `WWCP_POI`, `WWCP_POI.TS`, `ChargyWebApp` | Solves trust-anchor/witness discovery and preserves verifiability across compaction and epochs | ✅ Done (`4.1`–`4.2` ✅) |
| **P5** | **WP 5:** TypeScript Parity (Merges) & EV Taler Phase 3 | `WWCP_POI.TS`, `WWCPPOIConformanceTests`, `CSMSCLI` | Closes remaining TypeScript port gaps and connects EV Taler Phase 3 to live OCPP 2.1 CSMS sessions | Open |

---

## WP 1: Tariff, Pre-Session Publication, and Session Proofs (Priority 1)

### 1.1 ✅ Normatively Specify Verifier Extensions in `SPECIFICATION.md` (Done)
Specified the verifier profiles and envelopes in Sections **13** and **14** of [SPECIFICATION.md](SPECIFICATION.md) and
anchored them with drift guards in `WWCPPOIConformanceTests` (`WWCP_POI` `0759aa2`, `WWCP_POI.TS` `d8da2d3`,
`WWCPPOIConformanceTests` `b665759`):
* **Local trust contexts & compact trust transitions (`13.1`–`13.3`):** `RoamingNetworkTrustContext` / `TrustContext`
  and `trustTransition/v1` quorum-to-quorum delegation across anchors and epochs.
* **Meter-key binding & historical meter evidence (`14.1`–`14.3`):** `VerifiedMeterKeyBinding`,
  `historicalMeterEvidence/v1` with `AuthorizedCheckpoint`, and `AuthorizedChargingDocumentKeys`.
* **Session-bound prices & independent pre-start publication receipts (`14.4`–`14.6`):**
  `sessionPriceAgreement/v1`, `sessionPriceEvidence/v1`, `witnessPublicationPolicy/v1`, and
  `pricePublicationReceipt/v1` (`observedAt` / `signedAt` + `clockErrorMs < chargingStarted`).

### 1.2 ✅ Inclusion and Non-Withholding Proofs for `ChargingTariffOffers` (Core Done)
Station proofs (`8.4`) intentionally omit `chargingTariffOffers`, leaving roaming (EMSP) and group-based promotional
tariffs without an inclusion proof. Specified and implemented **Offer Proofs** (`proof/v1` over `effectiveTree`,
[SPECIFICATION.md](SPECIFICATION.md) `8.4` and `14.7`, [docs/ChargingTariffOffer.md](docs/ChargingTariffOffer.md);
`WWCP_POI` `b40a6f0`, `WWCP_POI.TS` `7828156`, `WWCPPOIConformanceTests` `a7312c1`):
* **Completeness against withholding:** Requires `GivesCompletely` on `chargingTariffOffers` of the EVSE's operator and
  of any present requested `EMobilityProvider`, preventing a server from hiding higher-precedence or overlapping offers.
* **Group & absence proofs:** Resolves strong operator group references and weak provider group references, proving
  non-existent providers in `O(log M)` via partial neighbor leaves bounding all three canonical spellings (`CC*PPP`,
  `CC-PPP`, `CCPPP`).
* **Server, client & conformance:** Implemented `TryGetOfferProof`, HTTP `GET ~/RNs/{RN_Id}/EVSEs/{EVSE_Id}/offerProof`
  and WebSocket `offerProof`, `VerifiedChargingTariffOffers` (C#), `verifyChargingTariffOffers` and `POIClient.offers`
  (TypeScript), backed by 17 golden vectors in `poi-trust.json`.
* **Optional follow-up:** Surface verified `offerProof` results in `ChargyWebApp`.

### 1.3 ✅ Deterministic Session Tariff & Offer Calculation Profile (Done)
`chargy-gross-rates/v1` (`14.4`) intentionally restricts itself to a single unrestricted element (`ENERGY`, `FLAT`,
`TIME`) and rate matching against an OCMF start payload — without time windows, power/current tiers, parking/blocking
fees (`PARKING_TIME`), `stepSize` billing increments, `vat`, or `ChargingTariffOffer` discounts/override prices.
Specified and implemented the deterministic general session cost profile **`"wwcp-poi-tariff-calculation/v1"`** in
[SPECIFICATION.md](SPECIFICATION.md) `14.8` and [docs/ChargingTariff.md](docs/ChargingTariff.md):
* **Metrologically sound slicing (`K × M` grid without interpolated kWh):** Partitions each period along exact UTC
  boundary cut-points (IANA wall-clock windows, overnight wrap-around, DST spring-forward/fall-back transitions,
  `minDuration`/`maxDuration`, and `ChargingTariffOffer` `notBefore`/`notAfter`/`openingTimes`) and cumulative Wh bands
  (`minEnergy`/`maxEnergy`), refusing mid-period `ENERGY` price changes lacking an intermediate meter reading instead of
  interpolating kWh.
* **Exact decimal & currency arithmetic:** Implements `stepSize` ceiling quantization on aggregated per-bucket raw
  quantities, exact `minPrice`/`maxPrice` clamping, net/VAT/gross line and session breakdown, and currency rounding
  identically in `ChargingSessionCost` (`WWCP_POI3`) and `calculateChargingSessionCost` (`WWCP_POI.TS`), pinned by 30
  golden vectors in `poi-tariffs.json` (anchored on the Example A16 EV Taler settlement).

### 1.4 ✅ Privacy-Preserving Customer Consent Receipt (Done)
`sessionPriceAgreement/v1` proves which tariff and price statement the *CPO* bound to a session, not which tariff the
*driver* consented to before authorization. Specified and implemented **Customer Consent Receipts** (`customerConsent/v1`
and `customerConsentReceipt/v1`) in [SPECIFICATION.md](SPECIFICATION.md) `14.5` and `14.9`:
* **Privacy by schema (unlinked ephemeral session keys):** The driver's app signs `{ roamingNetworkId, EVSEId,
  chargingMode, tariffSHA256?, priceStatementDigest?/priceStatementSHA256?, offerSHA256?, nonce (16..64 B), consentedAt,
  notAfter (<= 15 min) }` with a fresh per-session ephemeral COSE key (`{"@id", "key"}` — `holder` and persistent IDs
  forbidden by schema, key thumbprint disjoint from all RNO/CPO/EMSP keys).
* **Bilateral pre-start countersignature & caller pinning:** Countersigned before `chargingStarted` by an authorized CPO
  (`role: "chargingStationOperator"`) or EMSP (`role: "eMobilityProvider"`) `priceStatements` signing key, yielding
  `"bilateral-receipt-verified"` for neutral auditors and `"driver-pinned-receipt-verified"` when matched against the
  driver's local `CustomerConsentPolicy`, backed by 23 golden vectors in `poi-verifier.json`.

---

## WP 2: Decentralized Multi-Hub Quorum and Witness Operations (Priority 2)

### 2.1 ✅ Distributed Co-Signing of Pending Change Sets Across RNO Hubs (Done)
Specified and implemented multi-hub co-signing and governance synchronization in [SPECIFICATION.md](SPECIFICATION.md)
sections `4.2`, `7`, and `8.6`, `RoamingNetworkHistory`, `POI_API`, and `RoamingNetworkPeer`:
* **Pending change-set & withdrawal sync:** Synchronizes `pendingChangeSets`, incoming co-signatures, and signed
  `withdrawChangeSet` objects across `RoamingNetworkPeer`s over the history WebSocket (preserving per-party quotas,
  30-day expiry, verified initial owner signatures, persisted signed withdrawals across restarts/compaction, and
  offline-reconnect withdrawal precedence so disconnected peers never revive withdrawn change sets).
* **Pending RNO `KeyStatement` proposals (`Admit` / `Dismiss`):** Added `~/history/keyStatements/pending` (HTTP +
  WebSocket `pendingKeyStatements` / `proposeKeyStatement` + store persistence + `RoamingNetworkPeer` sync), requiring a
  valid signature by a current RNO identity key of the head and canonically ordering merged signatures by `keyId` so all
  shareholder hubs converge on identical `keyStatement` representations and `afterETags` even when the originating hub
  goes offline.

### 2.2 ✅ Automated Checkpoints, Compaction, and Witness Service Mode (Done)
Specified and implemented automated checkpoint scheduling, multi-hub RNO checkpoint co-signing, and a dedicated
independent witness service in [SPECIFICATION.md](SPECIFICATION.md) sections `10.2`, `10.3`, `10.6`, and `14.6`,
`RoamingNetworkCheckpointScheduler`, `RoamingNetworkWitnessService`, and `POI_API.Witness`:
* **Automated checkpoint & compaction scheduler (`RoamingNetworkCheckpointScheduler`):** Proposes scheduled checkpoints
  rolling up pending CPO `PriceStatements`, automatically co-signs peer checkpoints across RNO shareholder hubs via
  `TryCoSignCheckpoint` / `HasOperatorQuorumOnCheckpoint`, refreshes 15-minute head `attestations`, and triggers
  compaction once both RNO quorum and the configured witness signature threshold (`RequiredWitnessSignaturesForCompaction`)
  are reached, counting only verified signatures of trusted witnesses (`TrustedWitnesses`), each organization once
  (`WitnessOrganizations`).
* **Dedicated read-only witness service (`RoamingNetworkWitnessService` + `POI_API.Witness`):** Follows networks
  commit-by-commit from genesis (`JoinFromCheckpoint = false`), witnesses verified checkpoints through a durable
  `RoamingNetworkWitnessJournal` (`GET ~/witness/journal`, refusing split-view checkpoints of equal sequence), and
  independently fetches publicly served station proofs + CPO-signed `PriceStatements` over public HTTPS URLs to issue
  pre-session `PricePublicationReceipt`s (`POST ~/witness/pricePublicationReceipts`).

### 2.3 ✅ Cross-Hub Root Attestation Gossip & Quorum-Anchored Head Selection (Done)
Specified and implemented bidirectional attestation gossip, quorum-anchored head selection, and compaction pruning of
abandoned side branches in [SPECIFICATION.md](SPECIFICATION.md) sections `5.3`, `7` (resolving open point 1), `8.5`, and
`10.6`, `WWCP_POI3`, `WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Bidirectional `RoamingNetworkPeer` attestation gossip:** Automatically exchanges verified RNO root `attestations`
  (`VerifyCertifiedOperatorAttestation`, loop-free `PushAttestations` / `addAttestations`) across all shareholder hubs
  so every mirror URL listed in a trust anchor serves quorum-attested station and offer proofs when each hub holds only
  its own local signing key.
* **Quorum-anchored head selection & side-branch compaction:** Orders conflicting tips by `QuorumAnchoredRevision`
  descending (RNO quorum via commit signatures, checkpoint signatures, or valid root attestations) before breaking ties
  by canonical commit order (`revision` descending, `@id` ascending — while merge `parentIds` retain pure commit order),
  prunes abandoned unquorumed conflicting side branches during `Compact()` while keeping `ArchiveSegment`s strictly
  linear, and pins parity between `WWCP_POI3` and `selectCanonicalHead` (`WWCP_POI.TS`) with 12 golden `headSelections`
  vectors in `poi-histories.json`.

---

## WP 3: Metrology, Meter Cryptography, QI-Digital, and Status Proofs (Priority 3)

### 3.1 ✅ Generalize `VerifiedMeterKeyBinding` / `verifyMeterKey` Beyond P-256 EVSE Pilot (Done)
Specified and implemented generalized measurement-key binding and historical evidence verification in
[SPECIFICATION.md](SPECIFICATION.md) sections `8.8` (resolving open point 1), `14.1`, and `14.2`, `WWCP_POI3`,
`WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Deterministic source & format selection:** Explicit `meterSource` selection (`"evse-meter"` default,
  `"station-meter"` for `chargingStation.energyMeters`, `"charging-station"` for stations signing measurements via
  `chargingStation.publicKeys` / `signatureMethods` / `serialNumber` with zero cross-source or party-key fallback) and
  case-insensitive normalization + matching of `signatureMethods` (`OCMF`, `EDL40`, `AlfenCrypt01`, `AlfenCrypt03`,
  `ChargePointCrypt01`, `EMHCrypt01`, `MennekesCrypt01`, `PCDF`, or trimmed custom formats; `unsupported-signature-method`
  refusal).
* **Multi-curve, post-quantum & X.509 PKI anchoring:** Supports all COSE `EC2` curves (`P-256`, `P-384`, `P-521`,
  `secp256k1`, `brainpoolP256r1/320r1/384r1/512r1` -> `"spki-der"` + `"cose-key"`), non-COSE metrology prime curves
  (`secp192r1/192k1/224r1/224k1`, `brainpoolP256t1/320t1/384t1/512t1` compressed or uncompressed -> canonical
  uncompressed `"spki-der"`), `Ed25519` / `Ed448` (`OKP`), and `ML-DSA-44/65/87` (`AKP`), plus strict DER X.509
  `certificateChain` verification, validity capping (`evidence.validUntil <= cert.notAfter`), local `trustedCertificates`
  anchoring (`certificateTrust`: `"none"` / `"chain-verified"` / `"ca-anchored"`), and 22 new golden vectors in
  `poi-verifier.json` (`POIPrices/meter-key-vectors.json`). The chain obeys fixed X.509 rules (14.1): at most 4
  certificates, each once, X.509 v3 of one signature algorithm and single extensions, only understood extensions
  critical, `pathLenConstraint` (of a caller-trusted issuing CA too), no CA as end-entity certificate, SHA-2 signatures by
  keys of the verifier's `acceptedCertificateAlgorithms` (EC P-256/384/521 and brainpool r1, EdDSA, ML-DSA, RSA of at
  least 2048 bits by default); revocation stays with the roaming network and the caller's `revocations` (14.2).

### 3.2 ✅ Promote QI-Digital Metrological Documents (`Example A14`) to a Specified Profile & `ChargyWebApp`-Ready Verifier (Done)
Specified and implemented the formal QI-Digital metrological companion profile and offline/online bundle verifier in
[concepts/QIDigital.md](concepts/QIDigital.md), [SPECIFICATION.md](SPECIFICATION.md) sections `8.4`, `14.10`, and
`14.11` (resolving open point 1 of `14.1`), `WWCP_POI3`, `WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Companion profile & `?conformityAssessmentBodyIds=` station proofs:** Documented canonical JSON envelope/signature/digest
  rules for `DigitalCertificateOfConformity` (Modules B/D/D1/E/E1/F/F1/G/H/H1), `DigitalDeclarationOfConformity`, and
  `DigitalCalibrationCertificate` in [concepts/QIDigital.md](concepts/QIDigital.md) and [SPECIFICATION.md](SPECIFICATION.md)
  section `14.10`, and added optional `?conformityAssessmentBodyIds=` (`8.4`, HTTP + WebSocket `chargingStationProof`) so
  compact station proofs reveal RNO-attested `ConformityAssessmentBody` skeletons even when external QI-Digital
  documents are not listed in legacy `certificateIds`.
* **Cross-language bundle verifier & `POIClient.qiDigital`:** Implemented `VerifiedQIDigitalBundle` (`WWCP_POI3`) and
  `verifyQIDigitalBundle` / `parseQIDigitalDocument` / `qiDigitalBodyIds` / `POIClient.qiDigital` (`WWCP_POI.TS`) with
  `complianceLevel` classification (`"full-metrological-chain"`, `"conformity-assessed"`, `"calibrated"`, `"partial"`),
  conservative `validUntil` clamping across RNO attestations and issuer signing keys, target meter/station resolution
  (`evse-meter`, `station-meter`, `charging-station`), and policy checks (declared certificates, passing calibration
  conformity, `recalibrationDue`, caller-supplied key revocations), pinned by 16 new `bundles` golden vectors in
  `poi-qidigital.json` (64 total QI-Digital vectors).

### 3.3 ✅ Optional Signed Operational Status Statements (Done)
Specified and implemented optional CPO-signed operational status statements, privacy-preserving reservation commitments,
checkpoint Merkle inclusion proofs, and deterministic AFIR/SLA availability verification in
[SPECIFICATION.md](SPECIFICATION.md) sections `4.1`, `8.8` (resolving open point 4), `10.1`, `11.6`, `12.6`, `12.7`
(resolving open point 3), and `14.11`, `WWCP_POI3`, `WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Zero-overhead optional signing & privacy-preserving reservations (`statusStatement/v1`, `statusReservation/v1`):**
  Keeps unsigned low-latency WebSocket runtime status pushes completely unchanged when no `StatusStatementSigners` are
  configured, while allowing CPO keys (`statusStatements` usage) to sign hash-chained per-entity (`ChargingPool`,
  `ChargingStation`, `EVSE`) status transitions and opaque `holderCommitment` reservation proofs without exposing driver
  PII.
* **Checkpoint Merkle anchoring, peer sync & exact integer AFIR availability (`statusStatementProof/v1`, `14.11`):**
  Rolls up pending status statements into optional `Checkpoint.statusStatements` RFC 9162 Merkle trees (omitted when
  `@size == 0` for 100 % backward compatibility), verifies witness co-signatures and store/HTTP/WebSocket/`RoamingNetworkPeer`
  sync, and computes exact integer-millisecond point-in-time status (`TryVerifyStatusStatements` / `verifyStatusStatements`)
  plus windowed availability (`VerifiedStatusAvailability` / `verifyStatusAvailability` / `POIClient.statusStatements` —
  `upMs`, `downMs`, `unknownMs`, `availabilityBasisPoints`, signing-key `notAfter` clamping, `requireCompleteCoverage`),
  pinned by 38 golden vectors in `poi-status.json`.

---

## WP 4: Discovery, Key Lifecycle, and Long-Term Verifiability (Priority 4)

> [!IMPORTANT]
> Without durable retention of `keyStatements` and `PriceStatements` across history compaction and epoch transitions,
> saved trust anchors and historical session receipts lose offline verifiability over time.

### 4.1 ✅ Signed Trust Lists and Witness Discovery (Done)
Specified and implemented curator-signed roaming-network trust-anchor and witness discovery lists plus review-before-trust
materialization in [SPECIFICATION.md](SPECIFICATION.md) sections `8.8` (resolving open point 2), `10.7` (resolving open
point 2), `13.4`, and `14.12` (resolving open point 3), `WWCP_POI3`, `WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Curator quorum, anti-rollback & anti-Sybil invariants (`trustList/v1`, `trustListCuratorAnchor/v1`):** Curators (such
  as National Access Points, metrology authorities, consumer associations, or fleet operators) sign monotonic `sequence` /
  `previous`-chained discovery lists with M-of-N identity-key quorums (`max(curator.minConsensus, issuer.minConsensus)`),
  strictly forbidding shared witness keys across distinct `organization` claims, RNO/witness key collisions, wildcard `"*"`
  scopes, and non-public/non-HTTPS endpoints; hubs optionally serve configured lists at `GET ~/trustLists` and
  `GET ~/trustLists/{issuerId}` (`POI_API.TrustLists.cs`) while `POIClient.trustList` fails over across `curator.urls`.
* **Review-before-trust diffing & explicit materialization:** `TrustListReview` (`WWCP_POI3`) and
  `reviewTrustList` + `applyTrustListSelection` (`WWCP_POI.TS`) compute deterministic SHA-256 `curatorFingerprint`,
  `policyId`, `witnessFingerprint`, and `listDigest` values, classify entries against local trust (`"new"`, `"unchanged"`,
  `"updated"`, `"quorum-downgrade-warning"`, `"organization-conflict-warning"`), import zero entries on an empty selection,
  refuse warning imports unless `allowWarnings` is explicitly set, and materialize selected `TrustAnchor`s, checkpoint
  `TrustedWitness` sets, and `WitnessPublicationPolicy` objects — pinned by 32 golden vectors in `poi-discovery.json`.

### 4.2 ✅ Retention Across Compaction, Erasure, and Epochs (Done)
Specified and implemented long-term retention across compaction, GDPR erasure, and cryptographic epoch transitions in
[SPECIFICATION.md](SPECIFICATION.md) sections `8.4`, `8.6`, `8.8` (resolving open points 5 & 9), `10.6`, `10.7`
(resolving open point 1), `11.6` (resolving open points 1 & 2), `12.7` (resolving open point 1), and `14.12`–`14.14`,
`WWCP_POI3`, `WWCP_POI.TS`, and `WWCPPOIConformanceTests`:
* **Durable `keyStatements` chain (`8.6`, `8.8` point 9, `10.6`):** Retains all historical `RoamingNetworkKeyStatement`s
  across `Compact()` (`SnapshotJSON` `"keyStatements"`) and across closed epochs (`TryStartNextEpoch` / `startNextEpoch`)
  so `GET ~/RNs/{RN_Id}/keyStatements?maxCount=` continuously bridges older pinned trust anchors to current keys.
* **Archived statements & GDPR Art. 17 archive redaction (`10.6`, `10.7` point 1, `12.7` point 1):** Embeds immutable
  `checkpointPriceStatements` and `checkpointStatusStatements` inside `archiveSegment/v1` with transparent `Archive`
  lookup fallback, and implements `ArchiveSegmentRedactor` (`WWCP_POI3`) and `redactArchiveSegment` /
  `verifyArchiveSegment` (`WWCP_POI.TS`) replacing `base.roamingNetwork` with `base.prunedRoamingNetwork` and affected
  commits with `redacted` stubs while keeping base `effectiveTree` ETags and checkpoint `commits` Merkle roots
  cryptographically verifiable.
* **Post-quantum checkpoint evidence records & emergency epoch recovery (`11.6` points 1 & 2, `14.13`, `14.14`):**
  Implements RFC 4998-style `CheckpointEvidenceRecord` (`checkpointEvidenceRecord/v1`, `sha384` / `sha512`, renewal
  chaining via `previousRecordDigest`, counting only signatures in algorithms the verifier accepts, post-quantum ones by
  default) and witness-anchored `EpochRecovery` (`epochRecovery/v1`, surviving holder +
  independent witness organization quorums, byte-for-byte infrastructure preservation check, review-before-trust output).
* **General proofs of absence (`8.4`, `8.8` point 5, `14.12`):** Generalizes ordinal bounding-leaf non-inclusion proofs
  (`empty-array`, `complete-array`, `before-first`, `after-last`, `between-adjacent`, and `absentAncestor`) across all
  `effectiveTree` child arrays via `TryGetAbsenceProof` / `VerifiedAbsenceProof`, `GET ~/RNs/{RN_Id}/absenceProof` +
  WebSocket `absenceProof`, and `buildAbsenceProof` / `verifyAbsenceProof` / `POIClient.absenceProof` — pinned by 42
  golden vectors in `poi-lifecycle.json`.

---

## WP 5: TypeScript Parity, Conformance Expansion, and EV Taler Phase 3 (Priority 5)

### 5.1 ✅ Remaining TypeScript Port Gaps & Merge Conformance Vectors (Done)
Specified `effectiveLastChanges` floors and completed 100 % functional parity in `WWCP_POI.TS` and
`WWCPPOIConformanceTests`:
* **Deterministic three-way merges (`5.3`) in `WWCP_POI.TS`:** Ported deterministic three-way merge calculation (virtual
  merge bases with `@conflict` markers, element-by-element array merges, broken precondition and revoked-key conflict
  detection, auto-merging branching `History`, and merge-commit verification in both `History` and `selectCanonicalHead`),
  pinned by `history-merges` golden vectors in `poi-histories.json`.
* **Effective templates for `ParkingSpace` and `GridConnectionPoint` energy meters (`9.2`):** Implemented
  `effectiveParkingOperator` and `effectiveGridOperator` in `WWCP_POI.TS`, removing the last template refusal and pinning
  `effectiveTree` digest parity in `history-effective-templates` (`poi-histories.json`).
* **Normative `effectiveLastChanges` floors (`8.8` point 3):** Specified effective `lastChange` floors normatively in
  [SPECIFICATION.md](SPECIFICATION.md) section `8.1` and resolved open point 3 of section `8.8`.

### 5.2 EV Taler Phase 3 in `CSMSCLI` & Remaining Hub Hardening
* **`CSMSCLI` integration ([concepts/EVTaler.md](concepts/EVTaler.md) section 11 points 10 & 11):** Implement
  `IEVTalerChargingControl`, the dynamic OCPP 2.1 TOTP QR web-payment page, standardized QR query parameters for native
  wallets, and persistent EV Taler session state across process restarts.
* **✅ Remaining `RoamingHubCLI` hardening (`POI3-ISSUES.md`) — Done:**
  * Lenient outbound TLS revocation checks (`JudgeServer`, 3 s timeout) enabled on OCPI peers, Mobilithek pushes,
    POI peer hubs, and `WWCP_POI` clients (`S30`: `WWCP_OCPI` `face8ab5`, `WWCP_DatexII` `e9271f1`, `WWCP_POI`
    `69d95d2`, `RoamingHub` `7c12df7` & `7474ad0`).
  * Startup compaction-witness wait check (`W2`: `WWCP_POI` `a47cd38`, `RoamingHub` `4021412`).
  * OCPI 2.2.1/2.3.0 `POI3` export uses store time rather than stale `changeSet.createdAt` for `date_from`
    (`S5`/`O13`: `WWCP_OCPI` `114115ce`).
  * HSTS headers (`Strict-Transport-Security`) emitted on JSON API routes, SSE event streams, and pipeline refusals
    in `WWCP_Node` (`WWCPNode.CommonSecurityHeaders`), with `NodeArguments.Web` wired in all 9 node CLIs (`S13`).
