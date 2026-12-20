# CalibrationLaboratory

A calibration laboratory calibrates single charging stations and energy meters and signs their digital calibration
certificates (DCC), e.g. a laboratory accredited after ISO/IEC 17025 by a national accreditation body such as DAkkS.
In POI 3 it is a **party** of its own, beside the [ConformityAssessmentBody](ConformityAssessmentBody.md)s, which
assess models: the roaming network operator (RNO) adds and removes it, and it changes its own properties with its own
keys. Its certificates are no content of the history: a laboratory signs them outside it, in the JSON-LD form
(`DigitalCalibrationCertificate`) and, as its software issues them anyway, in the XML form of the PTB
(`PTBCalibrationCertificate`, DCC 3.4.0-rc.4), and a verifier checks them against the laboratory as the roaming network
or a charging station proof gives it ([concepts/QIDigital.md](../concepts/QIDigital.md), 3.3 and 3.4).

Its **accreditations** say what it is accredited for: by which accreditation body, under which number, after which
standard, for which types of items, from when until when. They are the **RNO's**, which vets the laboratory, also once
the laboratory has keys: no laboratory declares itself accredited (SPECIFICATION.md 4.1). A pair of accreditation body
and number names one accreditation in the roaming network. A laboratory without accreditations is a laboratory; its
certificates count only where a verifier does not require an accredited calibration (SPECIFICATION.md 14.10).

The identification is a `CalibrationLaboratory_Id`, any nonempty text, trimmed, compared without case as
`StringComparison.OrdinalIgnoreCase` compares (SPECIFICATION.md 2), e.g. `EM-LAB`: `em-lab` is the same laboratory,
as `ÄM-LAB` is `äM-LAB`, but `LAB-ı` is no `LAB-I`: no character outside ASCII becomes an ASCII one. It is unique
within the roaming network.

| | |
|---|---|
| Class | `CalibrationLaboratory` — [source](../WWCP_POI3/RoamingNetwork/CalibrationLaboratory/CalibrationLaboratory.cs) |
| Identification | `CalibrationLaboratory_Id`, e.g. `EM-LAB` |
| Context | `https://open.charging.cloud/contexts/wwcp/roamingNetwork/calibrationLaboratory/v1` |
| Admin status | `CalibrationLaboratoryAdminStatusType`, initially `operational` |
| Status | `CalibrationLaboratoryStatusType`, initially `available` |
| Embedded in | [RoamingNetwork](RoamingNetwork.md) as `calibrationLaboratories` |
| Owner | itself (signing key), its accreditations the RNO; its signing keys: a signing or an identity key; its identity keys: an identity key; or, for recovery, an identity key of the RNO; added and removed by the RNO |
| Embeds | no child arrays: a leaf of the effective tree |
| HTTP | `GET ~/RNs/{RN_Id}/CLs/{CL_Id}`, listed by `GET ~/RNs/{RN_Id}/CLs`; station proofs include requested laboratories via `?calibrationLaboratoryIds=` ([concepts/QIDigital.md](../concepts/QIDigital.md), 4) |


## Common properties

See [README.md](README.md#common-properties). No `eTags`.

| JSON key | Change set | Notes |
|---|---|---|
| `@id` | — | |
| `name` | update/remove | I18N text; omitted when empty |
| `description` | update/remove | I18N text; omitted when empty |
| `dataSource` | update/remove | |
| `created` | — | set to the stamp of the change set when added, unless given |
| `lastChange` | — | set to the stamp of the change set by every change of it |
| `customData` | update/remove | a JSON object; omitted when empty |


## Properties

| JSON key | C# property | Type | Change set | Description |
|---|---|---|---|---|
| `dataLicenses` | `DataLicenses` | `ImmutableArray<DataLicense>` | update/remove | The licenses of its data, as of an [energy meter manufacturer](EnergyMeterManufacturer.md). |
| `address` | `Address` | `Address?` | update/remove | Its address, see [EnergyMeterManufacturer](EnergyMeterManufacturer.md#address). |
| `logos` | `Logo` | `URL?` | update/remove | Its logo: an array of at most one `{"uri": …}`. |
| `geoLocation` | `GeoLocation` | `GeoCoordinate?` | update/remove | The geographical location of the laboratory. |
| `telephone` | `Telephone` | `PhoneNumber?` | update/remove | The telephone number of its office. |
| `eMailAddress` | `EMailAddress` | `EMailAddress?` | update/remove | The e-mail address of its office. |
| `homepage` | `Homepage` | `URL?` | update/remove | Its homepage. |
| `hotline` | `HotlinePhoneNumber` | `PhoneNumber?` | update/remove | The telephone number of its hotline. |
| `termsAndConditions` | `TermsAndConditionsURL` | `URL?` | update/remove | The URL of its terms and conditions. |
| `accreditations` | `Accreditations` | [Accreditation](#accreditations)[] | update/remove, by the RNO | Its accreditations, in the ordinal order of their `accreditationBody`, then their `number`; omitted when none. |
| `signingKeys` | `SigningKeys` | `ImmutableArray<POIPublicKey>` | update | Its signing keys, see [Keys](#keys). |
| `identityKeys` | `IdentityKeys` | `ImmutableArray<POIPublicKey>` | update | Its identity keys, see [Keys](#keys). |

All are optional and omitted when absent.


## accreditations

`Accreditation` ([source](../WWCP_POI3/RoamingNetwork/CalibrationLaboratory/Accreditation.cs)), no entity of its own:
the RNO changes the whole array. Read strictly: an unknown property is an error.

| JSON key | Type | Description |
|---|---|---|
| `accreditationBody` | string | Mandatory: the national accreditation body, e.g. `DAkkS`, `UKAS` or `COFRAC`; a trimmed text, as given. |
| `number` | string | Mandatory: its accreditation number, e.g. `D-K-15071-01-00`, as a `dcc:calibrationLaboratoryCode` names it; a trimmed text, as given. |
| `standard` | string | Mandatory: one of the predefined values, so far only `ISO/IEC 17025:2017`. |
| `itemTypes` | string[] | Mandatory, at least one: `ChargingStation` and/or `EnergyMeter`, each once, in their ordinal order; the part of its scope a verifier checks. |
| `scope` | I18N text | Optional: its scope in words, for people. |
| `scopeURL` | URL | Optional: the annex of the accreditation, for people. |
| `validFrom` | timestamp | Mandatory: since when it holds, written `yyyy-MM-ddTHH:mm:ss.fffZ`. |
| `validUntil` | timestamp | Mandatory: until when it holds, after `validFrom`, written alike. |

- A pair of `accreditationBody` and `number`, both compared without case, is held once: in one laboratory, and in the whole
  roaming network.
- A `DigitalCalibrationCertificate` counts as accredited where its laboratory has an accreditation for the type of its
  item valid when it was signed; a `PTBCalibrationCertificate` where it is valid on the whole UTC day of its issue date.
  A `calibrationLaboratoryCode` a certificate names MUST be the `number` of such an accreditation, whatever the policy.
  An accreditation that ended since does not withdraw a certificate signed while it held.


## Keys

Signing and identity keys as of every party (see [ChargingStationOperator](ChargingStationOperator.md#signing-and-identity-keys)).
Every new identity key signs the change set as the proof that the laboratory holds it, and it keeps at least one of
each. A signing key of a laboratory names at most the usages `party` and `calibrationCertificates`: it signs its own
properties only when it names `party`, its calibration certificates only when it names `calibrationCertificates`, and
both when it names none (SPECIFICATION.md 4.1). No key of another party may name `calibrationCertificates`.

The XML form embeds the public key of a signature as the DER of its `SubjectPublicKeyInfo` (`dsig11:DEREncodedKeyValue`),
or an RSA key as its modulus and exponent (`ds:RSAKeyValue`); it is one of the laboratory's signing keys, byte for byte,
of `P-256`, `P-384`, `P-521`, `ML-DSA-44`, `ML-DSA-65`, `ML-DSA-87`, `ML-DSA-44-Ed25519` or RSA of at least 2048 bits
(`RS256`, `RS384`, `RS512`), valid on the whole issue date ([concepts/QIDigital.md](../concepts/QIDigital.md), 3.4).


## Change sets

- `RoamingNetworkChange.Add(laboratory)` — signed by the RNO, with its signing and identity keys, which it can not
  be added without, and its accreditations; each new identity key signs as well. `created` and `lastChange` become
  the change set's stamp unless `created` is given.
- `RoamingNetworkChange.Remove(laboratoryId)` — signed by the RNO. No content names a laboratory, so removing one is
  never refused for being named.
- `UpdateProperty(laboratory, …)` / `RemoveProperty(laboratory, …)` of `name`, `description`, `dataSource`,
  `dataLicenses`, `address`, `logos`, `geoLocation`, `telephone`, `eMailAddress`, `homepage`, `hotline`,
  `termsAndConditions`, `customData` — signed by the laboratory; of `accreditations` — signed by the RNO, with a
  signing key that may sign `party`, also for a laboratory with keys; `signingKeys` and `identityKeys` as of every
  party.
- Two laboratories can not hold the same accreditation.
- Admin status, status and internal data go along to the changed version.


## Effective tree

A calibration laboratory is a leaf of the effective tree (SPECIFICATION.md, section 8): its digest is the leaf hash of
its canonical embedded JSON. The proof of a charging station gives the laboratories requested by
`calibrationLaboratoryIds` completely, as leaves of a partial `calibrationLaboratories`, and no others.


## Runtime status

See [README.md](README.md#runtime-status). Runtime status entity type: `CalibrationLaboratory`.

- **Admin status** `CalibrationLaboratoryAdminStatusType`: `unknown`, `unspecified`, `planned`, `inDeployment`,
  `operational`, `internalUse`, `outOfService`. Initially `operational` since `created`.
- **Status** `CalibrationLaboratoryStatusType`: `unknown`, `unspecified`, `offline`, `inDeployment`, `available`,
  `error`. Initially `available` since `created`.


## Example

As embedded in its roaming network; on its own it names its context first.

```json
{
  "@id": "EM-LAB",
  "name": { "en": "EM test laboratory" },
  "homepage": "https://em-lab.example",
  "accreditations": [
    {
      "accreditationBody": "DAkkS",
      "number": "D-K-15071-01-00",
      "standard": "ISO/IEC 17025:2017",
      "itemTypes": [ "ChargingStation", "EnergyMeter" ],
      "scope": { "en": "Electrical energy meters, charging stations" },
      "validFrom": "2026-01-01T00:00:00.000Z",
      "validUntil": "2031-01-01T00:00:00.000Z"
    }
  ],
  "signingKeys":  [ { "@id": "…", "key": "…", "usages": [ "calibrationCertificates", "party" ] } ],
  "identityKeys": [ { "@id": "…", "key": "…" } ],
  "created": "2026-01-01T00:00:00.000Z",
  "lastChange": "2026-01-01T00:00:00.000Z"
}
```

The numbers and identifications are examples, not those of real laboratories and accreditations.
