using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

using Org.BouncyCastle.Crypto.Parameters;

using org.GraphDefined.Vanaheimr.Illias;
using DCCXmlSignature = org.GraphDefined.Vanaheimr.DCC.DCCXmlSignature;

using cloud.charging.open.protocols.WWCP.POI;


public static class ExampleA17
{

    // The calibration certificate of the PTB, in its XML: the laboratory software of EM-LAB issues every certificate as
    // the PTB defines the DCC, in XML (DCC 3.4.0-rc.4), signed by an XML signature; EM-LAB hands out the calibration of
    // the meter of DE*GEF*E2*1 of example A14 in this form as well. POI reads it as it is, the text EM-LAB signed: it names
    // its laboratory and its item by reference types of the namespace wwcp, and its signature gives the public key of one
    // of the laboratory's signing keys of QA (concepts/QIDigital.md 3.4). Anybody checks it against QA as the JSON form:
    // the key, valid on the whole day of issue, the accreditation of the laboratory, the meter as QA names it.


    /// <summary>
    /// The XML calibration certificate of the meter of DE*GEF*E2*1, as EM-LAB hands it out.
    /// </summary>
    internal const String XMLCalibrationCertificate  = "published/EM-LAB-DCC-2026-0815.xml";


    public static void Run(ExampleA11.Result A11)
    {

        var qa = A11.History.Head.RoamingNetwork;

        #region 1. EM-LAB issues the calibration of the meter of DE*GEF*E2*1 in the XML of the PTB

        // The calibration of example A14, as its laboratory software has it: the same meter, the same dates and results.
        if (!DigitalCalibrationCertificate.TryParse(File.ReadAllText(ExampleA14.CalibrationCertificate), out var calibration, out var error))
            Helpers.Fail(error);

        var document = Document(calibration);

        // Signed by the software of EM-LAB with its ES256 key for XML certificates, by DCC.NET: one enveloped signature
        // whose key information is the DER of the public key, deterministic as RFC 6979 says.
        var key      = (ECPrivateKeyParameters) Helpers.ReadKey("EM-LAB/signing-xml-privateKey.pem");

        using var signingKey = new RFC6979ECDsa(key);

        var xml      = DCCXmlSignature.SignToXmlString(document, signingKey);

        // Handed out as it was signed: its UTF-8, without a byte order mark.
        File.WriteAllBytes(XMLCalibrationCertificate, new UTF8Encoding(false).GetBytes(xml));

        if (!PTBCalibrationCertificate.TryParse(xml, out var certificate, out error) ||
            !certificate.TryVerify(qa, out error, Timestamp.Now))
            Helpers.Fail(error);

        Console.WriteLine($"EM-LAB: {certificate.Id}, issued {certificate.IssueDate:yyyy-MM-dd}, the {certificate.Item.Text}, {xml.Length} characters, signed with {certificate.Signatures[0].SignatureMethod}");

        // The same document signed again: the same signature.
        Console.WriteLine($"Signed again: {(DCCXmlSignature.SignToXmlString(document, signingKey) == xml ? "the same text" : "another text")}");
        Console.WriteLine();

        #endregion

    }


    /// <summary>
    /// Anybody checks the XML calibration certificate of the meter of DE*GEF*E2*1 against QA as published, on its own and
    /// in one bundle with the papers of example A14.
    /// </summary>
    public static void Validate()
    {

        #region 2. The XML calibration certificate, checked

        // a) QA as published, checked against the trust anchor of epoch 2 as in example A14.
        if (!RoamingNetworkTrustAnchor.TryParse(File.ReadAllText("published/QA-trustAnchor-mldsa.txt"), out var anchor, out var error))
            Helpers.Fail(error);

        if (!RoamingNetwork.TryParse(Helpers.ReadJSON("published/QA.json"), out var qa, out error))
            Helpers.Fail(error);

        if (!RoamingNetworkCommit.TryParse(Helpers.ReadJSON("published/QA-commit.json"), out var commit, out error))
            Helpers.Fail(error);

        if (!qa.Operator!.KeyStatement!.TryVerify(anchor.Holders, qa.Operator.IdentityKeys, out _, out error, anchor.MinConsensus, Timestamp.Now))
            Helpers.Fail(error);

        if (qa.Id != anchor.Id || commit.RoamingNetworkId != qa.Id || !qa.MatchesCommitETags(commit.ETags))
            Helpers.Fail("the commit does not lead to the roaming network of the trust anchor");

        Console.WriteLine($"QA, revision {commit.Revision} of epoch {commit.Epoch}: checked against the trust anchor of epoch 2");

        // b) The certificate, read from its bytes as they are: a byte order mark would be refused, not taken out.
        var now = Timestamp.Now;
        var xml = new UTF8Encoding(false).GetString(File.ReadAllBytes(XMLCalibrationCertificate));

        if (!PTBCalibrationCertificate.TryParse(xml, out var certificate, out error))
            Helpers.Fail(error);

        Console.WriteLine($"{certificate.Id}, by {certificate.CalibrationLaboratoryId}, {certificate.CalibrationLaboratoryCode}: {(certificate.TryVerify(qa, out var keys, out error, now) ? "valid" : error)}");
        Console.WriteLine($"  the {certificate.Item.Text}, the {certificate.Item.ModelId} of {certificate.Item.ManufacturerId} of serial number {certificate.Item.SerialNumber}, hardware {certificate.Item.HardwareRevision}, firmware {certificate.Item.FirmwareVersion}: as QA names it");
        Console.WriteLine($"  issued {certificate.IssueDate:yyyy-MM-dd}, standing for its time of signing; recalibration due {certificate.RecalibrationDue:yyyy-MM-dd}; passes: {certificate.Passes}");
        Console.WriteLine($"  signature 1: {certificate.Signatures[0].SignatureMethod}, the key '{keys.Single().Id}' of {certificate.CalibrationLaboratoryId}, valid on the whole issue date");
        Console.WriteLine($"  digest: {certificate.Digest}");

        // c) In one bundle with the papers of example A14: the JSON documents first, then the XML one; both calibration
        //    certificates are for the same meter, which the certificates of conformity cover.
        var documents = new[] { ExampleA14.CertificateOfConformity, ExampleA14.QualitySystemApproval, ExampleA14.DeclarationOfConformity, ExampleA14.CalibrationCertificate }.
                            Select(Helpers.ReadJSON).
                            ToArray();

        if (!VerifiedQIDigitalBundle.TryVerify(qa, documents, out var bundle, out error, now, XMLDocuments: [ xml ]))
            Helpers.Fail(error);

        Console.WriteLine($"The bundle: {bundle.ComplianceLevel.ToText()}, for the {bundle.TargetItem?.Text}, valid until {bundle.ValidUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

        foreach (var entry in bundle.Documents)
            Console.WriteLine($"  {entry.Kind.ToText(),-26} {entry.Id,-18} by {entry.IssuerId,-7} signed {entry.SignedAt:yyyy-MM-dd} by {entry.KeyIds.Length} key(s)");

        #endregion

        #region 3. What is refused

        // a) Another error at Imax, changed after it was signed.
        var changed = xml.Replace("<si:value>-0.21</si:value>", "<si:value>-0.12</si:value>");

        Console.WriteLine($"Another error at Imax: {Refusal(changed, qa, now)}");

        // b) The same document, signed by a key which is none of the laboratory's.
        using var otherKey = new RFC6979ECDsa((ECPrivateKeyParameters) Org.BouncyCastle.Security.PrivateKeyFactory.CreateKey(
                                                  ECDsa.Create(ECCurve.NamedCurves.nistP256).ExportPkcs8PrivateKey()));

        Console.WriteLine($"Signed by another key: {Refusal(DCCXmlSignature.SignToXmlString(XDocument.Parse(Unsigned(xml)), otherKey), qa, now)}");

        // c) The bundle, once the meter is due for recalibration.
        var dueAt = certificate.RecalibrationDueAt!.Value;

        Console.WriteLine($"At {dueAt.ToISO8601()}: {(VerifiedQIDigitalBundle.TryVerify(qa, [], out _, out error, dueAt, XMLDocuments: [ xml ]) ? "valid" : error)}");

        #endregion

    }


    #region Document(Calibration)

    // The XML of the PTB of the given calibration: its laboratory and its item named by reference types of the namespace
    // wwcp, declared in its refTypeDefinitions; its results in the units of the D-SI, each error with its expanded
    // uncertainty and its conformity; when its meter is due for recalibration, a statement of the type wwcp_recalibrationDue.
    private static XDocument Document(DigitalCalibrationCertificate Calibration)
    {

        static String Date(DateTimeOffset Timestamp)
            => Timestamp.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        static String Number(Decimal Value)
            => Value.ToString(CultureInfo.InvariantCulture);

        var item     = Calibration.Item;
        var results  = new StringBuilder();

        foreach (var result in Calibration.MeasurementResults.Single().Results)
        {

            var current  = result.Quantities.Single(quantity => quantity.RefType == "basic_nominalValue");
            var measured = result.Quantities.Single(quantity => quantity.RefType == "basic_measurementError");

            results.Append($$"""
                        <dcc:result refType="basic_calibrationPoint">
                            <dcc:name><dcc:content lang="en">{{result.Name.FirstText()}}</dcc:content></dcc:name>
                            <dcc:data>
                                <dcc:quantity refType="basic_nominalValue">
                                    <si:real><si:value>{{Number(current.Value)}}</si:value><si:unit>\ampere</si:unit></si:real>
                                </dcc:quantity>
                                <dcc:quantity refType="basic_measurementError">
                                    <si:real>
                                        <si:value>{{Number(measured.Value)}}</si:value>
                                        <si:unit>\percent</si:unit>
                                        <si:measurementUncertaintyUnivariate>
                                            <si:expandedMU>
                                                <si:valueExpandedMU>{{Number(measured.ExpandedUncertainty!.Value)}}</si:valueExpandedMU>
                                                <si:coverageFactor>{{measured.CoverageFactor}}</si:coverageFactor>
                                                <si:coverageProbability>{{Number(measured.CoverageProbability!.Value)}}</si:coverageProbability>
                                            </si:expandedMU>
                                        </si:measurementUncertaintyUnivariate>
                                    </si:real>
                                    <dcc:measurementMetaData>
                                        <dcc:metaData refType="basic_conformity">
                                            <dcc:declaration><dcc:content lang="en">Within the maximum permissible error of ± {{Number(measured.ToleranceUpper!.Value)}} %</dcc:content></dcc:declaration>
                                            <dcc:conformity>{{(measured.Conformity == QIDigitalConformity.Pass ? "pass" : "fail")}}</dcc:conformity>
                                        </dcc:metaData>
                                    </dcc:measurementMetaData>
                                </dcc:quantity>
                            </dcc:data>
                        </dcc:result>

        """);

        }

        return XDocument.Parse($$"""
            <dcc:digitalCalibrationCertificate xmlns:dcc="https://ptb.de/dcc" xmlns:si="https://ptb.de/si" schemaVersion="3.4.0-rc.4">
                <dcc:administrativeData>
                    <dcc:dccSoftware>
                        <dcc:software>
                            <dcc:name><dcc:content>EM-LAB laboratory software, DCC.NET</dcc:content></dcc:name>
                            <dcc:release>2026.12</dcc:release>
                        </dcc:software>
                    </dcc:dccSoftware>
                    <dcc:refTypeDefinitions>
                        <dcc:refTypeDefinition>
                            <dcc:name><dcc:content lang="en">WWCP reference types</dcc:content></dcc:name>
                            <dcc:namespace>wwcp</dcc:namespace>
                            <dcc:link>https://open.charging.cloud/dcc/refTypes/wwcp</dcc:link>
                            <dcc:release>1.0.0</dcc:release>
                        </dcc:refTypeDefinition>
                    </dcc:refTypeDefinitions>
                    <dcc:coreData>
                        <dcc:countryCodeISO3166_1>DE</dcc:countryCodeISO3166_1>
                        <dcc:usedLangCodeISO639_1>en</dcc:usedLangCodeISO639_1>
                        <dcc:mandatoryLangCodeISO639_1>en</dcc:mandatoryLangCodeISO639_1>
                        <dcc:uniqueIdentifier>{{Calibration.Id}}</dcc:uniqueIdentifier>
                        <dcc:identifications>
                            <dcc:identification refType="wwcp_calibrationLaboratoryId">
                                <dcc:issuer>calibrationLaboratory</dcc:issuer>
                                <dcc:value>{{Calibration.CalibrationLaboratoryId}}</dcc:value>
                            </dcc:identification>
                        </dcc:identifications>
                        <dcc:beginPerformanceDate>{{Date(Calibration.BeginPerformanceDate)}}</dcc:beginPerformanceDate>
                        <dcc:endPerformanceDate>{{Date(Calibration.EndPerformanceDate)}}</dcc:endPerformanceDate>
                        <dcc:performanceLocation>customer</dcc:performanceLocation>
                        <dcc:issueDate>{{Date(Calibration.Signature!.SignedAt)}}</dcc:issueDate>
                    </dcc:coreData>
                    <dcc:items>
                        <dcc:item>
                            <dcc:name><dcc:content lang="en">Energy meter {{item.Id}}</dcc:content></dcc:name>
                            <dcc:manufacturer><dcc:name><dcc:content>{{item.ManufacturerId}}</dcc:content></dcc:name></dcc:manufacturer>
                            <dcc:model>{{item.ModelId}}</dcc:model>
                            <dcc:identifications>
                                <dcc:identification refType="wwcp_energyMeterId"><dcc:issuer>owner</dcc:issuer><dcc:value>{{item.Id}}</dcc:value></dcc:identification>
                                <dcc:identification refType="wwcp_manufacturerId"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>{{item.ManufacturerId}}</dcc:value></dcc:identification>
                                <dcc:identification refType="wwcp_modelId"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>{{item.ModelId}}</dcc:value></dcc:identification>
                                <dcc:identification refType="wwcp_serialNumber"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>{{item.SerialNumber}}</dcc:value></dcc:identification>
                                <dcc:identification refType="wwcp_hardwareRevision"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>{{item.HardwareRevision}}</dcc:value></dcc:identification>
                                <dcc:identification refType="wwcp_firmwareVersion"><dcc:issuer>manufacturer</dcc:issuer><dcc:value>{{item.FirmwareVersion}}</dcc:value></dcc:identification>
                            </dcc:identifications>
                        </dcc:item>
                    </dcc:items>
                    <dcc:calibrationLaboratory>
                        <dcc:calibrationLaboratoryCode>{{Calibration.CalibrationLaboratoryCode}}</dcc:calibrationLaboratoryCode>
                        <dcc:contact>
                            <dcc:name><dcc:content>Jena Energy Meter Calibration Laboratory</dcc:content></dcc:name>
                            <dcc:location><dcc:city>Jena</dcc:city><dcc:countryCode>DE</dcc:countryCode></dcc:location>
                        </dcc:contact>
                    </dcc:calibrationLaboratory>
                    <dcc:respPersons>
                        <dcc:respPerson>
                            <dcc:person><dcc:name><dcc:content>Dr. Erika Mustermann</dcc:content></dcc:name></dcc:person>
                            <dcc:role>Head of laboratory</dcc:role>
                            <dcc:mainSigner>true</dcc:mainSigner>
                        </dcc:respPerson>
                        <dcc:respPerson>
                            <dcc:person><dcc:name><dcc:content>Max Mustermann</dcc:content></dcc:name></dcc:person>
                            <dcc:role>Calibration engineer</dcc:role>
                        </dcc:respPerson>
                    </dcc:respPersons>
                    <dcc:customer>
                        <dcc:name><dcc:content>{{Calibration.Customer}}</dcc:content></dcc:name>
                        <dcc:location><dcc:city>Jena</dcc:city><dcc:countryCode>DE</dcc:countryCode></dcc:location>
                    </dcc:customer>
                    <dcc:statements>
                        <dcc:statement refType="basic_conformity">
                            <dcc:norm>EN 50470-3:2022</dcc:norm>
                            <dcc:declaration><dcc:content lang="en">The meter conforms to its accuracy class B.</dcc:content></dcc:declaration>
                            <dcc:conformity>pass</dcc:conformity>
                        </dcc:statement>
                        <dcc:statement refType="wwcp_recalibrationDue">
                            <dcc:declaration><dcc:content lang="en">The meter is to be calibrated again by this date.</dcc:content></dcc:declaration>
                            <dcc:date>{{Date(Calibration.RecalibrationDue!.Value)}}</dcc:date>
                        </dcc:statement>
                    </dcc:statements>
                </dcc:administrativeData>
                <dcc:measurementResults>
                    <dcc:measurementResult>
                        <dcc:name><dcc:content lang="en">Measurement error of the active energy</dcc:content></dcc:name>
                        <dcc:usedMethods>
                            <dcc:usedMethod>
                                <dcc:name><dcc:content lang="en">Accuracy test of static meters</dcc:content></dcc:name>
                                <dcc:norm>EN 50470-3:2022</dcc:norm>
                            </dcc:usedMethod>
                        </dcc:usedMethods>
                        <dcc:results>
            {{results}}            </dcc:results>
                    </dcc:measurementResult>
                </dcc:measurementResults>
            </dcc:digitalCalibrationCertificate>
            """, LoadOptions.PreserveWhitespace);

    }

    #endregion

    #region Helpers

    // Why the given text is refused as a calibration certificate of QA, or "valid".
    private static String Refusal(String Xml, RoamingNetwork QA, DateTimeOffset Now)

        => PTBCalibrationCertificate.TryParse(Xml, out var certificate, out var error) && certificate.TryVerify(QA, out error, Now)
               ? "valid"
               : error!;

    // The given certificate without its signatures.
    private static String Unsigned(String Xml)
    {
        var document = XDocument.Parse(Xml, LoadOptions.PreserveWhitespace);
        document.Root!.Elements(XNamespace.Get("http://www.w3.org/2000/09/xmldsig#") + "Signature").Remove();
        return document.ToString(SaveOptions.DisableFormatting);
    }

    #endregion

}
