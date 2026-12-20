# Example A17: the calibration certificate of the PTB, in its XML

The digital calibration certificate of [example A14](exampleA14.md) is the JSON of the roaming network, signed as POI
signs. What a calibration laboratory's software issues, however, is the DCC as the PTB defines it: XML, after the
schema of DCC 3.4.0-rc.4, signed by an XML signature, e.g. by [DCC.NET](https://github.com/Vanaheimr/DCC.NET). POI 3
reads that form as well, as it is, the text the laboratory signed
([PTBCalibrationCertificate](../WWCP_POI3/RoamingNetwork/QIDigital/PTBCalibrationCertificate/),
[QIDigital 3.4](../concepts/QIDigital.md#34-calibration-certificate-of-the-ptb-as-xml-ptbcalibrationcertificate)). It
needs no second PKI: the signature gives the public key of one of the laboratory's signing keys of `QA`, and the
certificate is checked against `QA` as the JSON form is.

`EM-LAB` hands out the calibration of the `SM-3` of `DE*GEF*E2*1` of example A14 in this form, signed with its ES256 key
for `calibrationCertificates`, which `OCC` added with the laboratory in revision 8. Anybody checks it, on its own and in
one bundle with the papers of example A14.

| | Signed by | |
|---|---|---|
| revisions 0 to 8 of epoch 2 | see [example A11](exampleA11.md) to [example A14](exampleA14.md) | |
| `DCC-2026-0815`, the XML of the PTB | `EM-LAB`, its ES256 key for `calibrationCertificates`, one enveloped XML signature | the energy meter `DE*GEF*M2*1` of `DE*GEF*E2*1`, an `SM-3` |

The code is [exampleA17.cs](csharp/exampleA17.cs), called by [Program.cs](csharp/Program.cs) with what example A11 left:

```csharp
ExampleA17.Run(a11);

ExampleA17.Validate();
```

`EM-LAB` signs with the key of example A14 it keeps in `EM-LAB/signing-xml-privateKey.pem`, by
[RFC6979ECDsa.cs](csharp/RFC6979ECDsa.cs): an `ECDsa` of .NET signing deterministically, as RFC 6979 says, as POI signs
its own documents, so that the same document signed again gives the same text. The certificate is published as
`published/EM-LAB-DCC-2026-0815.xml`. The output is what one run printed.


## 1. EM-LAB issues the calibration in the XML of the PTB

The laboratory software of `EM-LAB` has the calibration of example A14: the same meter, the same dates and the same
results. Its XML names what POI needs by reference types of the namespace `wwcp`, declared in its
`dcc:refTypeDefinitions`; everything else is the DCC of the PTB as any laboratory writes it:

- the laboratory: one `dcc:identification` of `dcc:coreData` of the type `wwcp_calibrationLaboratoryId`, its value the
  `@id` of `EM-LAB` in `QA`; its `dcc:calibrationLaboratoryCode` the number of its accreditation;
- the item: exactly one `dcc:item`, named by the types `wwcp_energyMeterId`, `wwcp_manufacturerId`, `wwcp_modelId`,
  `wwcp_serialNumber`, `wwcp_hardwareRevision` and `wwcp_firmwareVersion`, the meter as `QA` names it at runtime;
  `dcc:manufacturer`, `dcc:model` and the name of the item are for people;
- when it was signed: its `dcc:issueDate`, as an XML signature has no time of signing;
- when the meter is due again: a `dcc:statement` of the type `wwcp_recalibrationDue` with its `dcc:date`;
- its results: the errors of the active energy in `\percent` with their expanded uncertainties and, in the
  `dcc:measurementMetaData` of each, its conformity.

```xml
<dcc:identification refType="wwcp_calibrationLaboratoryId">
    <dcc:issuer>calibrationLaboratory</dcc:issuer>
    <dcc:value>EM-LAB</dcc:value>
</dcc:identification>
…
<dcc:identification refType="wwcp_energyMeterId"><dcc:issuer>owner</dcc:issuer><dcc:value>DE*GEF*M2*1</dcc:value></dcc:identification>
<dcc:identification refType="wwcp_manufacturerId"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>SAALE</dcc:value></dcc:identification>
<dcc:identification refType="wwcp_modelId"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>SM-3</dcc:value></dcc:identification>
<dcc:identification refType="wwcp_serialNumber"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>ACM-2026-002-1</dcc:value></dcc:identification>
…
<dcc:statement refType="wwcp_recalibrationDue">
    <dcc:declaration><dcc:content lang="en">The meter is to be calibrated again by this date.</dcc:content></dcc:declaration>
    <dcc:date>2034-12-20</dcc:date>
</dcc:statement>
```

DCC.NET signs it with one XML signature, enveloped, exclusive canonicalization, ECDSA with SHA-256, its key information
the DER of the public key, `dsig11:DEREncodedKeyValue`:

```csharp
var key = (ECPrivateKeyParameters) Helpers.ReadKey("EM-LAB/signing-xml-privateKey.pem");

using var signingKey = new RFC6979ECDsa(key);

var xml = DCCXmlSignature.SignToXmlString(document, signingKey);
```

```xml
<Signature xmlns="http://www.w3.org/2000/09/xmldsig#">
  <SignedInfo>
    <CanonicalizationMethod Algorithm="http://www.w3.org/2001/10/xml-exc-c14n#" />
    <SignatureMethod Algorithm="http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256" />
    <Reference URI="">
      <Transforms>
        <Transform Algorithm="http://www.w3.org/2000/09/xmldsig#enveloped-signature" />
        <Transform Algorithm="http://www.w3.org/2001/10/xml-exc-c14n#" />
      </Transforms>
      <DigestMethod Algorithm="http://www.w3.org/2001/04/xmlenc#sha256" />
      <DigestValue>…</DigestValue>
    </Reference>
  </SignedInfo>
  <SignatureValue>…</SignatureValue>
  <KeyInfo><dsig11:DEREncodedKeyValue xmlns:dsig11="http://www.w3.org/2009/xmldsig11#">MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE…</dsig11:DEREncodedKeyValue></KeyInfo>
</Signature>
```

(DCC.NET writes it on one line; it is shown here broken up.) It is handed out as it was signed: its UTF-8, without a
byte order mark. Before, `EM-LAB` reads it back and checks it against `QA`.

```
EM-LAB: DCC-2026-0815, issued 2026-12-20, the energy meter 'DE*GEF*M2*1', 13679 characters, signed with http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256
Signed again: the same text
```


## 2. The XML calibration certificate, checked

`Validate()` checks `QA` as published against the trust anchor of epoch 2, as example A14 does, and reads the
certificate from its bytes, as they are: a byte order mark would be refused, not taken out. Reading it, without `QA`:
its root and schema version, valid against the schemas of DCC 3.4.0-rc.4, its laboratory, its item, its issue date, its
recalibration due date and its signatures, each covering the whole document. Then, against `QA`:

- the public key of each signature is a signing key of its laboratory, of a method that fits the signature method of
  that signature, valid on the whole day of issue in UTC and now, that may sign `calibrationCertificates`; the
  signature is checked with that key alone;
- the laboratory holds an accreditation for the type of its item, an energy meter, on the day of issue, and its code is
  the number of that accreditation;
- the item is the meter of `QA` as it is at runtime, as for the JSON form.

Its `digest` is the SHA-256 of its UTF-8, the bytes it is handed out as. In a bundle, `VerifiedQIDigitalBundle.TryVerify`
takes it with `XMLDocuments`, after the JSON documents: it is a `ptbCalibrationCertificate`, its key the one of its first
signature, signed at 00:00 of its issue date, and it counts as a calibration certificate of the meter, as the JSON form
does: with the certificates of conformity and the declaration of example A14, the bundle is a full metrological chain.

```csharp
if (!PTBCalibrationCertificate.TryParse(xml, out var certificate, out error))
    Helpers.Fail(error);

certificate.TryVerify(qa, out var keys, out error, now);

VerifiedQIDigitalBundle.TryVerify(qa, documents, out var bundle, out error, now, XMLDocuments: [ xml ]);
```

```
QA, revision 8 of epoch 2: checked against the trust anchor of epoch 2
DCC-2026-0815, by EM-LAB, D-K-12345-01-00: valid
  the energy meter 'DE*GEF*M2*1', the SM-3 of SAALE of serial number ACM-2026-002-1, hardware 1.4, firmware 1.0.7: as QA names it
  issued 2026-12-20, standing for its time of signing; recalibration due 2034-12-20; passes: True
  signature 1: http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256, the key '21be53cc8d0636772e5e2eff79448d5b941b0851923546e0bad5cdb8995807af' of EM-LAB, valid on the whole issue date
  digest: 79523709619b0543316db3eb876be5f0f683b56cee2bf542bc74b6e0ddb6ca53
The bundle: full-metrological-chain, for the energy meter 'DE*GEF*M2*1', valid until 2027-12-20
  certificateOfConformity    DE-26-M-PTB-0108   by PTB     signed 2026-12-20 by 1 key(s)
  certificateOfConformity    DE-26-QS-PTB-0042  by PTB     signed 2026-12-20 by 1 key(s)
  declarationOfConformity    DoC-SM-3-2026-01   by SAALE   signed 2026-12-20 by 1 key(s)
  calibrationCertificate     DCC-2026-0815      by EM-LAB  signed 2026-12-20 by 1 key(s)
  ptbCalibrationCertificate  DCC-2026-0815      by EM-LAB  signed 2026-12-20 by 1 key(s)
```


## 3. What is refused

a) The certificate with another error at Imax, changed after it was signed: its signature is not the one of its
content. b) The same document signed by a key which is none of `EM-LAB`: the public key its signature gives is no
signing key of the laboratory, whatever it signed. c) The bundle once the meter is due for recalibration, at 00:00 of
the date its statement gives.

```
Another error at Imax: The signature 1 of the XML calibration certificate 'DCC-2026-0815' is invalid!
Signed by another key: The public key of the signature 1 of the XML calibration certificate 'DCC-2026-0815' is no signing key of the calibration laboratory 'EM-LAB'!
At 2034-12-20T00:00:00.000Z: The XML calibration certificate 'DCC-2026-0815' is due for recalibration at 2034-12-20T00:00:00.000Z!
```


## Limits

- The XML is read as `DCC` 3.4.0-rc.4 alone, with its schemas; another version of the schema is refused until POI names
  it. Its `dcc:subItems`, a `dcc:period` and the names of the item are not looked at.
- XML signatures have no time of signing, and POI takes no XAdES: the issue date stands for it, and the key must be
  valid on all of that day.
- One or two signatures, each covering the whole document, of ECDSA, ML-DSA, the composite ML-DSA-44 with Ed25519
  among them, or RSA PKCS #1 v1.5 of at least 2048 bits, its key also as DCC.NET writes it, a `ds:RSAKeyValue`; EdDSA
  and RSA-PSS are refused for now, though DCC.NET signs with them. Two signatures need two keys of the laboratory.
- The calibration certificate does not replace the one the law asks for; the names, numbers, persons and results of
  `EM-LAB` are examples.
- The hub, its web interface and its command line do not take the XML form yet.
