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

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.COSE;
using org.GraphDefined.Vanaheimr.DCC;

#endregion

// CompositeMLDsa is still marked experimental in .NET; DCC.NET verifies composite signatures by it.
#pragma warning disable SYSLIB5006

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// A signature of an XML calibration certificate of the PTB, as it is read (concepts/QIDigital.md 3.4, step 10).
    /// </summary>
    /// <param name="Number">Its number, 1 for the first in document order.</param>
    /// <param name="SignatureMethod">The URI of its ds:SignatureMethod, one of PTBCalibrationCertificate.SignatureMethods.</param>
    /// <param name="PublicKey">The DER of the SubjectPublicKeyInfo of its dsig11:DEREncodedKeyValue, or of the RSA key of its ds:RSAKeyValue.</param>
    public sealed record PTBCalibrationCertificateSignature(Int32                 Number,
                                                            String                SignatureMethod,
                                                            ImmutableArray<Byte>  PublicKey);


    /// <summary>
    /// A digital calibration certificate of the PTB as its XML schema defines it (DCC 3.4.0-rc.4), of a single charging
    /// station or energy meter, signed by one or two XML signatures with signing keys its calibration laboratory holds in
    /// the roaming network (SPECIFICATION.md 14.10; concepts/QIDigital.md 3.4): what a laboratory's software, e.g.
    /// DCC.NET or DCC.TS, issues anyway, beside the JSON-LD DigitalCalibrationCertificate.
    /// </summary>
    /// <remarks>
    /// It is kept as the text it was handed over as: its bytes are its UTF-8 without a byte order mark, and its digest is
    /// the SHA-256 of these bytes. Its issue date stands for the time of signing, which an XML signature does not have.
    /// </remarks>
    public sealed class PTBCalibrationCertificate
    {

        #region Data

        /// <summary>
        /// The namespace of the DCC.
        /// </summary>
        public const String DCCNamespaceURI           = "https://ptb.de/dcc";

        /// <summary>
        /// The namespace of XML signatures.
        /// </summary>
        public const String XMLDSigNamespaceURI       = "http://www.w3.org/2000/09/xmldsig#";

        /// <summary>
        /// The namespace of XML signatures 1.1, of the dsig11:DEREncodedKeyValue.
        /// </summary>
        public const String XMLDSig11NamespaceURI     = "http://www.w3.org/2009/xmldsig11#";

        /// <summary>
        /// The namespace and the transform of the XPath Filter 2.0.
        /// </summary>
        public const String XPathFilter2URI           = "http://www.w3.org/2002/06/xmldsig-filter2";

        /// <summary>
        /// The exclusive canonicalization without comments.
        /// </summary>
        public const String ExclusiveC14NURI          = "http://www.w3.org/2001/10/xml-exc-c14n#";

        /// <summary>
        /// The enveloped signature transform.
        /// </summary>
        public const String EnvelopedSignatureURI     = "http://www.w3.org/2000/09/xmldsig#enveloped-signature";

        /// <summary>
        /// The schema version of the DCC it is written in.
        /// </summary>
        public const String SchemaVersion             = "3.4.0-rc.4";

        /// <summary>
        /// The reference type token naming its calibration laboratory.
        /// </summary>
        public const String CalibrationLaboratoryIdRefType = "wwcp_calibrationLaboratoryId";

        /// <summary>
        /// The reference type token of the statement naming when its item is due for recalibration.
        /// </summary>
        public const String RecalibrationDueRefType   = "wwcp_recalibrationDue";

        /// <summary>
        /// The reference type tokens of the identifications of its item, in the order they are checked.
        /// </summary>
        public static readonly ImmutableArray<String> ItemRefTypes = [
            "wwcp_chargingStationId",
            "wwcp_energyMeterId",
            "wwcp_manufacturerId",
            "wwcp_modelId",
            "wwcp_serialNumber",
            "wwcp_hardwareRevision",
            "wwcp_firmwareVersion"
        ];

        /// <summary>
        /// The signature methods of POI, each with its digest method and what key it needs: the COSE key type, the curve of
        /// an EC2 key, and the COSE algorithms the key may name (concepts/QIDigital.md 3.4, the table).
        /// </summary>
        public static readonly ImmutableDictionary<String, (String DigestMethod, COSEKeyKind KeyType, String? Curve, ImmutableArray<String> Algorithms)> SignatureMethods =
            new Dictionary<String, (String, COSEKeyKind, String?, ImmutableArray<String>)> {
                { "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256",          ("http://www.w3.org/2001/04/xmlenc#sha256",      COSEKeyKind.EC2, "P-256", [ "ES256", "ESP256" ]) },
                { "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha384",          ("http://www.w3.org/2001/04/xmldsig-more#sha384", COSEKeyKind.EC2, "P-384", [ "ES384", "ESP384" ]) },
                { "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha512",          ("http://www.w3.org/2001/04/xmlenc#sha512",      COSEKeyKind.EC2, "P-521", [ "ES512", "ESP512" ]) },
                { "http://www.w3.org/2026/08/xmldsig-more#ml-dsa-44",             ("http://www.w3.org/2001/04/xmlenc#sha256",      COSEKeyKind.AKP, null,    [ "ML-DSA-44" ]) },
                { "http://www.w3.org/2026/08/xmldsig-more#ml-dsa-65",             ("http://www.w3.org/2001/04/xmlenc#sha512",      COSEKeyKind.AKP, null,    [ "ML-DSA-65" ]) },
                { "http://www.w3.org/2026/08/xmldsig-more#ml-dsa-87",             ("http://www.w3.org/2001/04/xmlenc#sha512",      COSEKeyKind.AKP, null,    [ "ML-DSA-87" ]) },
                { "http://www.w3.org/2026/08/xmldsig-more#mldsa44-ed25519-sha512", ("http://www.w3.org/2001/04/xmlenc#sha512",      COSEKeyKind.AKP, null,    [ "ML-DSA-44-Ed25519" ]) },
                { "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256",            ("http://www.w3.org/2001/04/xmlenc#sha256",      COSEKeyKind.RSA, null,    [ "RS256" ]) },
                { "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384",            ("http://www.w3.org/2001/04/xmldsig-more#sha384", COSEKeyKind.RSA, null,    [ "RS384" ]) },
                { "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512",            ("http://www.w3.org/2001/04/xmlenc#sha512",      COSEKeyKind.RSA, null,    [ "RS512" ]) }
            }.ToImmutableDictionary(StringComparer.Ordinal);

        /// <summary>
        /// The kinds of keys of the signature methods.
        /// </summary>
        public enum COSEKeyKind
        {

            /// <summary>
            /// An elliptic curve key of a NIST curve.
            /// </summary>
            EC2,

            /// <summary>
            /// An algorithm key pair, e.g. of ML-DSA.
            /// </summary>
            AKP,

            /// <summary>
            /// An RSA key of at least 2048 bits, signing RSASSA-PKCS1-v1_5.
            /// </summary>
            RSA

        }

        private static readonly XNamespace dcc    = DCCNamespaceURI;
        private static readonly XNamespace ds     = XMLDSigNamespaceURI;
        private static readonly XNamespace dsig11 = XMLDSig11NamespaceURI;
        private static readonly XNamespace xf2    = XPathFilter2URI;

        private static readonly Regex XMLDeclarationEncoding = new (@"\A<\?xml[ \t\r\n][^?]*?encoding[ \t\r\n]*=[ \t\r\n]*([""'])(.*?)\1", RegexOptions.CultureInvariant);
        private static readonly Regex DateWritten            = new (@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}\z",                                RegexOptions.CultureInvariant);
        private static readonly Regex DatePart               = new (@"\A(-?)([0-9]{4,})-([0-9]{2})-([0-9]{2})",                       RegexOptions.CultureInvariant);

        private static readonly Char[] XMLWhiteSpace = [ ' ', '\t', '\r', '\n' ];

        #endregion

        #region Properties

        /// <summary>
        /// The text it was handed over as.
        /// </summary>
        public String                                              Text                        { get; }

        /// <summary>
        /// The lowercase hexadecimal SHA-256 of its UTF-8 bytes.
        /// </summary>
        public String                                              Digest                      { get; }

        /// <summary>
        /// Its identification, its dcc:uniqueIdentifier.
        /// </summary>
        public String                                              Id                          { get; }

        /// <summary>
        /// Its calibration laboratory, named by its identification of the reference type wwcp_calibrationLaboratoryId.
        /// </summary>
        public CalibrationLaboratory_Id                            CalibrationLaboratoryId     { get; }

        /// <summary>
        /// Its dcc:calibrationLaboratoryCode, the number of an accreditation of its laboratory, if it gives one.
        /// </summary>
        public String?                                             CalibrationLaboratoryCode   { get; }

        /// <summary>
        /// The charging station or energy meter it calibrated, as its identifications name it.
        /// </summary>
        public QIDigitalItem                                       Item                        { get; }

        /// <summary>
        /// Its dcc:issueDate, standing for when it was signed.
        /// </summary>
        public DateOnly                                            IssueDate                   { get; }

        /// <summary>
        /// When its item is due for recalibration, if it names it.
        /// </summary>
        public DateOnly?                                           RecalibrationDue            { get; }

        /// <summary>
        /// Its signatures, one or two.
        /// </summary>
        public ImmutableArray<PTBCalibrationCertificateSignature>  Signatures                  { get; }

        /// <summary>
        /// The conformities it states, the texts of its dcc:conformity and the tokens of its dcc:conformityXMLList.
        /// </summary>
        public ImmutableArray<String>                              Conformities                { get; }


        /// <summary>
        /// The beginning of its issue date, 00:00:00.000Z: its time of signing in a bundle.
        /// </summary>
        public DateTimeOffset                                      SignedAt
            => Accreditation.StartOf(IssueDate);

        /// <summary>
        /// The end of its issue date, 23:59:59.999Z: when its signing keys must not be revoked.
        /// </summary>
        public DateTimeOffset                                      IssueDateEnd
            => Accreditation.EndOf(IssueDate);

        /// <summary>
        /// The beginning of its recalibration due date, 00:00:00.000Z, if it names one.
        /// </summary>
        public DateTimeOffset?                                     RecalibrationDueAt
            => RecalibrationDue.HasValue ? Accreditation.StartOf(RecalibrationDue.Value) : null;

        /// <summary>
        /// The certificate in words.
        /// </summary>
        public String                                              DocumentText
            => $"the XML calibration certificate '{Id}'";

        /// <summary>
        /// Its issuer in words.
        /// </summary>
        public String                                              IssuerText
            => $"the calibration laboratory '{CalibrationLaboratoryId}'";

        #endregion

        #region (private) Constructor(s)

        private PTBCalibrationCertificate(String                                           Text,
                                          String                                           Digest,
                                          String                                           Id,
                                          CalibrationLaboratory_Id                         CalibrationLaboratoryId,
                                          String?                                          CalibrationLaboratoryCode,
                                          QIDigitalItem                                    Item,
                                          DateOnly                                         IssueDate,
                                          DateOnly?                                        RecalibrationDue,
                                          IEnumerable<PTBCalibrationCertificateSignature>  Signatures,
                                          IEnumerable<String>                              Conformities)
        {

            this.Text                       = Text;
            this.Digest                     = Digest;
            this.Id                         = Id;
            this.CalibrationLaboratoryId    = CalibrationLaboratoryId;
            this.CalibrationLaboratoryCode  = CalibrationLaboratoryCode;
            this.Item                       = Item;
            this.IssueDate                  = IssueDate;
            this.RecalibrationDue           = RecalibrationDue;
            this.Signatures                 = [ .. Signatures ];
            this.Conformities               = [ .. Conformities ];

        }

        #endregion


        #region Passes

        /// <summary>
        /// Whether it states at least one conformity and every one is "pass".
        /// </summary>
        public Boolean Passes

            => Conformities.Length > 0 &&
               Conformities.All(conformity => conformity == "pass");

        #endregion

        #region IsDueAt(Timestamp)

        /// <summary>
        /// Whether its item is due for recalibration at the given time: it names a due date and the time is not before it.
        /// </summary>
        public Boolean IsDueAt(DateTimeOffset Timestamp)

            => RecalibrationDueAt.HasValue &&
               Timestamp >= RecalibrationDueAt.Value;

        #endregion


        #region (static) TryParse(Text, out Certificate, out ErrorResponse)

        /// <summary>
        /// Try to read the given text of an XML calibration certificate of the PTB, without a roaming network: steps 1 to 10
        /// of concepts/QIDigital.md 3.4, in their order. Its signatures are verified against a roaming network (TryVerify).
        /// </summary>
        /// <param name="Text">The text of the certificate.</param>
        /// <param name="Certificate">The certificate read.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        public static Boolean TryParse(String                                               Text,
                                       [NotNullWhen(true)]  out PTBCalibrationCertificate?  Certificate,
                                       [NotNullWhen(false)] out String?                     ErrorResponse)
        {

            Certificate = null;

            if (Text is null)
            {
                ErrorResponse = "The XML calibration certificate is no well-formed XML!";
                return false;
            }

            #region 1. Text and encoding

            if (Text.StartsWith('﻿'))
            {
                ErrorResponse = "The XML calibration certificate must not begin with a byte order mark!";
                return false;
            }

            if (XMLDeclarationEncoding.Match(Text) is { Success: true } encoding &&
                !String.Equals(encoding.Groups[2].Value, "UTF-8", StringComparison.OrdinalIgnoreCase))
            {
                ErrorResponse = "The XML calibration certificate must be encoded in UTF-8!";
                return false;
            }

            var bytes  = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetBytes(Text);
            var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));

            #endregion

            #region 2. Well-formed, without a document type declaration and without processing instructions

            XDocument document;

            try
            {

                using var reader = XmlReader.Create(new StringReader(Text),
                                                    new XmlReaderSettings {
                                                        DtdProcessing  = DtdProcessing.Prohibit,
                                                        XmlResolver    = null
                                                    });

                document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);

            }
            catch (Exception e)
            {
                ErrorResponse = $"The XML calibration certificate is no well-formed XML!: {e.Message}";
                return false;
            }

            if (document.DescendantNodes().OfType<XProcessingInstruction>().Any() ||
                document.Nodes().OfType<XProcessingInstruction>().Any())
            {
                ErrorResponse = "The XML calibration certificate is no well-formed XML!: it must not hold processing instructions";
                return false;
            }

            #endregion

            #region 3. Its root and its schema version

            var root = document.Root;

            if (root is null || root.Name != dcc + "digitalCalibrationCertificate")
            {
                ErrorResponse = "The XML calibration certificate is no digital calibration certificate of the PTB!";
                return false;
            }

            if (root.Attribute("schemaVersion")?.Value != SchemaVersion)
            {
                ErrorResponse = $"The XML calibration certificate must have the schema version '{SchemaVersion}'!";
                return false;
            }

            #endregion

            #region 4. Valid against the schemas

            try
            {

                using var stream  = new MemoryStream(bytes, writable: false);
                var validation    = DCCSchema.Validate(stream);

                if (!validation.IsValid)
                {
                    ErrorResponse = $"The XML calibration certificate is not valid against the DCC {SchemaVersion} schema!" +
                                    (validation.Errors.Count > 0 ? $": {validation.Errors[0]}" : "");
                    return false;
                }

            }
            catch (Exception e)
            {
                ErrorResponse = $"The XML calibration certificate is not valid against the DCC {SchemaVersion} schema!: {e.Message}";
                return false;
            }

            #endregion

            var administrativeData  = root.Element(dcc + "administrativeData");
            var coreData            = administrativeData?.Element(dcc + "coreData");

            #region 5. Its identification, which the schema leaves without white space at its ends

            var id = coreData?.Element(dcc + "uniqueIdentifier")?.Value ?? "";

            #endregion

            #region 6. Its calibration laboratory

            var laboratoryIdentifications = (coreData?.Element(dcc + "identifications")?.Elements(dcc + "identification") ?? []).
                                                Where(identification => HasRefType(identification, CalibrationLaboratoryIdRefType)).
                                                ToArray();

            if (laboratoryIdentifications.Length != 1)
            {
                ErrorResponse = $"The XML calibration certificate '{id}' must name its calibration laboratory exactly once by the reference type '{CalibrationLaboratoryIdRefType}'!";
                return false;
            }

            var laboratoryIdText = laboratoryIdentifications[0].Element(dcc + "value")?.Value ?? "";

            if (!CalibrationLaboratory_Id.TryParse(laboratoryIdText, out var calibrationLaboratoryId))
            {
                ErrorResponse = $"The calibration laboratory identification '{laboratoryIdText}' of the XML calibration certificate '{id}' is invalid!";
                return false;
            }

            #endregion

            #region 7. Its item

            var items = (administrativeData?.Element(dcc + "items")?.Elements(dcc + "item") ?? []).ToArray();

            if (items.Length != 1)
            {
                ErrorResponse = $"The XML calibration certificate '{id}' must name exactly one item!";
                return false;
            }

            var itemIdentifications = (items[0].Element(dcc + "identifications")?.Elements(dcc + "identification") ?? []).ToArray();
            var itemValues          = new Dictionary<String, String>(StringComparer.Ordinal);

            foreach (var refType in ItemRefTypes)
            {

                var named = itemIdentifications.Where(identification => HasRefType(identification, refType)).ToArray();

                if (named.Length > 1)
                {
                    ErrorResponse = $"The XML calibration certificate '{id}' names the reference type '{refType}' more than once!";
                    return false;
                }

                if (named.Length == 1)
                    itemValues[refType] = named[0].Element(dcc + "value")?.Value ?? "";

            }

            var chargingStationId  = itemValues.GetValueOrDefault("wwcp_chargingStationId");
            var energyMeterId      = itemValues.GetValueOrDefault("wwcp_energyMeterId");

            if ((chargingStationId is null) == (energyMeterId is null))
            {
                ErrorResponse = $"The XML calibration certificate '{id}' must name its item by exactly one of 'wwcp_energyMeterId' and 'wwcp_chargingStationId'!";
                return false;
            }

            var itemJSON = new JObject(
                               new JProperty(QIDigitalItem.PropertyKeys.Type, chargingStationId is not null ? QIDigitalItem.ChargingStationType : QIDigitalItem.EnergyMeterType),
                               new JProperty(QIDigitalItem.PropertyKeys.Id,   chargingStationId ?? energyMeterId)
                           );

            foreach (var (refType, property) in new[] { ("wwcp_manufacturerId",   QIDigitalItem.PropertyKeys.ManufacturerId),
                                                        ("wwcp_modelId",          QIDigitalItem.PropertyKeys.ModelId),
                                                        ("wwcp_serialNumber",     QIDigitalItem.PropertyKeys.SerialNumber),
                                                        ("wwcp_hardwareRevision", QIDigitalItem.PropertyKeys.HardwareRevision),
                                                        ("wwcp_firmwareVersion",  QIDigitalItem.PropertyKeys.FirmwareVersion) })
            {
                if (itemValues.TryGetValue(refType, out var value))
                    itemJSON.Add(property, value);
            }

            if (!QIDigitalItem.TryParse(itemJSON, out var item, out ErrorResponse))
                return false;

            #endregion

            #region 8. Its issue date

            if (coreData?.Element(dcc + "issueDate") is not XElement issueDateElement)
            {
                ErrorResponse = $"The XML calibration certificate '{id}' must give its issue date!";
                return false;
            }

            if (!TryParseDate(issueDateElement.Value, out var issueDate))
            {
                ErrorResponse = $"The issue date of the XML calibration certificate '{id}' must be written as yyyy-MM-dd!";
                return false;
            }

            var endPerformanceDate = coreData.Element(dcc + "endPerformanceDate")?.Value ?? "";

            if (CompareDates(issueDateElement.Value, endPerformanceDate) < 0)
            {
                ErrorResponse = $"The issue date of the XML calibration certificate '{id}' must not be before its end performance date!";
                return false;
            }

            #endregion

            #region 9. When it is due for recalibration

            var dueStatements = (administrativeData?.Element(dcc + "statements")?.Elements(dcc + "statement") ?? []).
                                    Where(statement => HasRefType(statement, RecalibrationDueRefType)).
                                    ToArray();

            DateOnly? recalibrationDue = null;

            if (dueStatements.Length > 1)
            {
                ErrorResponse = $"The XML calibration certificate '{id}' names more than one recalibration due date!";
                return false;
            }

            if (dueStatements.Length == 1)
            {

                if (dueStatements[0].Element(dcc + "date") is not XElement dueDateElement)
                {
                    ErrorResponse = $"The recalibration due statement of the XML calibration certificate '{id}' must give its date!";
                    return false;
                }

                if (!TryParseDate(dueDateElement.Value, out var dueDate))
                {
                    ErrorResponse = $"The recalibration due date of the XML calibration certificate '{id}' must be written as yyyy-MM-dd!";
                    return false;
                }

                if (CompareDates(dueDateElement.Value, endPerformanceDate) <= 0)
                {
                    ErrorResponse = $"The recalibration due date of the XML calibration certificate '{id}' must be after its end performance date!";
                    return false;
                }

                recalibrationDue = dueDate;

            }

            #endregion

            #region 10. Its signatures

            var signatureElements = root.Elements(ds + "Signature").ToArray();

            if (signatureElements.Length is < 1 or > 2 ||
                root.Descendants(ds + "Signature").Count() != signatureElements.Length)
            {
                ErrorResponse = $"The XML calibration certificate '{id}' must be signed by one or two signatures of its root element!";
                return false;
            }

            var signatures = new List<PTBCalibrationCertificateSignature>();

            for (var index = 0; index < signatureElements.Length; index++)
            {

                var number    = index + 1;
                var signature = signatureElements[index];

                // Its key: exactly one DER encoded key value or one RSA key value, and nothing else.
                if (!TryPublicKeyOf(signature, out var publicKey))
                {
                    ErrorResponse = $"The signature {number} of the XML calibration certificate '{id}' must give exactly one DER encoded key value or RSA key value and no other key information!";
                    return false;
                }

                // Its method: one of the table.
                var signedInfo       = signature.Element(ds + "SignedInfo");
                var signatureMethod  = signedInfo?.Element(ds + "SignatureMethod")?.Attribute("Algorithm")?.Value ?? "";

                if (!SignatureMethods.TryGetValue(signatureMethod, out var method))
                {
                    ErrorResponse = $"The signature method '{signatureMethod}' of the signature {number} of the XML calibration certificate '{id}' is not supported!";
                    return false;
                }

                // Its form: the whole document by one reference in exclusive canonicalization, as DCC.NET and DCC.TS write it.
                if (!SignsTheWholeDocument(signedInfo!, method.DigestMethod, signatureElements.Length))
                {
                    ErrorResponse = $"The signature {number} of the XML calibration certificate '{id}' must sign the whole document by one reference in exclusive canonicalization!";
                    return false;
                }

                signatures.Add(new PTBCalibrationCertificateSignature(number, signatureMethod, [ .. publicKey ]));

            }

            #endregion

            #region Its conformities

            var conformities = new List<String>();

            foreach (var element in root.Descendants())
            {

                if (element.Name == dcc + "conformity")
                    conformities.Add(element.Value.Trim(XMLWhiteSpace));

                else if (element.Name == dcc + "conformityXMLList")
                    conformities.AddRange(element.Value.Split(XMLWhiteSpace, StringSplitOptions.RemoveEmptyEntries));

            }

            #endregion

            Certificate    = new PTBCalibrationCertificate(Text,
                                                           digest,
                                                           id,
                                                           calibrationLaboratoryId,
                                                           administrativeData?.Element(dcc + "calibrationLaboratory")?.Element(dcc + "calibrationLaboratoryCode")?.Value,
                                                           item,
                                                           issueDate,
                                                           recalibrationDue,
                                                           signatures,
                                                           conformities);

            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region TryVerify(RoamingNetwork, out ErrorResponse, At = null, RequireAccreditation = true)

        /// <summary>
        /// Verify this certificate against the given roaming network (concepts/QIDigital.md 3.4, steps 11 to 14).
        /// </summary>
        /// <param name="RoamingNetwork">The roaming network.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When the keys must be valid as well, if anything.</param>
        /// <param name="RequireAccreditation">Whether the laboratory must name an accreditation for its item, valid on its whole issue date.</param>
        public Boolean TryVerify(RoamingNetwork                    RoamingNetwork,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At                     = null,
                                 Boolean                           RequireAccreditation   = true)

            => TryVerify(RoamingNetwork, out _, out ErrorResponse, At, RequireAccreditation);


        /// <summary>
        /// Verify this certificate against the given roaming network (concepts/QIDigital.md 3.4, steps 11 to 14).
        /// </summary>
        /// <param name="RoamingNetwork">The roaming network.</param>
        /// <param name="SigningKeys">The signing keys of its laboratory its signatures were made by, in their order.</param>
        /// <param name="ErrorResponse">An optional error response.</param>
        /// <param name="At">When the keys must be valid as well, if anything.</param>
        /// <param name="RequireAccreditation">Whether the laboratory must name an accreditation for its item, valid on its whole issue date.</param>
        public Boolean TryVerify(RoamingNetwork                    RoamingNetwork,
                                 out ImmutableArray<POIPublicKey>  SigningKeys,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At                     = null,
                                 Boolean                           RequireAccreditation   = true)
        {

            SigningKeys = [];

            if (!RoamingNetwork.TryGetCalibrationLaboratoryById(CalibrationLaboratoryId, out var laboratory))
            {
                ErrorResponse = NotOfTheNetwork(RoamingNetwork.Id.ToString());
                return false;
            }

            return TryVerifyWith(laboratory, out SigningKeys, out ErrorResponse, At, RequireAccreditation) &&
                   Item.TryVerify(RoamingNetwork, out ErrorResponse);

        }

        #endregion

        #region TryVerify(Station, out ErrorResponse, At = null, RequireAccreditation = true)

        /// <summary>
        /// Verify this certificate against the attested calibration laboratory and runtime station or meter of a verified
        /// charging station proof, which gives the laboratory when it was asked for (calibrationLaboratoryIds).
        /// </summary>
        public Boolean TryVerify(VerifiedChargingStation           Station,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At                     = null,
                                 Boolean                           RequireAccreditation   = true)

            => TryVerify(Station, out _, out ErrorResponse, At, RequireAccreditation);


        /// <summary>
        /// Verify this certificate against the attested calibration laboratory and runtime station or meter of a verified
        /// charging station proof, which gives the laboratory when it was asked for (calibrationLaboratoryIds).
        /// </summary>
        public Boolean TryVerify(VerifiedChargingStation           Station,
                                 out ImmutableArray<POIPublicKey>  SigningKeys,
                                 [NotNullWhen(false)] out String?  ErrorResponse,
                                 DateTimeOffset?                   At                     = null,
                                 Boolean                           RequireAccreditation   = true)
        {

            SigningKeys = [];

            if (!VerifiedQIDigitalBundle.TryGetLaboratory(Station, CalibrationLaboratoryId, out var laboratory, out var laboratoryError))
            {
                ErrorResponse = laboratoryError ?? NotOfTheNetwork(Station.RoamingNetworkId.ToString());
                return false;
            }

            return TryVerifyWith(laboratory, out SigningKeys, out ErrorResponse, At, RequireAccreditation) &&
                   Item.TryVerify(Station, out ErrorResponse);

        }

        #endregion

        #region (private) TryVerifyWith(Laboratory, out SigningKeys, out ErrorResponse, At, RequireAccreditation)

        /// <summary>
        /// Steps 12 and 13 of concepts/QIDigital.md 3.4: its signatures with the signing keys of its laboratory, then its
        /// accreditation and its code.
        /// </summary>
        private Boolean TryVerifyWith(CalibrationLaboratory             Laboratory,
                                      out ImmutableArray<POIPublicKey>  SigningKeys,
                                      [NotNullWhen(false)] out String?  ErrorResponse,
                                      DateTimeOffset?                   At,
                                      Boolean                           RequireAccreditation)
        {

            SigningKeys = [];

            var keys                = new List<POIPublicKey>();
            var issueDateText       = IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            foreach (var signature in Signatures)
            {

                // Its public key, byte for byte one of a signing key of the laboratory.
                var key = Laboratory.SigningKeys.FirstOrDefault(signingKey => SubjectPublicKeyInfoOf(signingKey) is Byte[] spki &&
                                                                              spki.AsSpan().SequenceEqual(signature.PublicKey.AsSpan()));

                if (key is null)
                {
                    ErrorResponse = $"The public key of the signature {signature.Number} of {DocumentText} is no signing key of the calibration laboratory '{CalibrationLaboratoryId}'!";
                    return false;
                }

                if (keys.Any(earlier => earlier.Id == key.Id))
                {
                    ErrorResponse = $"The signatures of {DocumentText} must be made by two different keys!";
                    return false;
                }

                // Its method, the one of the table for that key.
                if (!Fits(signature.SignatureMethod, key))
                {
                    ErrorResponse = $"The signature method '{signature.SignatureMethod}' of the signature {signature.Number} of {DocumentText} does not fit the key '{key.Id}'!";
                    return false;
                }

                // Valid on the whole issue date, and at the given time.
                if (!key.IsValidAt(SignedAt) || !key.IsValidAt(IssueDateEnd))
                {
                    ErrorResponse = $"The signing key '{key.Id}' of the calibration laboratory '{CalibrationLaboratoryId}' is not valid on the whole issue date {issueDateText} of {DocumentText}!";
                    return false;
                }

                if (At.HasValue && !key.IsValidAt(At.Value))
                {
                    ErrorResponse = $"The signing key '{key.Id}' of the calibration laboratory '{CalibrationLaboratoryId}' is not valid at {At.Value.ToISO8601()}!";
                    return false;
                }

                // May sign calibration certificates.
                if (!key.MaySign(POIKeyUsages.CalibrationCertificates))
                {
                    ErrorResponse = $"The signing key '{key.Id}' of the calibration laboratory '{CalibrationLaboratoryId}' may not sign '{POIKeyUsages.CalibrationCertificates}', only {String.Join(", ", key.Usages.Select(usage => $"'{usage}'"))}!";
                    return false;
                }

                // The signature itself, with this key of the network and with no other.
                if (!VerifiesWith(signature, key))
                {
                    ErrorResponse = $"The signature {signature.Number} of {DocumentText} is invalid!";
                    return false;
                }

                keys.Add(key);

            }

            // Its accreditation and its code, valid on the whole issue date.
            var forItem = Item.Type == QIDigitalItem.ChargingStationType ? "a charging station" : "an energy meter";

            if (CalibrationLaboratoryCode is not null &&
                !Laboratory.TryGetAccreditationOnDay(Item.Type, IssueDate, out _, CalibrationLaboratoryCode))
            {
                ErrorResponse = $"The calibration laboratory code '{CalibrationLaboratoryCode}' of {DocumentText} is no accreditation of the calibration laboratory '{CalibrationLaboratoryId}' for {forItem} valid on {issueDateText}!";
                return false;
            }

            if (RequireAccreditation &&
                !Laboratory.TryGetAccreditationOnDay(Item.Type, IssueDate, out _))
            {
                ErrorResponse = $"The calibration laboratory '{CalibrationLaboratoryId}' names no accreditation for {forItem} valid on {issueDateText}!";
                return false;
            }

            SigningKeys    = [ .. keys ];
            ErrorResponse  = null;
            return true;

        }

        #endregion


        #region (private static) TryPublicKeyOf(Signature, out PublicKey)

        /// <summary>
        /// The public key the given ds:Signature gives (concepts/QIDigital.md 3.4, step 10): its ds:KeyInfo holds exactly
        /// one dsig11:DEREncodedKeyValue, non-empty Base64, whose bytes are its key; or exactly one ds:KeyValue holding
        /// exactly one ds:RSAKeyValue of a ds:Modulus and a ds:Exponent, in this order, each non-empty Base64 of a positive
        /// number, whose key is the DER of their SubjectPublicKeyInfo, as SubjectPublicKeyInfoOf writes an RSA key.
        /// </summary>
        private static Boolean TryPublicKeyOf(XElement    Signature,
                                              out Byte[]  PublicKey)
        {

            PublicKey = [];

            var keyInfoChildren = Signature.Element(ds + "KeyInfo")?.Elements().ToArray() ?? [];

            if (keyInfoChildren.Length != 1)
                return false;

            if (keyInfoChildren[0].Name == dsig11 + "DEREncodedKeyValue")
                return TryBase64(keyInfoChildren[0].Value, out PublicKey);

            if (keyInfoChildren[0].Name != ds + "KeyValue")
                return false;

            var keyValueChildren = keyInfoChildren[0].Elements().ToArray();

            if (keyValueChildren.Length != 1 || keyValueChildren[0].Name != ds + "RSAKeyValue")
                return false;

            var rsaChildren = keyValueChildren[0].Elements().ToArray();

            if (rsaChildren.Length          != 2                  ||
                rsaChildren[0].Name         != ds + "Modulus"     ||
                rsaChildren[1].Name         != ds + "Exponent"    ||
                !TryBase64(rsaChildren[0].Value, out var modulus) ||
                !TryBase64(rsaChildren[1].Value, out var exponent))
                return false;

            return RSASubjectPublicKeyInfo(modulus, exponent) is Byte[] spki &&
                   (PublicKey = spki).Length > 0;

        }

        #endregion

        #region (private static) RSASubjectPublicKeyInfo(Modulus, Exponent)

        /// <summary>
        /// The DER of the SubjectPublicKeyInfo of the RSA key of the given modulus and exponent, unsigned big-endian numbers
        /// with or without leading zero bytes: rsaEncryption (1.2.840.113549.1.1.1) with NULL parameters and the RSAPublicKey
        /// of RFC 8017, both numbers in their shortest form; null when either is zero.
        /// </summary>
        private static Byte[]? RSASubjectPublicKeyInfo(Byte[]  Modulus,
                                                       Byte[]  Exponent)
        {

            static Byte[] Shortest(Byte[] Number)
                => [ .. Number.SkipWhile(octet => octet == 0) ];

            var modulus   = Shortest(Modulus);
            var exponent  = Shortest(Exponent);

            if (modulus.Length == 0 || exponent.Length == 0)
                return null;

            var rsaPublicKey = new AsnWriter(AsnEncodingRules.DER);

            using (rsaPublicKey.PushSequence())
            {
                rsaPublicKey.WriteIntegerUnsigned(modulus);
                rsaPublicKey.WriteIntegerUnsigned(exponent);
            }

            var writer = new AsnWriter(AsnEncodingRules.DER);

            using (writer.PushSequence())
            {

                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("1.2.840.113549.1.1.1");
                    writer.WriteNull();
                }

                writer.WriteBitString(rsaPublicKey.Encode());

            }

            return writer.Encode();

        }

        #endregion

        #region (private static) RSAModulusBits(Modulus)

        /// <summary>
        /// The width in bits of the given RSA modulus, an unsigned big-endian number.
        /// </summary>
        private static Int32 RSAModulusBits(Byte[] Modulus)
        {

            var modulus = Modulus.SkipWhile(octet => octet == 0).ToArray();

            return modulus.Length == 0
                       ? 0
                       : (modulus.Length - 1) * 8 + (8 - System.Numerics.BitOperations.LeadingZeroCount((UInt32) modulus[0]) + 24);

        }

        #endregion

        #region (static) SubjectPublicKeyInfoOf(Key)

        /// <summary>
        /// The DER of the SubjectPublicKeyInfo of the given signing key, as an XML calibration certificate embeds it
        /// (concepts/QIDigital.md 3.4): of an EC2 key of P-256, P-384 or P-521 as RFC 5480 says, of an AKP key of ML-DSA-44,
        /// ML-DSA-65, ML-DSA-87 or ML-DSA-44-Ed25519 by its OID and its public key, of an RSA key as RFC 8017 says, by
        /// rsaEncryption with NULL parameters; null for any other key.
        /// </summary>
        public static Byte[]? SubjectPublicKeyInfoOf(POIPublicKey Key)
        {

            var coseKey = Key.Key;

            if (coseKey.KeyType == COSEKeyType.EC2)
            {

                var (curveOID, length) = coseKey.Curve?.Name switch {
                    "P-256" => ("1.2.840.10045.3.1.7", 32),
                    "P-384" => ("1.3.132.0.34",        48),
                    "P-521" => ("1.3.132.0.35",        66),
                    _       => (null,                   0)
                };

                if (curveOID is null || coseKey.X?.Length != length || coseKey.Y?.Length != length)
                    return null;

                var writer = new AsnWriter(AsnEncodingRules.DER);

                using (writer.PushSequence())
                {

                    using (writer.PushSequence())
                    {
                        writer.WriteObjectIdentifier("1.2.840.10045.2.1");
                        writer.WriteObjectIdentifier(curveOID);
                    }

                    writer.WriteBitString([ 0x04, .. coseKey.X, .. coseKey.Y ]);

                }

                return writer.Encode();

            }

            if (coseKey.KeyType == COSEKeyType.RSA && coseKey.N is Byte[] n && coseKey.E is Byte[] e)
                return RSASubjectPublicKeyInfo(n, e);

            if (coseKey.KeyType == COSEKeyType.AKP && coseKey.Pub is Byte[] pub)
            {

                var oid = coseKey.Algorithm?.Name switch {
                    "ML-DSA-44"          => "2.16.840.1.101.3.4.3.17",
                    "ML-DSA-65"          => "2.16.840.1.101.3.4.3.18",
                    "ML-DSA-87"          => "2.16.840.1.101.3.4.3.19",
                    "ML-DSA-44-Ed25519"  => "1.3.6.1.5.5.7.6.39",
                    _                    => null
                };

                if (oid is null)
                    return null;

                var writer = new AsnWriter(AsnEncodingRules.DER);

                using (writer.PushSequence())
                {

                    using (writer.PushSequence())
                        writer.WriteObjectIdentifier(oid);

                    writer.WriteBitString(pub);

                }

                return writer.Encode();

            }

            return null;

        }

        #endregion

        #region (private) VerifiesWith(Signature, Key)

        /// <summary>
        /// Whether the given signature verifies with the given signing key of the network alone, by DCC.NET: the digest of
        /// its reference over the canonical document without its signatures, then its value over its canonical SignedInfo.
        /// </summary>
        private Boolean VerifiesWith(PTBCalibrationCertificateSignature  Signature,
                                     POIPublicKey                        Key)
        {

            try
            {

                if (SubjectPublicKeyInfoOf(Key) is not Byte[] spki)
                    return false;

                using var platformKey      = PlatformKeyOf(Key, spki);

                if (platformKey is null)
                    return false;

                using var verificationKey  = platformKey switch {
                                                 ECDsa           ecdsa      => DCCVerificationKey.FromECDsa         (ecdsa),
                                                 RSA             rsa        => DCCVerificationKey.FromRSA           (rsa),
                                                 MLDsa           mlDsa      => DCCVerificationKey.FromMLDsa         (mlDsa),
                                                 _                          => DCCVerificationKey.FromCompositeMLDsa((CompositeMLDsa) platformKey)
                                             };

                var result = DCCXmlSignature.Verify(Text, [ verificationKey ], validateSchema: false);

                return result.Signatures.FirstOrDefault(info => info.Index == Signature.Number - 1) is DCCSingleSignatureInfo info &&
                       info.IsValid;

            }
            catch
            {
                return false;
            }

        }

        /// <summary>
        /// The .NET key of the given signing key, read from its SubjectPublicKeyInfo: an ECDsa, an RSA, an MLDsa or a
        /// CompositeMLDsa key, which DCC.NET verifies by.
        /// </summary>
        private static IDisposable? PlatformKeyOf(POIPublicKey  Key,
                                                  Byte[]        SubjectPublicKeyInfo)
        {

            if (Key.Key.KeyType == COSEKeyType.EC2)
            {
                var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(SubjectPublicKeyInfo, out _);
                return ecdsa;
            }

            if (Key.Key.KeyType == COSEKeyType.RSA)
            {
                var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(SubjectPublicKeyInfo, out _);
                return rsa;
            }

            return Key.Key.Algorithm?.Name switch {
                "ML-DSA-44" or "ML-DSA-65" or "ML-DSA-87"  => MLDsa.         ImportSubjectPublicKeyInfo(SubjectPublicKeyInfo),
                "ML-DSA-44-Ed25519"                        => CompositeMLDsa.ImportSubjectPublicKeyInfo(SubjectPublicKeyInfo),
                _                                          => null
            };

        }

        #endregion

        #region (private static) Fits(SignatureMethod, Key)

        /// <summary>
        /// Whether the given signature method is the one of the table for the given key; an RSA key only of at least 2048
        /// bits.
        /// </summary>
        private static Boolean Fits(String        SignatureMethod,
                                    POIPublicKey  Key)
        {

            if (!SignatureMethods.TryGetValue(SignatureMethod, out var method))
                return false;

            var coseKey    = Key.Key;
            var algorithm  = coseKey.Algorithm?.Name;

            return method.KeyType switch {

                COSEKeyKind.EC2  => coseKey.KeyType == COSEKeyType.EC2 &&
                                    coseKey.Curve?.Name == method.Curve &&
                                    (algorithm is null || method.Algorithms.Contains(algorithm)),

                COSEKeyKind.RSA  => coseKey.KeyType == COSEKeyType.RSA &&
                                    coseKey.N is Byte[] modulus &&
                                    RSAModulusBits(modulus) >= 2048 &&
                                    (algorithm is null || method.Algorithms.Contains(algorithm)),

                _                => coseKey.KeyType == COSEKeyType.AKP &&
                                    algorithm is not null &&
                                    method.Algorithms.Contains(algorithm)

            };

        }

        #endregion

        #region (private static) SignsTheWholeDocument(SignedInfo, DigestMethod, SignatureCount)

        /// <summary>
        /// Whether the given ds:SignedInfo is of the form DCC.NET and DCC.TS write (concepts/QIDigital.md 3.4, step 10):
        /// exclusive canonicalization, its method, and one reference to the whole document, transformed by the enveloped
        /// signature transform (a single signature only) or by subtracting /*/ds:Signature, then canonicalized exclusively,
        /// digested by the given method; and nothing else.
        /// </summary>
        private static Boolean SignsTheWholeDocument(XElement  SignedInfo,
                                                     String    DigestMethod,
                                                     Int32     SignatureCount)
        {

            var parts = SignedInfo.Elements().ToArray();

            if (parts.Length != 3 ||
                parts[0].Name != ds + "CanonicalizationMethod" || parts[0].Attribute("Algorithm")?.Value != ExclusiveC14NURI || parts[0].HasElements ||
                parts[1].Name != ds + "SignatureMethod"        || parts[1].HasElements || parts[1].Value.Trim(XMLWhiteSpace).Length > 0 ||
                parts[2].Name != ds + "Reference")
            {
                return false;
            }

            var reference = parts[2];

            if (reference.Attribute("URI")?.Value != "")
                return false;

            var referenceParts = reference.Elements().ToArray();

            if (referenceParts.Length != 3 ||
                referenceParts[0].Name != ds + "Transforms"   ||
                referenceParts[1].Name != ds + "DigestMethod" || referenceParts[1].Attribute("Algorithm")?.Value != DigestMethod || referenceParts[1].HasElements ||
                referenceParts[2].Name != ds + "DigestValue")
            {
                return false;
            }

            var transforms = referenceParts[0].Elements().ToArray();

            if (transforms.Length != 2 ||
                transforms.Any(transform => transform.Name != ds + "Transform"))
            {
                return false;
            }

            // First: the enveloped signature transform of a single signature, or subtracting all signatures of the root.
            var first = transforms[0];

            switch (first.Attribute("Algorithm")?.Value)
            {

                case EnvelopedSignatureURI:
                    if (SignatureCount != 1 || first.HasElements)
                        return false;
                    break;

                case XPathFilter2URI:
                    var xpaths = first.Elements().ToArray();
                    if (xpaths.Length != 1 ||
                        xpaths[0].Name != xf2 + "XPath" ||
                        xpaths[0].Attribute("Filter")?.Value != "subtract" ||
                        xpaths[0].HasElements ||
                        xpaths[0].Value.Trim(XMLWhiteSpace) != "/*/ds:Signature" ||
                        xpaths[0].GetNamespaceOfPrefix("ds")?.NamespaceName != XMLDSigNamespaceURI)
                    {
                        return false;
                    }
                    break;

                default:
                    return false;

            }

            // Then: exclusive canonicalization without inclusive namespaces.
            var second = transforms[1];

            return second.Attribute("Algorithm")?.Value == ExclusiveC14NURI &&
                   !second.HasElements;

        }

        #endregion

        #region (private static) HasRefType(Element, Token)

        /// <summary>
        /// Whether the refType of the given element, a list of tokens separated by XML white space, contains the given token.
        /// </summary>
        private static Boolean HasRefType(XElement  Element,
                                          String    Token)

            => (Element.Attribute("refType")?.Value ?? "").
                   Split(XMLWhiteSpace, StringSplitOptions.RemoveEmptyEntries).
                   Contains(Token, StringComparer.Ordinal);

        #endregion

        #region (private static) TryBase64(Text, out Bytes)

        /// <summary>
        /// The bytes of the given Base64 text, without XML white space, unless it is empty or no Base64.
        /// </summary>
        private static Boolean TryBase64(String      Text,
                                         out Byte[]  Bytes)
        {

            Bytes = [];

            var base64 = String.Concat(Text.Where(character => !XMLWhiteSpace.Contains(character)));

            if (base64.Length == 0)
                return false;

            try
            {
                Bytes = Convert.FromBase64String(base64);
                return Bytes.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }

        }

        #endregion

        #region (private static) TryParseDate(Text, out Date)

        /// <summary>
        /// A date written as yyyy-MM-dd, without a time zone.
        /// </summary>
        private static Boolean TryParseDate(String        Text,
                                            out DateOnly  Date)
        {

            Date = default;

            return DateWritten.IsMatch(Text) &&
                   DateOnly.TryParseExact(Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out Date);

        }

        #endregion

        #region (private static) CompareDates(Text1, Text2)

        /// <summary>
        /// Compare two xs:date texts by their dates, a time zone left aside: negative when the first is before the second.
        /// A text that is no date counts as before every date.
        /// </summary>
        private static Int32 CompareDates(String  Text1,
                                          String  Text2)
        {

            static (Int32 Sign, Decimal Year, Int32 Month, Int32 Day)? Of(String Text)
            {

                var match = DatePart.Match(Text.Trim(XMLWhiteSpace));

                if (!match.Success)
                    return null;

                return (match.Groups[1].Value == "-" ? -1 : 1,
                        Decimal.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                        Int32.  Parse(match.Groups[3].Value, CultureInfo.InvariantCulture),
                        Int32.  Parse(match.Groups[4].Value, CultureInfo.InvariantCulture));

            }

            var date1 = Of(Text1);
            var date2 = Of(Text2);

            if (date1 is null || date2 is null)
                return (date1 is null ? 0 : 1) - (date2 is null ? 0 : 1);

            var year1 = date1.Value.Sign * date1.Value.Year;
            var year2 = date2.Value.Sign * date2.Value.Year;

            return year1 != year2
                       ? year1.CompareTo(year2)
                       : date1.Value.Month != date2.Value.Month
                             ? date1.Value.Month.CompareTo(date2.Value.Month)
                             : date1.Value.Day.  CompareTo(date2.Value.Day);

        }

        #endregion

        #region (private) NotOfTheNetwork(RoamingNetworkId)

        private String NotOfTheNetwork(String RoamingNetworkId)

            => $"The calibration laboratory '{CalibrationLaboratoryId}' of {DocumentText} is not one of the roaming network '{RoamingNetworkId}'!";

        #endregion


        #region (override) ToString()

        /// <inheritdoc/>
        public override String ToString()

            => $"{DocumentText}, issued {IssueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} by {IssuerText}";

        #endregion

    }

}
