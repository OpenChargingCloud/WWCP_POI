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
QI-Digital JSON-LD document, a calibration laboratory also the XML calibration certificate of the PTB, with its own
`signingKeys` registered in the WWCP POI roaming network (`certificates` for notified bodies, `calibrationCertificates`
for calibration laboratories, `models` for manufacturers). Any verifier — including an EV driver's
smartphone or transparency software (`ChargyWebApp`) holding only the roaming network's pinned trust anchor and a compact
charging station proof — verifies the signatures, notified-body accreditations, model/hardware/firmware coverage,
declaration cross-references, laboratory accreditations, and live serial-number / calibration status offline.


## 1. Architecture and Separation of Concerns

| Layer | Where it lives | Who signs it | What it proves |
|---|---|---|---|
| **Roaming network registry** | `RoamingNetwork` / `ChargingStationProof` ([8.4](../SPECIFICATION.md#84-proofs)) | RNO quorum (`party`, also `notifiedFor` and `accreditations`), manufacturers (`models`), CABs (`certificates`), CPO (`infrastructure`) | Which manufacturers, models (`hardwareRevisions`, `firmwareVersions`), conformity assessment bodies (`notifiedBodyNumber`, `notifiedFor`, `signingKeys`), calibration laboratories (`accreditations`, `signingKeys`), stations, and meters (`serialNumber`, `publicKeys`) exist at runtime |
| **Digital Certificate of Conformity (`D-CoC`)** | External JSON-LD (`digitalCertificateOfConformity/v1`) | `ConformityAssessmentBody` (`certificates` usage) | Module `B`, `F`, `F1` or `G` conformity of a model in stated revisions/firmware, or Module `D`, `D1`, `E`, `E1`, `H` or `H1` approval of a manufacturer's quality system (e.g. `MI-003`) |
| **Digital EU Declaration of Conformity (`DDoC`)** | External JSON-LD (`digitalDeclarationOfConformity/v1`) | `ChargingStationManufacturer` or `EnergyMeterManufacturer` (`models` usage) | Manufacturer's EU conformity declaration under Union harmonisation acts (e.g. `MID`, `EMC`, `RoHS`), binding the specific `D-CoC`s of named notified bodies |
| **Digital Calibration Certificate (`DCC`)** | External JSON-LD (`digitalCalibrationCertificate/v1`) | Calibration laboratory (`CalibrationLaboratory`, `calibrationCertificates` usage) | Calibration or verification results (D-SI quantities, uncertainties, tolerance limits, pass/fail conformity, `recalibrationDue`) of one physical `EnergyMeter` or `ChargingStation` identified by runtime ID, model, revisions, and exact `serialNumber`, by an accredited laboratory |
| **Calibration Certificate of the PTB (`ptbCalibrationCertificate`)** | External XML of the PTB (DCC 3.4.0-rc.4, D-SI 2.3.0), XML signature | Calibration laboratory (`CalibrationLaboratory`, `calibrationCertificates` usage), its key as `dsig11:DEREncodedKeyValue` | The same as a `DCC`, as the laboratory's software writes it: the item by the reference types `wwcp_*`, the due date by a statement `wwcp_recalibrationDue` |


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
  verified station proof), MUST allow the document's required usage (`"certificates"` for `D-CoC`,
  `"calibrationCertificates"` for `DCC`, `"models"` for `DDoC`), MUST be valid at `signature.signedAt`, and, when an evaluation timestamp `at` is supplied, MUST be valid
  at `at` (and not revoked at `signature.signedAt` or `at` under caller revocation policy).
- The XML calibration certificate of the PTB is no JSON-LD document: its text, digest and signatures are those of
  section 3.4.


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
  1. `calibrationLaboratoryId` is a `CalibrationLaboratory` of the network or of the station proof, requested there by
     `calibrationLaboratoryIds` (`The calibration laboratory '<labId>' of the digital calibration certificate '<id>' is
     not one of the roaming network '<roamingNetworkId>'!`), and `signature` verifies with a `"calibrationCertificates"`
     signing key of that laboratory (section 2). A conformity assessment body is no laboratory, also where it has the
     same `@id`.
  2. **Accreditation:** a `calibrationLaboratoryCode` is the `number`, compared without case (SPECIFICATION.md 2), of an
     accreditation of the laboratory whose `itemTypes` contain the type of `item` and which is valid at
     `signature.signedAt` (`validFrom <= signedAt <= validUntil`) (`The calibration laboratory code '<code>' of the
     digital calibration certificate '<id>' is no accreditation of the calibration laboratory '<labId>' for <a charging
     station | an energy meter> valid at <signedAt>!`), whatever the verifier requires; and, unless the verifier does
     not require an accredited calibration (`requireAccreditedCalibration`, section 5), the laboratory names such an
     accreditation (`The calibration laboratory '<labId>' names no accreditation for <a charging station | an energy
     meter> valid at <signedAt>!`). An accreditation that ended since does not withdraw a certificate signed while it
     held; without one, a laboratory's own calibration counts where the verifier does not require an accredited one.
  3. `item` matches the **effective runtime entity** (`ChargingStation` or `EnergyMeter`) in the network / station proof
     across `manufacturerId`, `modelId`, exact `serialNumber`, `hardwareRevision`, and `firmwareVersion`. Replacing a
     meter, changing its serial number, or updating its firmware invalidates the `DCC` binding immediately.
- **Derived status:**
  - `passes`: `true` iff at least one measured `QIDigitalQuantity` states `conformity` and every stated `conformity` is
    `"Pass"`.
  - `isDueAt(at)`: `true` iff `recalibrationDue` is present and `at >= recalibrationDue`.

### 3.4 Calibration Certificate of the PTB as XML (`ptbCalibrationCertificate`)

The digital calibration certificate of the PTB as its XML schema defines it, beside the JSON-LD `DCC` of 3.3: what a
laboratory's software (e.g. `DCC.NET`, `@vanaheimr/dcc`) issues anyway, signed by an XML signature with a signing key
the laboratory holds in the roaming network, so that no second PKI is needed. It is checked as a `DCC` is; where both
implementations must agree, the rules below are exact, and their checks run in the order given. Several errors at once
are reported by the first one in that order; sentences are quoted as both reference implementations refuse.

- **Text and bytes:** a certificate is handed over as a Unicode text; its bytes are its UTF-8 without a byte order
  mark, its `digest` is the lowercase hexadecimal SHA-256 of these bytes, and its XML is read from them. A reader MUST
  accept a certificate of up to 1 MiB, and MAY refuse a larger one. In a JSON test vector it is a JSON string.

**Reading it** (without a roaming network):

1. A text beginning with U+FEFF is refused (`The XML calibration certificate must not begin with a byte order
   mark!`), as is an XML declaration naming another `encoding` than `UTF-8`, compared without case (`The XML
   calibration certificate must be encoded in UTF-8!`).
2. It is read without a document type declaration, without resolving anything and without processing instructions
   but its XML declaration (`The XML calibration certificate is no well-formed XML!`, optionally followed by `: ` and
   the words of the parser, which are not compared).
3. Its root element is `{https://ptb.de/dcc}digitalCalibrationCertificate` (`The XML calibration certificate is no
   digital calibration certificate of the PTB!`) with the `schemaVersion` `3.4.0-rc.4` (`The XML calibration
   certificate must have the schema version '3.4.0-rc.4'!`).
4. It is valid against the XML schemas of DCC 3.4.0-rc.4, D-SI 2.3.0 and the XML signature syntax as the PTB
   publishes them (`The XML calibration certificate is not valid against the DCC 3.4.0-rc.4 schema!`, optionally
   followed by `: ` and the words of the validator, which are not compared).
5. Its identification `<id>` is the text of `dcc:administrativeData/dcc:coreData/dcc:uniqueIdentifier`, as it is: the
   schema (4.) already refuses white space at its ends.
6. It names its laboratory by exactly one `dcc:identification` of `dcc:coreData/dcc:identifications` whose `refType`
   contains the token `wwcp_calibrationLaboratoryId` (`The XML calibration certificate '<id>' must name its
   calibration laboratory exactly once by the reference type 'wwcp_calibrationLaboratoryId'!`); its `dcc:value` is the
   `@id` of the laboratory (`The calibration laboratory identification '<value>' of the XML calibration certificate
   '<id>' is invalid!`).
7. It names exactly one `dcc:item` in `dcc:administrativeData/dcc:items` (`The XML calibration certificate '<id>' must
   name exactly one item!`); its `dcc:subItems` are not looked at. The `dcc:identifications` of that item name its
   values by the tokens of their `refType`: `wwcp_chargingStationId`, `wwcp_energyMeterId`, `wwcp_manufacturerId`,
   `wwcp_modelId`, `wwcp_serialNumber`, `wwcp_hardwareRevision` and `wwcp_firmwareVersion`, each at most once,
   checked in this order (`The XML calibration certificate '<id>' names the reference type '<token>' more than
   once!`), and exactly one of the first two, which gives the type and `id` of the item (`The XML calibration
   certificate '<id>' must name its item by exactly one of 'wwcp_energyMeterId' and 'wwcp_chargingStationId'!`). Other
   tokens are not looked at. Their `dcc:value`s are read as the `item` of a `DCC` is (3.3), with its words; e.g. a model
   needs its manufacturer. `dcc:manufacturer`, `dcc:model` and the names of the item are for people and not compared.
8. It gives its `dcc:issueDate` (`The XML calibration certificate '<id>' must give its issue date!`), written
   `yyyy-MM-dd` without a time zone (`The issue date of the XML calibration certificate '<id>' must be written as
   yyyy-MM-dd!`), not before its `dcc:endPerformanceDate`, compared by their dates, a time zone left aside (`The issue
   date of the XML calibration certificate '<id>' must not be before its end performance date!`). XML signatures have
   no time of signing: the issue date stands for it.
9. The `dcc:statement`s of `dcc:administrativeData/dcc:statements` whose `refType` contains the token
   `wwcp_recalibrationDue` name when it is due again: at most one (`The XML calibration certificate '<id>' names more
   than one recalibration due date!`), with a `dcc:date` (`The recalibration due statement of the XML calibration
   certificate '<id>' must give its date!`) written `yyyy-MM-dd` without a time zone (`The recalibration due date of the
   XML calibration certificate '<id>' must be written as yyyy-MM-dd!`), after its end performance date (`The
   recalibration due date of the XML calibration certificate '<id>' must be after its end performance date!`). A
   `dcc:period` is not evaluated.
10. It is signed by one or two `ds:Signature`s, children of its root element, and holds no other (`The XML calibration
    certificate '<id>' must be signed by one or two signatures of its root element!`). Then each signature `<n>`, 1 for
    the first in document order:
    - its `ds:KeyInfo` holds exactly one `dsig11:DEREncodedKeyValue` (`http://www.w3.org/2009/xmldsig11#`), non-empty
      Base64 once XML white space is taken out, or exactly one `ds:KeyValue` holding exactly one `ds:RSAKeyValue` of a
      `ds:Modulus` and a `ds:Exponent`, in this order, each non-empty Base64 of a number other than zero, as DCC.NET
      writes an RSA key; and no other element (`The signature <n> of the XML calibration certificate '<id>' must give
      exactly one DER encoded key value or RSA key value and no other key information!`);
    - its `ds:SignatureMethod` is one of the table below (`The signature method '<uri>' of the signature <n> of the XML
      calibration certificate '<id>' is not supported!`);
    - its `ds:SignedInfo` is canonicalized by `http://www.w3.org/2001/10/xml-exc-c14n#` and holds one `ds:Reference`
      with `URI=""`, whose `ds:Transforms` are two: first `http://www.w3.org/2000/09/xmldsig#enveloped-signature`, of a
      certificate with one signature only, or `http://www.w3.org/2002/06/xmldsig-filter2` with one `XPath` of that
      namespace, `Filter="subtract"`, whose text without surrounding XML white space is `/*/ds:Signature`, `ds` bound to
      `http://www.w3.org/2000/09/xmldsig#`; then `http://www.w3.org/2001/10/xml-exc-c14n#` without inclusive namespaces;
      and whose `ds:DigestMethod` is the one of the table (`The signature <n> of the XML calibration certificate '<id>'
      must sign the whole document by one reference in exclusive canonicalization!`). This is the form DCC.NET and
      DCC.TS write, a single signature and the dual hybrid one; every other form is refused, also against signature
      wrapping.

| COSE algorithm, key | `ds:SignatureMethod` | `ds:DigestMethod` |
|---|---|---|
| `ES256` or `ESP256`, `EC2` P-256 | `http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256` | `http://www.w3.org/2001/04/xmlenc#sha256` |
| `ES384` or `ESP384`, `EC2` P-384 | `http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha384` | `http://www.w3.org/2001/04/xmldsig-more#sha384` |
| `ES512` or `ESP512`, `EC2` P-521 | `http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha512` | `http://www.w3.org/2001/04/xmlenc#sha512` |
| `ML-DSA-44`, `AKP` | `http://www.w3.org/2026/08/xmldsig-more#ml-dsa-44` | `http://www.w3.org/2001/04/xmlenc#sha256` |
| `ML-DSA-65`, `AKP` | `http://www.w3.org/2026/08/xmldsig-more#ml-dsa-65` | `http://www.w3.org/2001/04/xmlenc#sha512` |
| `ML-DSA-87`, `AKP` | `http://www.w3.org/2026/08/xmldsig-more#ml-dsa-87` | `http://www.w3.org/2001/04/xmlenc#sha512` |
| `ML-DSA-44-Ed25519`, `AKP` | `http://www.w3.org/2026/08/xmldsig-more#mldsa44-ed25519-sha512` | `http://www.w3.org/2001/04/xmlenc#sha512` |
| `RS256`, `RSA` | `http://www.w3.org/2001/04/xmldsig-more#rsa-sha256` | `http://www.w3.org/2001/04/xmlenc#sha256` |
| `RS384`, `RSA` | `http://www.w3.org/2001/04/xmldsig-more#rsa-sha384` | `http://www.w3.org/2001/04/xmldsig-more#sha384` |
| `RS512`, `RSA` | `http://www.w3.org/2001/04/xmldsig-more#rsa-sha512` | `http://www.w3.org/2001/04/xmlenc#sha512` |

An ECDSA signature value is `r || s` (IEEE P1363). `ML-DSA-44-Ed25519` is the composite of section 4 of the
specification (RFC 10073, label `COMPSIG-MLDSA44-Ed25519-SHA512`, empty context). The URIs under `…/2026/08/` are
registered by no W3C document; POI takes them as written here, and a URI the W3C registers for one of them will be a
new row, the old one staying valid. A key fits its row by its key type, its curve for `EC2`, and its `alg` if it names
one; an `RSA` key only with a modulus of at least 2048 bits (specification 4), signing RSASSA-PKCS1-v1_5. `Ed25519`,
`Ed448` and `PS256` to `PS512` are refused until both reference libraries write and read them alike (specification
14.15, point 4); `ES256K` and the Brainpool curves
(`ESB*`) have no row.

The **public key of a signing key** of a laboratory, as its `dsig11:DEREncodedKeyValue` gives it, is the DER of its
`SubjectPublicKeyInfo`: for `EC2` keys, as RFC 5480 says, `id-ecPublicKey` (`1.2.840.10045.2.1`) with the named curve
`secp256r1` (`1.2.840.10045.3.1.7`), `secp384r1` (`1.3.132.0.34`) or `secp521r1` (`1.3.132.0.35`) and the uncompressed
point `0x04 || x || y`; for `AKP` keys of `ML-DSA-44`, `ML-DSA-65` and `ML-DSA-87`, as RFC 9881 says, the OID
`2.16.840.1.101.3.4.3.17`, `.18` or `.19` without parameters and its `pub`; for `ML-DSA-44-Ed25519` the OID
`1.3.6.1.5.5.7.6.39` without parameters and its `pub`, the ML-DSA-44 public key followed by the Ed25519 one; for `RSA`
keys, as RFC 8017 says, `rsaEncryption` (`1.2.840.113549.1.1.1`) with `NULL` parameters and the `RSAPublicKey` of `n`
and `e`, each a DER `INTEGER` in its shortest form. A `ds:RSAKeyValue` gives this DER of its `ds:Modulus` and
`ds:Exponent`, read as unsigned big-endian numbers, leading zero bytes or not. The key is one and the same, in two
encodings.

**Verification against network / station proof at `at`:**

11. Its laboratory is a `CalibrationLaboratory` of the network or of the station proof, requested there by
    `calibrationLaboratoryIds` (`The calibration laboratory '<labId>' of the XML calibration certificate '<id>' is not
    one of the roaming network '<roamingNetworkId>'!`).
12. Each signature `<n>`, in document order:
    - its public key is, byte for byte, the one of a signing key `<keyId>` of the laboratory (`The public key of the
      signature <n> of the XML calibration certificate '<id>' is no signing key of the calibration laboratory
      '<labId>'!`), and the second signature is made by another key than the first (`The signatures of the XML
      calibration certificate '<id>' must be made by two different keys!`);
    - its `ds:SignatureMethod` is the one of the table for that key (`The signature method '<uri>' of the signature
      <n> of the XML calibration certificate '<id>' does not fit the key '<keyId>'!`);
    - the key is valid at every instant of the UTC day of the issue date, from `00:00:00.000Z` to `23:59:59.999Z`
      (`The signing key '<keyId>' of the calibration laboratory '<labId>' is not valid on the whole issue date
      <yyyy-MM-dd> of the XML calibration certificate '<id>'!`), and at `at` (`The signing key '<keyId>' of the
      calibration laboratory '<labId>' is not valid at <at>!`);
    - the key may sign `calibrationCertificates` (`The signing key '<keyId>' of the calibration laboratory '<labId>'
      may not sign 'calibrationCertificates', only '<usage>', …!`, its usages quoted and separated by `, `);
    - the signature verifies with this key of the network, never with the key the certificate embeds alone: the
      digest of its reference over the canonical document without its signatures, then its value over the canonical
      `ds:SignedInfo` (`The signature <n> of the XML calibration certificate '<id>' is invalid!`).
13. Its accreditation and its code, as for a `DCC` (3.3, point 2), valid on the whole issue date: a
    `dcc:calibrationLaboratory/dcc:calibrationLaboratoryCode` is the `number` of an accreditation of the laboratory
    for its type of item valid then (`The calibration laboratory code '<code>' of the XML calibration certificate
    '<id>' is no accreditation of the calibration laboratory '<labId>' for <a charging station | an energy meter> valid
    on <yyyy-MM-dd>!`); and, unless the verifier does not require it, the laboratory names such an accreditation
    (`The calibration laboratory '<labId>' names no accreditation for <a charging station | an energy meter> valid on
    <yyyy-MM-dd>!`).
14. Its item matches the effective runtime entity as the `item` of a `DCC` does (3.3, point 3), with its words.

**Derived status:**
- `passes`: `true` iff it states at least one conformity, as the text of a `dcc:conformity` or a token of a
  `dcc:conformityXMLList` anywhere in it, and every one is `pass`; `conditionalPass`, `noFail` and the others do not
  pass.
- `isDueAt(at)`: `true` iff it names a recalibration due date and `at` is not before that date at `00:00:00.000Z`.

**Reference types** (informative): the tokens above form the reference type namespace `wwcp`; a certificate SHOULD
declare it in `dcc:refTypeDefinitions` (`namespace` `wwcp`, `link` `https://open.charging.cloud/dcc/refTypes/wwcp`,
`release` `1.0.0`). It is not checked.


## 4. Compact Charging Station Proofs for Client Apps (`ChargyWebApp`)

A baseline `ChargingStationProof` ([8.4](../SPECIFICATION.md#84-proofs)) includes the station's manufacturer/model, its
energy meters' manufacturers/models, and only those `conformityAssessmentBodies` whose model `certificates` are listed
in `certificateIds` on the station or its meters; its `calibrationLaboratories` are pruned. Because external `D-CoC`
notified bodies may have no legacy `ConformityCertificate` referenced in `certificateIds`, and no content names a
calibration laboratory (such as `EM-LAB` in [Example A14](../examples/exampleA14.md)), POI 3 supports requesting both
directly in the station proof:

- **Extracting required IDs:**
  - `qiDigitalBodyIds(documents)` / `VerifiedQIDigitalBundle.RequiredConformityAssessmentBodyIds(documents)` inspects a
    set of QI-Digital JSON documents and returns the sorted distinct `ConformityAssessmentBody` IDs referenced by
    `conformityAssessmentBodyId` and `notifiedBodies[*].conformityAssessmentBodyId`.
  - `qiDigitalLaboratoryIds(documents, xmlDocuments)` /
    `VerifiedQIDigitalBundle.RequiredCalibrationLaboratoryIds(documents, XMLDocuments)` returns the sorted distinct
    `CalibrationLaboratory` IDs referenced by `calibrationLaboratoryId` and by the `wwcp_calibrationLaboratoryId` of XML
    calibration certificates (3.4); a certificate it cannot read names none.
- **Fetching the proof:**
  - **HTTP:** `GET ~/RNs/{RN_Id}/.../proof?conformityAssessmentBodyIds=PTB&calibrationLaboratoryIds=EM-LAB` (each
    comma-separated).
  - **WebSocket:** `chargingStationProof { EVSEId | chargingStationId, hashAlgorithm?, conformityAssessmentBodyIds?: ["PTB"], calibrationLaboratoryIds?: ["EM-LAB"] }`.
  - **`POIClient` (`@open-charging-cloud/wwcp-poi`):** `client.qiDigital({ evseId }, documents, options)` extracts the
    required IDs automatically, fetches the attested station proof from the trust anchor's mirrors, and verifies
    both the station proof and the QI-Digital bundle in one call.

Each requested body that exists in the roaming network is included as a partial leaf in
`roamingNetwork.conformityAssessmentBodies` (with its `certificates` child array partial if the station/meters reference
any of its certificates, or pruned as `{ "@merkleRoot", "@size" }` otherwise), each requested laboratory completely as a
leaf of a partial `roamingNetwork.calibrationLaboratories`, its accreditations and keys with it, both proven up to the
RNO-quorum-attested `effectiveTree` root. One the network does not hold is left out; the bundle verification then
refuses the document naming it.


## 5. Bundle Verification (`VerifiedQIDigitalBundle` / `verifyQIDigitalBundle`)

Given a trust source (`RoamingNetwork`, an evaluated `VerifiedChargingStation`, or `(TrustAnchor | TrustContext,
ChargingStationProof)`), QI-Digital JSON `documents` and XML calibration certificates of the PTB (`xmlDocuments`, 3.4),
together not empty, evaluation time `at`, an optional equipment target
(`evseId`, `chargingStationId`, `meterSource`: `"evse-meter"` | `"station-meter"` | `"charging-station"`, `meterId`),
and an optional policy (`requireTypeExamination`, `requireQualitySystemApproval`, `requireDeclarationOfConformity`,
`requireCalibrationCertificate`, `requireCompleteDeclarationCertificates` = `true`, `requireAccreditedCalibration` =
`true`, `requirePassingCalibration` = `true`, `requireNotDueForRecalibration` = `true`, `revocations`). Below, a `DCC`
is a calibration certificate of either form.

1. **Polymorphic parse & uniqueness:** The JSON documents first, in their order, then the XML ones, in theirs: every JSON
   document parses via its `@context`, every XML one as section 3.4 reads it; empty bundles and duplicate documents of
   the same `(kind, @id)` are refused (`@id` compared without case, SPECIFICATION.md 2; for a `ptbCalibrationCertificate`
   `Duplicate QI-Digital XML calibration certificate '<id>' in bundle!`). Each document is parsed, checked for
   duplicates, verified (2.) and, for a `DCC`, checked for `passes` and its due date (5.), before the next one.
2. **Individual & revocation checks:** Every document verifies against the trust source at `at`, a `DCC` requiring an
   accredited calibration as `requireAccreditedCalibration` says (3.3, 3.4), and its signing key
   (`signature.keyId`) MUST NOT be revoked at `signature.signedAt` or `at`; the signing keys of an XML certificate not
   at the end of its issue date (`23:59:59.999Z`) or at `at` (`The signing key '<keyId>' of the calibration laboratory
   '<labId>' has been revoked!`).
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
   - When `requirePassingCalibration` is `true`, every `DCC` MUST satisfy `passes == true` (`The XML calibration
     certificate '<id>' does not pass all stated conformity checks!` for the XML form).
   - When `requireNotDueForRecalibration` is `true`, every `DCC` MUST satisfy `!isDueAt(at)` (`The XML calibration
     certificate '<id>' is due for recalibration at <at>!` for the XML form).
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
     every `D-CoC.validUntil`, every `DCC.recalibrationDue` (when `requireNotDueForRecalibration` is `true`; the due date
     at `00:00:00.000Z` for the XML form), and every signing key's `notAfter`.
   - The entry of each document names its kind, `@id`, `digest`, issuer and signing key; that of an XML certificate the
     key of its first signature, as `algorithm` the `ds:SignatureMethod` of that signature, `keyIds` the keys of all its
     signatures, and its issue date at `00:00:00.000Z` as `signedAt`.
