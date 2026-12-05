# QI-Digital: Verifiable Metrological Certificates and Declarations Against a Roaming Network

*Companion profile specification for WWCP POI 3 (normative verification rules in [SPECIFICATION.md](../SPECIFICATION.md)
sections 8.4 and 14.10; walkthrough in [Example A14](../examples/exampleA14.md); reference implementations in
`WWCP_POI3` and `@open-charging-cloud/wwcp-poi`).*

**In short.** An energy meter or measurement-signing charging station comes with legally relevant metrological papers:
the **digital certificates of conformity** (`D-CoC`) of a notified body (e.g. EU-type examination under Module B and
quality-system approval under Module D of the Measuring Instruments Directive, Directive 2014/32/EU), the manufacturer's
**digital EU declaration of conformity** (`DDoC`, Decision 768/2008/EC, Annex III), and, for the individual physical
device, a **digital calibration certificate** (`DCC`) of an accredited calibration laboratory. Instead of inventing a
parallel PKI or embedding multi-kilobyte calibration reports into every roaming-network snapshot, each issuer signs its
QI-Digital JSON-LD document with its own `signingKeys` registered in the WWCP POI roaming network (`certificates` for
notified bodies and calibration laboratories, `models` for manufacturers). Any verifier — including an EV driver's
smartphone or transparency software (`ChargyWebApp`) holding only the roaming network's pinned trust anchor and a compact
charging station proof — verifies the signatures, notified-body accreditations, model/hardware/firmware coverage,
declaration cross-references, and live serial-number / calibration status offline.


## 1. Architecture and Separation of Concerns

| Layer | Where it lives | Who signs it | What it proves |
|---|---|---|---|
| **Roaming network registry** | `RoamingNetwork` / `ChargingStationProof` ([8.4](../SPECIFICATION.md#84-proofs)) | RNO quorum (`party`), manufacturers (`models`), CABs (`certificates`), CPO (`infrastructure`) | Which manufacturers, models (`hardwareRevisions`, `firmwareVersions`), conformity assessment bodies (`notifiedBodyNumber`, `notifiedFor`, `signingKeys`), stations, and meters (`serialNumber`, `publicKeys`) exist at runtime |
| **Digital Certificate of Conformity (`D-CoC`)** | External JSON-LD (`digitalCertificateOfConformity/v1`) | `ConformityAssessmentBody` (`certificates` usage) | Module `B`, `F`, `F1` or `G` conformity of a model in stated revisions/firmware, or Module `D`, `D1`, `E`, `E1`, `H` or `H1` approval of a manufacturer's quality system (e.g. `MI-003`) |
| **Digital EU Declaration of Conformity (`DDoC`)** | External JSON-LD (`digitalDeclarationOfConformity/v1`) | `ChargingStationManufacturer` or `EnergyMeterManufacturer` (`models` usage) | Manufacturer's EU conformity declaration under Union harmonisation acts (e.g. `MID`, `EMC`, `RoHS`), binding the specific `D-CoC`s of named notified bodies |
| **Digital Calibration Certificate (`DCC`)** | External JSON-LD (`digitalCalibrationCertificate/v1`) | Calibration laboratory (`ConformityAssessmentBody`, `certificates` usage) | Calibration or verification results (D-SI quantities, uncertainties, tolerance limits, pass/fail conformity, `recalibrationDue`) of one physical `EnergyMeter` or `ChargingStation` identified by runtime ID, model, revisions, and exact `serialNumber` |


## 2. Canonical Envelope, Signature Input, and Digest

Every QI-Digital document is a strict JSON object with no unknown properties, timestamps formatted in UTC to the
millisecond (`yyyy-MM-ddTHH:mm:ss.fffZ`), and numbers without trailing fractional zeros as Styx canonical JSON holds
them:

- **Contexts:**
  - `DigitalCertificateOfConformity`: `"https://open.charging.cloud/contexts/wwcp/qiDigital/digitalCertificateOfConformity/v1"`
  - `DigitalDeclarationOfConformity`: `"https://open.charging.cloud/contexts/wwcp/qiDigital/digitalDeclarationOfConformity/v1"`
  - `DigitalCalibrationCertificate`: `"https://open.charging.cloud/contexts/wwcp/qiDigital/digitalCalibrationCertificate/v1"`
- **`signature` (`QIDigitalSignature`):** `{ "signedAt", "algorithm", "keyId", "value" }`, where `algorithm` is a
  canonical COSE signature algorithm name of section 4 (`Ed25519`, `Ed448`, `ES256`, `ES384`, `ES512`, `ML-DSA-44`,
  `ML-DSA-65`, `ML-DSA-87`, …), `keyId` is the lowercase SHA-256 thumbprint (`@id`) of an authorized signing key of the
  issuer, and `value` is nonempty canonical standard Base64.
- **Signature input:** Styx canonical JSON UTF-8 bytes of `{ "@context", ...content, "signature": { "signedAt",
  "algorithm", "keyId" } }` (i.e. `signature.value` omitted).
- **Document `digest`:** lowercase 64-hex-digit SHA-256 over the signature input bytes.
- **Signing-key temporal and usage rules:** `keyId` MUST belong to the document's issuer in the roaming network (or
  verified station proof), MUST allow the document's required usage (`"certificates"` for `D-CoC` and `DCC`, `"models"`
  for `DDoC`), MUST be valid at `signature.signedAt`, and, when an evaluation timestamp `at` is supplied, MUST be valid
  at `at` (and not revoked at `signature.signedAt` or `at` under caller revocation policy).


## 3. Document Schemas and Individual Verification

### 3.1 Digital Certificate of Conformity (`D-CoC`)

Follows the PTB / NoBoMet D-CoC structure under Decision 768/2008/EC, Annex II:

- **Required fields:** `@context`, `@id`, `module` (`"B"`, `"D"`, `"D1"`, `"E"`, `"E1"`, `"F"`, `"F1"`, `"G"`, `"H"`,
  `"H1"`), `legislation` (`{ name, act? }`), `conformityAssessmentBodyId`, `notifiedBodyNumber` (exact 4 ASCII digits),
  `validFrom`, plus:
  - for **model modules** (`B`, `F`, `F1`, `G`): `model` (`{ type: "ChargingStationModel" | "EnergyMeterModel",
    manufacturerId, modelId, hardwareRevisions, firmwareVersions }`) and **no** `manufacturer`;
  - for **quality-system modules** (`D`, `D1`, `E`, `E1`, `H`, `H1`): `manufacturer` (`{ type:
    "ChargingStationManufacturer" | "EnergyMeterManufacturer", manufacturerId, scope }`, e.g. `scope: ["MI-003"]`) and
    **no** `model`.
- **Optional fields:** `revision` (integer ≥ `0`, default `0`), `validUntil` (`> validFrom`), `standards`,
  `characteristics` (`QIDigitalQuantity[]`), `conclusion` (I18N), `conditions` (`I18N[]`), `documentURL` (`http`/`https`),
  `comment` (I18N), `signature`.
- **Verification against network / station proof at `at`:**
  1. `conformityAssessmentBodyId` exists in `conformityAssessmentBodies`, its `notifiedBodyNumber` equals the
     certificate's `notifiedBodyNumber`, and its `notifiedFor` contains `legislation.name`.
  2. When `at` is given, `validFrom <= at` and (`validUntil` absent or `at <= validUntil`).
  3. For model modules, `model` names a registered manufacturer and model of that kind, and every listed hardware
     revision and firmware version is declared on that model; for quality-system modules, `manufacturer` names a
     registered manufacturer of that kind.
  4. `signature` verifies with a `"certificates"` signing key of the body.
- **Equipment coverage (`cover(item)` / `TryCover(item)`):**
  - Model modules require `item` to match `type`, `manufacturerId` and `modelId` (case-insensitively on IDs) and its
    runtime `hardwareRevision` and `firmwareVersion` (exact ordinal match) to be listed in `model`.
  - Quality-system modules require `item` to match manufacturer type and `manufacturerId`, and at least one category in
    `scope` to cover `item.type` (`"MI-003"` covers `"EnergyMeter"`).

### 3.2 Digital EU Declaration of Conformity (`DDoC`)

Follows Decision 768/2008/EC, Annex III:

- **Required fields:** `@context`, `@id`, `model` (`QIDigitalModel`), `legislations` (non-empty distinct list of
  `{ name, act? }`), `placeOfIssue`, `signatory` (`{ name, role?, mainSigner? }`).
- **Optional fields:** `standards`, `notifiedBodies` (`{ conformityAssessmentBodyId, notifiedBodyNumber, module?,
  certificateId?, intervention? }[]`), `additionalInformation` (I18N), `signature`.
- **Verification against network / station proof at `at`:**
  1. `model` verifies against the manufacturer and model in the network / proof.
  2. `signature` verifies with a `"models"` signing key of `model.manufacturerId`.
  3. Every entry in `notifiedBodies` names an existing `ConformityAssessmentBody` in the network / proof with that exact
     4-digit `notifiedBodyNumber`.
- **Cross-verification against a `D-CoC` (`verifyCertificate` / `TryVerify(certificate)`):**
  1. `notifiedBodies` contains an entry naming `certificate.id` (case-insensitively), with matching
     `conformityAssessmentBodyId`, `notifiedBodyNumber`, and (when stated on the entry) `module`.
  2. `certificate.legislation.name` is one of `legislations[*].name`.
  3. A quality-system `D-CoC` approves `model`'s manufacturer and includes `model`'s product kind in `scope`; a model
     `D-CoC` is for `model` and covers **every** hardware revision and firmware version listed on `DDoC.model`.

### 3.3 Digital Calibration Certificate (`DCC`)

Follows the PTB DCC schema in D-SI units:

- **Required fields:** `@context`, `@id`, `countryCode` (ISO 3166-1 alpha-2 uppercase), `calibrationLaboratoryId`,
  `item` (`{ type: "ChargingStation" | "EnergyMeter", id, manufacturerId?, modelId?, serialNumber?, hardwareRevision?,
  firmwareVersion? }`), `beginPerformanceDate`, `endPerformanceDate` (`>= beginPerformanceDate`), `performanceLocation`
  (`"Laboratory"`, `"Customer"`, `"LaboratoryBranch"`, `"CustomerBranch"`, `"Other"`), `respPersons` (≥ 1, at most one
  `mainSigner: true`), `measurementResults` (≥ 1, each with ≥ 1 `DCCResult` of ≥ 1 `QIDigitalQuantity`).
- **Optional fields:** `calibrationLaboratoryCode`, `customer`, `orderNumber`, `statements`, `recalibrationDue`
  (`> endPerformanceDate`), `comment`, `signature`.
- **Verification against network / station proof at `at`:**
  1. `calibrationLaboratoryId` exists in `conformityAssessmentBodies` (an accredited calibration laboratory need not have
     a `notifiedBodyNumber` or `notifiedFor`), and `signature` verifies with a `"certificates"` signing key of that body.
  2. `item` matches the **effective runtime entity** (`ChargingStation` or `EnergyMeter`) in the network / station proof
     across `manufacturerId`, `modelId`, exact `serialNumber`, `hardwareRevision`, and `firmwareVersion`. Replacing a
     meter, changing its serial number, or updating its firmware invalidates the `DCC` binding immediately.
- **Derived status:**
  - `passes`: `true` iff at least one measured `QIDigitalQuantity` states `conformity` and every stated `conformity` is
    `"Pass"`.
  - `isDueAt(at)`: `true` iff `recalibrationDue` is present and `at >= recalibrationDue`.


## 4. Compact Charging Station Proofs for Client Apps (`ChargyWebApp`)

A baseline `ChargingStationProof` ([8.4](../SPECIFICATION.md#84-proofs)) includes the station's manufacturer/model, its
energy meters' manufacturers/models, and only those `conformityAssessmentBodies` whose model `certificates` are listed
in `certificateIds` on the station or its meters. Because external `DCC` calibration laboratories (such as `EM-LAB` in
[Example A14](../examples/exampleA14.md)) and external `D-CoC` notified bodies may have no legacy `ConformityCertificate`
referenced in `certificateIds`, POI 3 supports requesting additional body skeletons directly in the station proof:

- **Extracting required body IDs:** `qiDigitalBodyIds(documents)` /
  `VerifiedQIDigitalBundle.RequiredConformityAssessmentBodyIds(documents)` inspects a set of QI-Digital JSON documents
  and returns the sorted distinct `ConformityAssessmentBody` IDs referenced by `conformityAssessmentBodyId`,
  `notifiedBodies[*].conformityAssessmentBodyId`, and `calibrationLaboratoryId`.
- **Fetching the proof:**
  - **HTTP:** `GET ~/RNs/{RN_Id}/.../proof?conformityAssessmentBodyIds=EM-LAB,PTB` (comma-separated).
  - **WebSocket:** `chargingStationProof { EVSEId | chargingStationId, hashAlgorithm?, conformityAssessmentBodyIds?: ["EM-LAB", "PTB"] }`.
  - **`POIClient` (`@open-charging-cloud/wwcp-poi`):** `client.qiDigital({ evseId }, documents, options)` extracts the
    required body IDs automatically, fetches the attested station proof from the trust anchor's mirrors, and verifies
    both the station proof and the QI-Digital bundle in one call.

Each requested body that exists in the roaming network is included as a partial leaf in
`roamingNetwork.conformityAssessmentBodies` (with its `certificates` child array partial if the station/meters reference
any of its certificates, or pruned as `{ "@merkleRoot", "@size" }` otherwise), proven up to the RNO-quorum-attested
`effectiveTree` root.


## 5. Bundle Verification (`VerifiedQIDigitalBundle` / `verifyQIDigitalBundle`)

Given a trust source (`RoamingNetwork`, an evaluated `VerifiedChargingStation`, or `(TrustAnchor | TrustContext,
ChargingStationProof)`), a non-empty list of QI-Digital `documents`, evaluation time `at`, an optional equipment target
(`evseId`, `chargingStationId`, `meterSource`: `"evse-meter"` | `"station-meter"` | `"charging-station"`, `meterId`),
and an optional policy (`requireTypeExamination`, `requireQualitySystemApproval`, `requireDeclarationOfConformity`,
`requireCalibrationCertificate`, `requireCompleteDeclarationCertificates` = `true`, `requirePassingCalibration` =
`true`, `requireNotDueForRecalibration` = `true`, `revocations`):

1. **Polymorphic parse & uniqueness:** Every document parses via its `@context`; empty bundles and duplicate documents
   of the same `(kind, @id)` (case-insensitive `@id`) are refused.
2. **Individual & revocation checks:** Every document verifies against the trust source at `at`, and its signing key
   (`signature.keyId`) MUST NOT be revoked at `signature.signedAt` or `at`.
3. **Target resolution:**
   - When an equipment selector is given, the effective target item (`QIDigitalItem`) is resolved deterministically using
     the same source rules as section `14.1` (`"evse-meter"` default when `evseId` is given; `"station-meter"` for
     `chargingStation.energyMeters`; `"charging-station"` when only `chargingStationId` is given without `meterId`, or
     when `meterSource == "charging-station"`).
   - Otherwise, if one or more `DCC`s are present, all `DCC`s MUST name the same `(type, id)` item and that runtime item
     becomes `targetItem`.
4. **Cross-document & coverage checks:**
   - Every `DDoC` cross-verifies every `certificateId` named in its `notifiedBodies` that is present in `documents`; when
     `requireCompleteDeclarationCertificates` is `true`, every `certificateId` named by a `DDoC` MUST be present in
     `documents`.
   - When `targetItem` is present, every `DCC` MUST be for `targetItem`, every `D-CoC` MUST cover `targetItem`, and
     every `DDoC.model` MUST cover `targetItem`.
5. **Calibration health & completeness policy:**
   - When `requirePassingCalibration` is `true`, every `DCC` MUST satisfy `passes == true`.
   - When `requireNotDueForRecalibration` is `true`, every `DCC` MUST satisfy `!isDueAt(at)`.
   - Policy flags `requireTypeExamination`, `requireQualitySystemApproval`, `requireDeclarationOfConformity`, and
     `requireCalibrationCertificate` refuse bundles missing the corresponding verified document class.
6. **Result (`VerifiedQIDigitalBundle`):**
   - `trustSource`: `"roaming-network"` or `"station-proof"`.
   - `complianceLevel`:
     - `"full-metrological-chain"`: `targetItem` is proven by a passing non-due `DCC`, a `DDoC`, and a model `D-CoC`
       (`B`, `F`, `F1`, `G`) — plus a quality-system `D-CoC` (`D`, `D1`, `E`, `E1`, `H`, `H1`) whenever no standalone
       product-verification module (`F`, `F1`, `G`) is present;
     - `"conformity-assessed"`: at least one `DDoC` and at least one `D-CoC` verify (without full `DCC` chain);
     - `"calibrated"`: at least one `DCC` verifies (without full `DDoC` + `D-CoC` chain);
     - `"partial"`: any other valid subset (e.g. a single `D-CoC` or `DDoC`).
   - `validUntil`: conservative minimum across the station proof's `verification.validUntil` (when `"station-proof"`),
     every `D-CoC.validUntil`, every `DCC.recalibrationDue` (when `requireNotDueForRecalibration` is `true`), and every
     signing key's `notAfter`.
