/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of WWCP POI <https://github.com/OpenChargingCloud/WWCP_POI>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

using Newtonsoft.Json.Linq;

using NUnit.Framework;

using Org.BouncyCastle.Crypto.Parameters;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.DCC;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI.tests
{

    /// <summary>
    /// The XML calibration certificates of the PTB (DCC 3.4.0-rc.4) of single charging stations and energy meters, signed
    /// by DCC.NET with the signing keys their calibration laboratories hold in the roaming network
    /// (concepts/QIDigital.md 3.4), and the accreditations of the laboratories.
    /// </summary>
    public partial class QIDigitalTests
    {

        #region PTBXml(...)

        /// <summary>
        /// An unsigned XML calibration certificate of the PTB of the energy meter of the tests, or of what is given.
        /// </summary>
        private static String PTBXml(String                         Id                   = "PTB-DCC-2026-0815",
                                     String?                        LaboratoryId         = "EM-LAB",
                                     IEnumerable<(String, String)>? Item                 = null,
                                     String?                        IssueDate            = "2026-10-21",
                                     String                         EndPerformanceDate   = "2026-10-20",
                                     String?                        RecalibrationDue     = "2034-12-31",
                                     String                         Conformity           = "pass",
                                     String?                        LaboratoryCode       = "D-K-15071-01-00",
                                     String                         SchemaVersion        = "3.4.0-rc.4")
        {

            XNamespace dcc = "https://ptb.de/dcc";

            var item = Item ?? [ ("wwcp_energyMeterId",    "meter-1"),
                                 ("wwcp_manufacturerId",   "METERS"),
                                 ("wwcp_modelId",          "M-500"),
                                 ("wwcp_serialNumber",     "M500-000815"),
                                 ("wwcp_hardwareRevision", "3.0"),
                                 ("wwcp_firmwareVersion",  "1.7") ];

            static XElement Text(XNamespace dcc, String Name, String Content)
                => new (dcc + Name, new XElement(dcc + "content", Content));

            var coreData = new XElement(dcc + "coreData",
                               new XElement(dcc + "countryCodeISO3166_1",      "DE"),
                               new XElement(dcc + "usedLangCodeISO639_1",      "en"),
                               new XElement(dcc + "mandatoryLangCodeISO639_1", "en"),
                               new XElement(dcc + "uniqueIdentifier",          Id),
                               LaboratoryId is null
                                   ? null
                                   : new XElement(dcc + "identifications",
                                         new XElement(dcc + "identification",
                                             new XAttribute("refType", "wwcp_calibrationLaboratoryId"),
                                             new XElement(dcc + "issuer", "calibrationLaboratory"),
                                             new XElement(dcc + "value",  LaboratoryId))),
                               new XElement(dcc + "beginPerformanceDate",      "2026-10-20"),
                               new XElement(dcc + "endPerformanceDate",        EndPerformanceDate),
                               new XElement(dcc + "performanceLocation",       "customer"),
                               IssueDate is null ? null : new XElement(dcc + "issueDate", IssueDate));

            var statements = new XElement(dcc + "statements",
                                 new XElement(dcc + "statement",
                                     new XAttribute("refType", "basic_conformity"),
                                     Text(dcc, "name", "The meter conforms to its accuracy class B."),
                                     new XElement(dcc + "norm", "EN 50470-3:2022"),
                                     new XElement(dcc + "conformity", Conformity)));

            if (RecalibrationDue is not null)
                statements.Add(new XElement(dcc + "statement",
                                   new XAttribute("refType", "wwcp_recalibrationDue"),
                                   Text(dcc, "name", "Recalibration due"),
                                   new XElement(dcc + "date", RecalibrationDue)));

            var document = new XDocument(
                               new XElement(dcc + "digitalCalibrationCertificate",
                                   new XAttribute(XNamespace.Xmlns + "dcc", dcc.NamespaceName),
                                   new XAttribute("schemaVersion", SchemaVersion),
                                   new XElement(dcc + "administrativeData",
                                       new XElement(dcc + "dccSoftware",
                                           new XElement(dcc + "software",
                                               Text(dcc, "name", "WWCP POI tests"),
                                               new XElement(dcc + "release", "1.0.0"))),
                                       coreData,
                                       new XElement(dcc + "items",
                                           new XElement(dcc + "item",
                                               Text(dcc, "name", "Energy meter"),
                                               new XElement(dcc + "identifications",
                                                   item.Select(identification => new XElement(dcc + "identification",
                                                                                     new XAttribute("refType", identification.Item1),
                                                                                     new XElement(dcc + "issuer", "manufacturer"),
                                                                                     new XElement(dcc + "value",  identification.Item2)))))),
                                       new XElement(dcc + "calibrationLaboratory",
                                           LaboratoryCode is null ? null : new XElement(dcc + "calibrationLaboratoryCode", LaboratoryCode),
                                           new XElement(dcc + "contact",
                                               Text(dcc, "name", "EM test laboratory"),
                                               new XElement(dcc + "location", new XElement(dcc + "city", "Jena")))),
                                       new XElement(dcc + "respPersons",
                                           new XElement(dcc + "respPerson",
                                               new XElement(dcc + "person", Text(dcc, "name", "Dr. Erika Mustermann")))),
                                       new XElement(dcc + "customer",
                                           Text(dcc, "name", "GraphDefined Charging"),
                                           new XElement(dcc + "location", new XElement(dcc + "city", "Jena"))),
                                       statements),
                                   new XElement(dcc + "measurementResults",
                                       new XElement(dcc + "measurementResult",
                                           Text(dcc, "name", "Measurement error of the active energy"),
                                           new XElement(dcc + "results",
                                               new XElement(dcc + "result",
                                                   Text(dcc, "name", "Imax"),
                                                   new XElement(dcc + "data",
                                                       new XElement(dcc + "text", new XElement(dcc + "content", "-0.12 %")))))))));

            return document.ToString(SaveOptions.DisableFormatting);

        }

        #endregion

        #region ECDsaOf(Party) / SignedPTB(Xml, Credentials)

        /// <summary>
        /// The signing key of the given party of the tests as a .NET key.
        /// </summary>
        private static ECDsa ECDsaOf(POIPartyId Party)
        {

            var (privateKey, publicKey) = TestParties.Key(Party);

            return ECDsa.Create(new ECParameters {
                       Curve  = ECCurve.NamedCurves.nistP256,
                       D      = Org.BouncyCastle.Utilities.BigIntegers.AsUnsignedByteArray(32, privateKey.D),
                       Q      = new ECPoint { X = publicKey.Key.X, Y = publicKey.Key.Y }
                   });

        }

        /// <summary>
        /// The given XML calibration certificate, signed by DCC.NET with the signing key of the laboratory of the tests,
        /// or of the given party.
        /// </summary>
        private static String SignedPTB(String       Xml,
                                        POIPartyId?  Party   = null)
        {
            using var key = ECDsaOf(Party ?? TestParties.Party(LAB));
            return DCCXmlSignature.SignToXmlString(XDocument.Parse(Xml), key);
        }

        #endregion

        #region WithLaboratoryKeys(Network, Keys)

        /// <summary>
        /// The given network whose calibration laboratory holds the given signing keys.
        /// </summary>
        private static RoamingNetwork WithLaboratoryKeys(RoamingNetwork             Network,
                                                         params POIPublicKey[]      Keys)
        {

            var json = Network.ToJSON();

            json[RoamingNetwork.PropertyKeys.CalibrationLaboratories]![0]![POIPartyKeys.SigningKeysProperty] = new JArray(Keys.OrderBy(key => key.Id, StringComparer.Ordinal).
                                                                                                                              Select (key => key.ToJSON(Embedded: true)));

            Assert.That(RoamingNetwork.TryParse(json, out var network, out var error), Is.True, error);

            return network!;

        }

        #endregion


        #region A_PTB_DCC_signed_by_its_calibration_laboratory_matches_its_meter()

        [Test]
        public void A_PTB_DCC_signed_by_its_calibration_laboratory_matches_its_meter()
        {

            var network  = NewNetwork();
            var xml      = SignedPTB(PTBXml());

            Assert.That(PTBCalibrationCertificate.TryParse(xml, out var certificate, out var parseError), Is.True, parseError);

            var (_, labKey) = TestParties.Key(TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(certificate!.TryVerify(network, out var signingKeys, out var error, T0),  Is.True, error);
                Assert.That(signingKeys.Select(key => key.Id),                                       Is.EqualTo(new[] { labKey.Id }));
                Assert.That(certificate.Id,                                                          Is.EqualTo("PTB-DCC-2026-0815"));
                Assert.That(certificate.CalibrationLaboratoryId,                                     Is.EqualTo(CalibrationLaboratory_Id.Parse("em-lab")));
                Assert.That(certificate.CalibrationLaboratoryCode,                                   Is.EqualTo("D-K-15071-01-00"));
                Assert.That(certificate.Item.Id,                                                     Is.EqualTo("meter-1"));
                Assert.That(certificate.Item.SerialNumber,                                           Is.EqualTo(SerialNumber.Parse("M500-000815")));
                Assert.That(certificate.IssueDate,                                                   Is.EqualTo(new DateOnly(2026, 10, 21)));
                Assert.That(certificate.SignedAt,                                                    Is.EqualTo(DateTimeOffset.Parse("2026-10-21T00:00:00Z")));
                Assert.That(certificate.RecalibrationDue,                                            Is.EqualTo(new DateOnly(2034, 12, 31)));
                Assert.That(certificate.Passes,                                                      Is.True);
                Assert.That(certificate.IsDueAt(T0),                                                 Is.False);
                Assert.That(certificate.IsDueAt(DateTimeOffset.Parse("2034-12-31T00:00:00Z")),       Is.True);
                Assert.That(certificate.Signatures.Single().SignatureMethod,                         Is.EqualTo("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256"));
                Assert.That(certificate.Signatures.Single().PublicKey,                               Is.EqualTo(PTBCalibrationCertificate.SubjectPublicKeyInfoOf(labKey)));
                Assert.That(certificate.Digest,                                                      Is.EqualTo(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(xml)))));
            }

        }

        #endregion

        #region A_PTB_DCC_verifies_in_a_bundle_and_against_a_station_proof()

        [Test]
        public void A_PTB_DCC_verifies_in_a_bundle_and_against_a_station_proof()
        {

            var network  = NewNetwork(MeterOfTemplate: true).WithKeyStatement();
            var anchor   = network.TrustAnchor();
            var history  = RoamingNetworkHistory.Start(network);
            history.AttestationSigners = [ network.OperatorSigner() ];
            Assert.That(history.TryAttest(out _, out var attestError, T0), Is.True, attestError);

            var xml      = SignedPTB(PTBXml());
            var labIds   = VerifiedQIDigitalBundle.RequiredCalibrationLaboratoryIds([], [ xml ]);

            Assert.That(labIds.Select(id => id.ToString()), Is.EqualTo(new[] { "EM-LAB" }));

            // Without calibrationLaboratoryIds the proof does not give the laboratory.
            Assert.That(history.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var plainProof, out var plainError, At: T0), Is.True, plainError);
            Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, plainProof!, [], out _, out var missingLabError, T0, EVSEId: "DE*GEF*E1*1", XMLDocuments: [ xml ]), Is.False);
            Assert.That(missingLabError, Is.EqualTo("The calibration laboratory 'EM-LAB' of the XML calibration certificate 'PTB-DCC-2026-0815' is not one of the roaming network 'rn1'!"));

            Assert.That(history.TryGetChargingStationProof(EVSE_Id.Parse("DE*GEF*E1*1"), out var proof, out var proofError, At: T0, CalibrationLaboratoryIds: labIds), Is.True, proofError);

            var (_, labKey) = TestParties.Key(TestParties.Party(LAB));

            using (Assert.EnterMultipleScope())
            {

                Assert.That(VerifiedQIDigitalBundle.TryVerify(anchor, proof!, [], out var proofBundle, out var proofBundleError, T0, EVSEId: "DE*GEF*E1*1", XMLDocuments: [ xml ]), Is.True, proofBundleError);
                Assert.That(proofBundle!.ComplianceLevel,                          Is.EqualTo(QIDigitalComplianceLevel.Calibrated));
                Assert.That(proofBundle.PTBCalibrationCertificates,                Has.Length.EqualTo(1));
                Assert.That(proofBundle.TargetItem?.Id,                            Is.EqualTo("meter-1"));

                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out var netBundle, out var netBundleError, T0, XMLDocuments: [ xml ]), Is.True, netBundleError);

                var entry = netBundle!.Documents.Single();
                Assert.That(entry.Kind.ToText(),                                   Is.EqualTo("ptbCalibrationCertificate"));
                Assert.That(entry.Id,                                              Is.EqualTo("PTB-DCC-2026-0815"));
                Assert.That(entry.IssuerId,                                        Is.EqualTo("EM-LAB"));
                Assert.That(entry.KeyId,                                           Is.EqualTo(labKey.Id));
                Assert.That(entry.KeyIds,                                          Is.EqualTo(new[] { labKey.Id }));
                Assert.That(entry.Algorithm,                                       Is.EqualTo("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256"));
                Assert.That(entry.SignedAt,                                        Is.EqualTo(DateTimeOffset.Parse("2026-10-21T00:00:00Z")));
                Assert.That(entry.ValidUntil,                                      Is.EqualTo(DateTimeOffset.Parse("2034-12-31T00:00:00Z")));
                Assert.That(netBundle.ValidUntil,                                  Is.EqualTo(DateTimeOffset.Parse("2034-12-31T00:00:00Z")));

                // The same certificate twice, its identification compared without case.
                var twice = SignedPTB(PTBXml(Id: "ptb-dcc-2026-0815"));
                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var duplicateError, T0, XMLDocuments: [ xml, twice ]), Is.False);
                Assert.That(duplicateError,                                        Is.EqualTo("Duplicate QI-Digital XML calibration certificate 'ptb-dcc-2026-0815' in bundle!"));

                // Revoked keys: at the end of the issue date, or at the time of verification.
                var revokedAtIssue = new QIDigitalBundlePolicy(IsRevoked: (keyId, at) => keyId == labKey.Id && at >= DateTimeOffset.Parse("2026-10-21T23:59:59.999Z"));
                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var revokedError, T0, Policy: revokedAtIssue, XMLDocuments: [ xml ]), Is.False);
                Assert.That(revokedError,                                          Is.EqualTo($"The signing key '{labKey.Id}' of the calibration laboratory 'EM-LAB' has been revoked!"));

                var revokedAfter   = new QIDigitalBundlePolicy(IsRevoked: (keyId, at) => keyId == labKey.Id && at >= DateTimeOffset.Parse("2026-10-22T00:00:00.000Z") && at < T0);
                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var notRevokedError, T0, Policy: revokedAfter, XMLDocuments: [ xml ]), Is.True, notRevokedError);

                // Failing, due and empty bundles.
                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var failError, T0, XMLDocuments: [ SignedPTB(PTBXml(Conformity: "conditionalPass")) ]), Is.False);
                Assert.That(failError,                                             Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' does not pass all stated conformity checks!"));

                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var dueError, T0, XMLDocuments: [ SignedPTB(PTBXml(RecalibrationDue: "2026-10-26")) ]), Is.False);
                Assert.That(dueError,                                              Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' is due for recalibration at 2026-10-26T09:00:00.000Z!"));

                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out _, out var emptyError, T0), Is.False);
                Assert.That(emptyError,                                            Is.EqualTo("A QI-Digital bundle requires at least one document!"));

            }

        }

        #endregion

        #region A_PTB_DCC_is_read_as_section_3_4_says()

        [Test]
        public void A_PTB_DCC_is_read_as_section_3_4_says()
        {

            var signed = SignedPTB(PTBXml());

            String? Refusal(String Xml)
                => PTBCalibrationCertificate.TryParse(Xml, out _, out var error) ? null : error;

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Refusal("﻿" + signed),                                                                  Is.EqualTo("The XML calibration certificate must not begin with a byte order mark!"));
                Assert.That(Refusal("<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?>" + signed[signed.IndexOf("<dcc:", StringComparison.Ordinal)..]),
                                                                                                                         Is.EqualTo("The XML calibration certificate must be encoded in UTF-8!"));
                Assert.That(Refusal(signed[..^10]),                                                                      Does.StartWith("The XML calibration certificate is no well-formed XML!"));
                Assert.That(Refusal("<!DOCTYPE x [ <!ENTITY e \"e\"> ]>" + signed[signed.IndexOf("<dcc:", StringComparison.Ordinal)..]),
                                                                                                                         Does.StartWith("The XML calibration certificate is no well-formed XML!"));
                Assert.That(Refusal("<x/>"),                                                                             Is.EqualTo("The XML calibration certificate is no digital calibration certificate of the PTB!"));
                Assert.That(Refusal(PTBXml(SchemaVersion: "3.3.0")),                                                     Is.EqualTo("The XML calibration certificate must have the schema version '3.4.0-rc.4'!"));
                Assert.That(Refusal(PTBXml().Replace("<dcc:performanceLocation>customer", "<dcc:performanceLocation>nowhere")),
                                                                                                                         Does.StartWith("The XML calibration certificate is not valid against the DCC 3.4.0-rc.4 schema!"));
                Assert.That(Refusal(PTBXml(Id: " PTB-1")),                                                               Does.StartWith("The XML calibration certificate is not valid against the DCC 3.4.0-rc.4 schema!"));
                Assert.That(Refusal(PTBXml(LaboratoryId: null)),                                                         Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' must name its calibration laboratory exactly once by the reference type 'wwcp_calibrationLaboratoryId'!"));
                Assert.That(Refusal(PTBXml(Item: [ ("wwcp_manufacturerId", "METERS") ])),                                Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' must name its item by exactly one of 'wwcp_energyMeterId' and 'wwcp_chargingStationId'!"));
                Assert.That(Refusal(PTBXml(Item: [ ("wwcp_energyMeterId", "meter-1"), ("wwcp_serialNumber", "A"), ("wwcp_serialNumber", "B") ])),
                                                                                                                         Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' names the reference type 'wwcp_serialNumber' more than once!"));
                Assert.That(Refusal(PTBXml(IssueDate: null)),                                                            Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' must give its issue date!"));
                Assert.That(Refusal(PTBXml(IssueDate: "2026-10-21Z")),                                                   Is.EqualTo("The issue date of the XML calibration certificate 'PTB-DCC-2026-0815' must be written as yyyy-MM-dd!"));
                Assert.That(Refusal(PTBXml(IssueDate: "2026-10-19")),                                                    Is.EqualTo("The issue date of the XML calibration certificate 'PTB-DCC-2026-0815' must not be before its end performance date!"));
                Assert.That(Refusal(PTBXml(RecalibrationDue: "2026-10-20")),                                             Is.EqualTo("The recalibration due date of the XML calibration certificate 'PTB-DCC-2026-0815' must be after its end performance date!"));
                Assert.That(Refusal(PTBXml()),                                                                           Is.EqualTo("The XML calibration certificate 'PTB-DCC-2026-0815' must be signed by one or two signatures of its root element!"));

                // Another form of signature than DCC.NET and DCC.TS write.
                Assert.That(Refusal(signed.Replace("<Transform Algorithm=\"http://www.w3.org/2001/10/xml-exc-c14n#\"", "<Transform Algorithm=\"http://www.w3.org/TR/2001/REC-xml-c14n-20010315\"")),
                                                                                                                         Is.EqualTo("The signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' must sign the whole document by one reference in exclusive canonicalization!"));
                Assert.That(Refusal(signed.Replace("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256", "http://www.w3.org/2007/05/xmldsig-more#sha256-rsa-MGF1")),
                                                                                                                         Is.EqualTo("The signature method 'http://www.w3.org/2007/05/xmldsig-more#sha256-rsa-MGF1' of the signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' is not supported!"));
                Assert.That(Refusal(signed.Replace("</KeyInfo>", "<KeyName>lab</KeyName></KeyInfo>")),                   Is.EqualTo("The signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' must give exactly one DER encoded key value or RSA key value and no other key information!"));

            }

        }

        #endregion

        #region A_changed_or_foreign_signed_PTB_DCC_is_refused()

        [Test]
        public void A_changed_or_foreign_signed_PTB_DCC_is_refused()
        {

            var network   = NewNetwork();
            var signed    = SignedPTB(PTBXml());
            var changed   = signed.Replace("-0.12 %", "0.12 %");
            var byPTB     = SignedPTB(PTBXml(), TestParties.Party(PTB));
            var (_, labKey) = TestParties.Key(TestParties.Party(LAB));

            Boolean Verifies(String Xml, RoamingNetwork Network, out String? Error, DateTimeOffset? At = null, Boolean RequireAccreditation = true)
            {
                Assert.That(PTBCalibrationCertificate.TryParse(Xml, out var certificate, out var parseError), Is.True, parseError);
                return certificate!.TryVerify(Network, out Error, At, RequireAccreditation);
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Verifies(changed, network, out var error1),                                          Is.False);
                Assert.That(error1,                                                                              Is.EqualTo("The signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' is invalid!"));

                Assert.That(Verifies(byPTB, network, out var error2),                                            Is.False);
                Assert.That(error2,                                                                              Is.EqualTo("The public key of the signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' is no signing key of the calibration laboratory 'EM-LAB'!"));

                Assert.That(Verifies(SignedPTB(PTBXml(LaboratoryId: "OTHER-LAB")), network, out var error3),     Is.False);
                Assert.That(error3,                                                                              Is.EqualTo("The calibration laboratory 'OTHER-LAB' of the XML calibration certificate 'PTB-DCC-2026-0815' is not one of the roaming network 'rn1'!"));

                // The key of the laboratory must be valid on the whole issue date, and at the time of verification.
                var fromNoon  = WithLaboratoryKeys(network, new POIPublicKey(labKey.Key, NotBefore: DateTimeOffset.Parse("2026-10-21T12:00:00Z")));
                Assert.That(Verifies(signed, fromNoon, out var error4),                                          Is.False);
                Assert.That(error4,                                                                              Is.EqualTo($"The signing key '{labKey.Id}' of the calibration laboratory 'EM-LAB' is not valid on the whole issue date 2026-10-21 of the XML calibration certificate 'PTB-DCC-2026-0815'!"));

                var untilEnd  = WithLaboratoryKeys(network, new POIPublicKey(labKey.Key, NotAfter: DateTimeOffset.Parse("2026-10-21T23:59:59.999Z")));
                Assert.That(Verifies(signed, untilEnd, out var error5),                                          Is.True, error5);
                Assert.That(Verifies(signed, untilEnd, out var error6, T0),                                      Is.False);
                Assert.That(error6,                                                                              Is.EqualTo($"The signing key '{labKey.Id}' of the calibration laboratory 'EM-LAB' is not valid at 2026-10-26T09:00:00.000Z!"));

                // The key must be allowed to sign calibration certificates.
                var partyOnly = WithLaboratoryKeys(network, new POIPublicKey(labKey.Key, Usages: [ POIKeyUsages.Party ]));
                Assert.That(Verifies(signed, partyOnly, out var error7),                                         Is.False);
                Assert.That(error7,                                                                              Is.EqualTo($"The signing key '{labKey.Id}' of the calibration laboratory 'EM-LAB' may not sign 'calibrationCertificates', only 'party'!"));

                // The item must match the energy meter as it is at runtime.
                var newFirmware = SignedPTB(PTBXml(Item: [ ("wwcp_energyMeterId", "meter-1"), ("wwcp_manufacturerId", "METERS"), ("wwcp_modelId", "M-500"), ("wwcp_serialNumber", "M500-000815"), ("wwcp_hardwareRevision", "3.0"), ("wwcp_firmwareVersion", "1.8") ]));
                Assert.That(Verifies(newFirmware, network, out var error8),                                      Is.False);
                Assert.That(error8,                                                                              Does.Contain("'1.8'"));

            }

        }

        #endregion

        #region A_PTB_DCC_needs_an_accreditation_of_its_laboratory()

        [Test]
        public void A_PTB_DCC_needs_an_accreditation_of_its_laboratory()
        {

            var network  = NewNetwork();

            Boolean Verifies(String Xml, out String? Error, Boolean RequireAccreditation = true)
            {
                Assert.That(PTBCalibrationCertificate.TryParse(Xml, out var certificate, out var parseError), Is.True, parseError);
                return certificate!.TryVerify(network, out Error, null, RequireAccreditation);
            }

            using (Assert.EnterMultipleScope())
            {

                Assert.That(Verifies(SignedPTB(PTBXml(LaboratoryCode: "D-K-99999-01-00")), out var error1),          Is.False);
                Assert.That(error1,                                                                                  Is.EqualTo("The calibration laboratory code 'D-K-99999-01-00' of the XML calibration certificate 'PTB-DCC-2026-0815' is no accreditation of the calibration laboratory 'EM-LAB' for an energy meter valid on 2026-10-21!"));

                // Issued after the accreditation ended.
                var lateXml = SignedPTB(PTBXml(IssueDate: "2031-01-01", EndPerformanceDate: "2030-12-31", RecalibrationDue: null, LaboratoryCode: null));
                Assert.That(Verifies(lateXml, out var error2),                                                       Is.False);
                Assert.That(error2,                                                                                  Is.EqualTo("The calibration laboratory 'EM-LAB' names no accreditation for an energy meter valid on 2031-01-01!"));
                Assert.That(Verifies(lateXml, out var error3, RequireAccreditation: false),                          Is.True, error3);

                // The JSON-LD form alike, at its time of signing.
                var dcc = SignedBy(NewDCC(network), TestParties.Party(LAB));
                Assert.That(dcc.TryVerify(network, out var error4, T0),                                              Is.True, error4);

            }

        }

        #endregion

        #region A_PTB_DCC_signed_twice_names_both_keys()

        [Test]
        public void A_PTB_DCC_signed_twice_names_both_keys()
        {

            var (_, labKey)    = TestParties.Key(TestParties.Party(LAB));
            var (_, secondKey) = TestParties.Key(new POIPartyId(nameof(CalibrationLaboratory), "EM-LAB/2"));
            var network        = WithLaboratoryKeys(NewNetwork(), labKey, secondKey);

            using var first    = ECDsaOf(TestParties.Party(LAB));
            using var second   = ECDsaOf(new POIPartyId(nameof(CalibrationLaboratory), "EM-LAB/2"));
            using var firstCredential  = DCCSigningCredential.FromECDsa(first);
            using var secondCredential = DCCSigningCredential.FromECDsa(second);

            var twice          = DCCXmlSignature.SignHybridDualToXmlString(XDocument.Parse(PTBXml()), firstCredential, secondCredential);
            var sameKeyTwice   = DCCXmlSignature.SignHybridDualToXmlString(XDocument.Parse(PTBXml()), firstCredential, firstCredential);

            Assert.That(PTBCalibrationCertificate.TryParse(twice,        out var certificate, out var parseError),  Is.True, parseError);
            Assert.That(PTBCalibrationCertificate.TryParse(sameKeyTwice, out var sameKey,     out var parseError2), Is.True, parseError2);

            using (Assert.EnterMultipleScope())
            {

                Assert.That(certificate!.TryVerify(network, out var signingKeys, out var error, T0),  Is.True, error);
                Assert.That(signingKeys.Select(key => key.Id),                                       Is.EqualTo(new[] { labKey.Id, secondKey.Id }));

                Assert.That(VerifiedQIDigitalBundle.TryVerify(network, [], out var bundle, out var bundleError, T0, XMLDocuments: [ twice ]), Is.True, bundleError);
                Assert.That(bundle!.Documents.Single().KeyIds,                                       Is.EqualTo(new[] { labKey.Id, secondKey.Id }));

                Assert.That(sameKey!.TryVerify(network, out var error2, T0),                         Is.False);
                Assert.That(error2,                                                                  Is.EqualTo("The signatures of the XML calibration certificate 'PTB-DCC-2026-0815' must be made by two different keys!"));

            }

        }

        #endregion

        #region A_PTB_DCC_signed_by_ML_DSA_44_verifies()

        [Test]
        public void A_PTB_DCC_signed_by_ML_DSA_44_verifies()
        {

            Assume.That(MLDsa.IsSupported, "ML-DSA is not supported on this platform.");

            using var mlDsa  = MLDsa.GenerateKey(MLDsaAlgorithm.MLDsa44);
            var mlDsaKey     = new POIPublicKey(new COSEKey(COSEKeyType.AKP, Algorithm: COSEAlgorithm.MLDsa44, Pub: mlDsa.ExportMLDsaPublicKey()));
            var (_, labKey)  = TestParties.Key(TestParties.Party(LAB));
            var network      = WithLaboratoryKeys(NewNetwork(), labKey, mlDsaKey);

            using var classical = ECDsaOf(TestParties.Party(LAB));
            using var classicalCredential = DCCSigningCredential.FromECDsa(classical);
            using var mlDsaCredential     = DCCSigningCredential.FromMLDsa(mlDsa);

            var single  = DCCXmlSignature.SignToXmlString(XDocument.Parse(PTBXml()), mlDsa);
            var hybrid  = DCCXmlSignature.SignHybridDualToXmlString(XDocument.Parse(PTBXml()), classicalCredential, mlDsaCredential);

            Assert.That(PTBCalibrationCertificate.TryParse(single, out var singleCertificate, out var parseError1), Is.True, parseError1);
            Assert.That(PTBCalibrationCertificate.TryParse(hybrid, out var hybridCertificate, out var parseError2), Is.True, parseError2);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(singleCertificate!.Signatures.Single().SignatureMethod,                Is.EqualTo("http://www.w3.org/2026/08/xmldsig-more#ml-dsa-44"));
                Assert.That(singleCertificate.TryVerify(network, out var error1, T0),               Is.True, error1);
                Assert.That(hybridCertificate!.TryVerify(network, out var keys, out var error2, T0), Is.True, error2);
                Assert.That(keys.Select(key => key.Id),                                             Is.EqualTo(new[] { labKey.Id, mlDsaKey.Id }));
            }

        }

        #endregion

        #region A_PTB_DCC_signed_by_RSA_verifies()

        [Test]
        public void A_PTB_DCC_signed_by_RSA_verifies()
        {

            using var rsa    = RSA.Create(2048);
            var parameters   = rsa.ExportParameters(false);
            var rsaKey       = new POIPublicKey(new COSEKey(COSEKeyType.RSA, Algorithm: COSEAlgorithm.RS256, N: parameters.Modulus, E: parameters.Exponent));
            var rs512Key     = new POIPublicKey(new COSEKey(COSEKeyType.RSA, Algorithm: COSEAlgorithm.RS512, N: parameters.Modulus, E: parameters.Exponent));
            var (_, labKey)  = TestParties.Key(TestParties.Party(LAB));
            var network      = WithLaboratoryKeys(NewNetwork(), labKey, rsaKey);

            // DCC.NET signs with RSA SHA-256 and PKCS #1 v1.5, its key as a ds:RSAKeyValue.
            var signed       = DCCXmlSignature.SignToXmlString(XDocument.Parse(PTBXml()), rsa);

            Assert.That(signed, Does.Contain("<RSAKeyValue>"));
            Assert.That(PTBCalibrationCertificate.TryParse(signed, out var certificate, out var parseError), Is.True, parseError);

            // The same key as a DER encoded key value: the key information is not signed.
            var keyInfoStart = signed.IndexOf("<KeyInfo>", StringComparison.Ordinal);
            var keyInfoEnd   = signed.IndexOf("</KeyInfo>", StringComparison.Ordinal) + "</KeyInfo>".Length;
            var derForm      = signed[..keyInfoStart] +
                               $"<KeyInfo><dsig11:DEREncodedKeyValue xmlns:dsig11=\"http://www.w3.org/2009/xmldsig11#\">{Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo())}</dsig11:DEREncodedKeyValue></KeyInfo>" +
                               signed[keyInfoEnd..];

            Assert.That(PTBCalibrationCertificate.TryParse(derForm, out var derCertificate, out var derError), Is.True, derError);

            String Refusal(String Xml, RoamingNetwork Network)
                => PTBCalibrationCertificate.TryParse(Xml, out var parsed, out var error) && parsed.TryVerify(Network, out error, T0) ? "valid" : error!;

            using (Assert.EnterMultipleScope())
            {

                Assert.That(certificate!.Signatures.Single().SignatureMethod,                       Is.EqualTo("http://www.w3.org/2001/04/xmldsig-more#rsa-sha256"));
                Assert.That(certificate.Signatures.Single().PublicKey.ToArray(),                     Is.EqualTo(rsa.ExportSubjectPublicKeyInfo()));
                Assert.That(certificate.TryVerify(network, out var keys, out var error1, T0),        Is.True, error1);
                Assert.That(keys.Single().Id,                                                        Is.EqualTo(rsaKey.Id));
                Assert.That(derCertificate!.TryVerify(network, out var error2, T0),                  Is.True, error2);

                // Changed after it was signed.
                Assert.That(Refusal(signed.Replace("-0.12 %", "0.12 %"), network),
                                                                                                     Is.EqualTo("The signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' is invalid!"));

                // The key of the network is one of RS512: SHA-256 does not fit it.
                Assert.That(Refusal(signed, WithLaboratoryKeys(NewNetwork(), labKey, rs512Key)),     Is.EqualTo($"The signature method 'http://www.w3.org/2001/04/xmldsig-more#rsa-sha256' of the signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' does not fit the key '{rs512Key.Id}'!"));

                // An RSA key value with other key information beside it.
                Assert.That(Refusal(signed.Replace("</KeyValue>", "</KeyValue><KeyName>lab</KeyName>"), network),
                                                                                                     Is.EqualTo("The signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' must give exactly one DER encoded key value or RSA key value and no other key information!"));

            }

            // A key of 1024 bits does not fit, even where the network holds it.
            using var small  = RSA.Create(1024);
            var smallParams  = small.ExportParameters(false);
            var smallKey     = new POIPublicKey(new COSEKey(COSEKeyType.RSA, Algorithm: COSEAlgorithm.RS256, N: smallParams.Modulus, E: smallParams.Exponent));

            var smallSigned  = DCCXmlSignature.SignToXmlString(XDocument.Parse(PTBXml()), small);

            Assert.That(Refusal(smallSigned, WithLaboratoryKeys(NewNetwork(), labKey, smallKey)),
                        Is.EqualTo($"The signature method 'http://www.w3.org/2001/04/xmldsig-more#rsa-sha256' of the signature 1 of the XML calibration certificate 'PTB-DCC-2026-0815' does not fit the key '{smallKey.Id}'!"));

        }

        #endregion

    }

}
