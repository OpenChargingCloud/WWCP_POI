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

using Newtonsoft.Json.Linq;

using org.GraphDefined.Vanaheimr.Illias;

#endregion

namespace cloud.charging.open.protocols.WWCP.POI
{

    /// <summary>
    /// The kind of a QI-Digital metrological document (SPECIFICATION.md, section 14.10; concepts/QIDigital.md).
    /// </summary>
    public enum QIDigitalDocumentKind
    {
        CertificateOfConformity,
        DeclarationOfConformity,
        CalibrationCertificate,
        PTBCalibrationCertificate
    }


    public static class QIDigitalDocumentKindExtensions
    {

        public static String ToText(this QIDigitalDocumentKind Kind)

            => Kind switch {
                   QIDigitalDocumentKind.CertificateOfConformity => "certificateOfConformity",
                   QIDigitalDocumentKind.DeclarationOfConformity => "declarationOfConformity",
                   QIDigitalDocumentKind.CalibrationCertificate     => "calibrationCertificate",
                   QIDigitalDocumentKind.PTBCalibrationCertificate  => "ptbCalibrationCertificate",
                   _                                             => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, null)
               };

    }


    /// <summary>
    /// What roaming-network authority anchored a verified QI-Digital bundle.
    /// </summary>
    public enum QIDigitalTrustSource
    {
        RoamingNetwork,
        StationProof
    }


    public static class QIDigitalTrustSourceExtensions
    {

        public static String ToText(this QIDigitalTrustSource Source)

            => Source switch {
                   QIDigitalTrustSource.RoamingNetwork => "roaming-network",
                   QIDigitalTrustSource.StationProof   => "station-proof",
                   _                                   => throw new ArgumentOutOfRangeException(nameof(Source), Source, null)
               };

    }


    /// <summary>
    /// Overall metrological completeness achieved by a verified QI-Digital bundle (concepts/QIDigital.md, section 5).
    /// </summary>
    public enum QIDigitalComplianceLevel
    {
        FullMetrologicalChain,
        ConformityAssessed,
        Calibrated,
        Partial
    }


    public static class QIDigitalComplianceLevelExtensions
    {

        public static String ToText(this QIDigitalComplianceLevel Level)

            => Level switch {
                   QIDigitalComplianceLevel.FullMetrologicalChain => "full-metrological-chain",
                   QIDigitalComplianceLevel.ConformityAssessed    => "conformity-assessed",
                   QIDigitalComplianceLevel.Calibrated            => "calibrated",
                   QIDigitalComplianceLevel.Partial               => "partial",
                   _                                              => throw new ArgumentOutOfRangeException(nameof(Level), Level, null)
               };

    }


    /// <summary>
    /// Summary of one verified QI-Digital document in input order, the JSON documents first, then the XML ones. Of an XML
    /// calibration certificate of the PTB: the key of its first signature, as algorithm the ds:SignatureMethod of that
    /// signature, the keys of all its signatures, and its issue date at 00:00:00.000Z as time of signing.
    /// </summary>
    public sealed record VerifiedQIDigitalDocumentEntry(QIDigitalDocumentKind   Kind,
                                                        String                  Id,
                                                        String                  Digest,
                                                        String                  IssuerId,
                                                        String                  KeyId,
                                                        String                  Algorithm,
                                                        DateTimeOffset          SignedAt,
                                                        DateTimeOffset?         ValidUntil,
                                                        ImmutableArray<String>  KeyIds);


    /// <summary>
    /// Policy options for verifying a QI-Digital metrological document bundle (SPECIFICATION.md, section 14.10).
    /// </summary>
    public sealed record QIDigitalBundlePolicy(Boolean                               RequireTypeExamination                   = false,
                                               Boolean                               RequireQualitySystemApproval             = false,
                                               Boolean                               RequireDeclarationOfConformity           = false,
                                               Boolean                               RequireCalibrationCertificate            = false,
                                               Boolean                               RequireCompleteDeclarationCertificates   = true,
                                               Boolean                               RequirePassingCalibration                = true,
                                               Boolean                               RequireAccreditedCalibration             = true,
                                               Boolean                               RequireNotDueForRecalibration            = true,
                                               Func<String, DateTimeOffset, Boolean>? IsRevoked                               = null);


    /// <summary>
    /// A verified bundle of QI-Digital metrological documents checked against a RoamingNetwork or an RNO-attested
    /// ChargingStationProof (SPECIFICATION.md, section 14.10; concepts/QIDigital.md).
    /// </summary>
    public sealed class VerifiedQIDigitalBundle
    {

        #region Properties

        public RoamingNetwork_Id                                   RoamingNetworkId          { get; }
        public QIDigitalTrustSource                                TrustSource               { get; }
        public DateTimeOffset                                      At                        { get; }
        public DateTimeOffset?                                     ValidUntil                { get; }
        public QIDigitalItem?                                      TargetItem                { get; }
        public QIDigitalComplianceLevel                            ComplianceLevel           { get; }
        public ImmutableArray<DigitalCertificateOfConformity>      CertificatesOfConformity  { get; }
        public ImmutableArray<DigitalDeclarationOfConformity>      DeclarationsOfConformity  { get; }
        public ImmutableArray<DigitalCalibrationCertificate>       CalibrationCertificates   { get; }
        public ImmutableArray<PTBCalibrationCertificate>           PTBCalibrationCertificates { get; }
        public ImmutableArray<VerifiedQIDigitalDocumentEntry>      Documents                 { get; }

        #endregion

        #region (private) Constructor(s)

        private VerifiedQIDigitalBundle(RoamingNetwork_Id                               RoamingNetworkId,
                                        QIDigitalTrustSource                            TrustSource,
                                        DateTimeOffset                                  At,
                                        DateTimeOffset?                                 ValidUntil,
                                        QIDigitalItem?                                  TargetItem,
                                        QIDigitalComplianceLevel                        ComplianceLevel,
                                        IEnumerable<DigitalCertificateOfConformity>     CertificatesOfConformity,
                                        IEnumerable<DigitalDeclarationOfConformity>     DeclarationsOfConformity,
                                        IEnumerable<DigitalCalibrationCertificate>      CalibrationCertificates,
                                        IEnumerable<PTBCalibrationCertificate>          PTBCalibrationCertificates,
                                        IEnumerable<VerifiedQIDigitalDocumentEntry>     Documents)
        {

            this.RoamingNetworkId          = RoamingNetworkId;
            this.TrustSource               = TrustSource;
            this.At                        = At;
            this.ValidUntil                = ValidUntil;
            this.TargetItem                = TargetItem;
            this.ComplianceLevel           = ComplianceLevel;
            this.CertificatesOfConformity  = [.. CertificatesOfConformity];
            this.DeclarationsOfConformity  = [.. DeclarationsOfConformity];
            this.CalibrationCertificates   = [.. CalibrationCertificates];
            this.PTBCalibrationCertificates = [.. PTBCalibrationCertificates];
            this.Documents                 = [.. Documents];

        }

        #endregion


        #region (static) RequiredConformityAssessmentBodyIds(Documents)

        /// <summary>
        /// Extract the sorted distinct ConformityAssessmentBody identifications referenced across the given QI-Digital JSON
        /// documents, for requesting `?conformityAssessmentBodyIds=` on charging station proofs (SPECIFICATION.md, 8.4 &amp; 14.10):
        /// those of certificates of conformity and of the notified bodies of declarations. A calibration laboratory is none
        /// (RequiredCalibrationLaboratoryIds).
        /// </summary>
        public static ImmutableArray<ConformityAssessmentBody_Id> RequiredConformityAssessmentBodyIds(IEnumerable<JObject> Documents)
        {

            var ids = new HashSet<ConformityAssessmentBody_Id>();

            foreach (var doc in Documents ?? [])
            {

                if (doc["conformityAssessmentBodyId"]?.Type == JTokenType.String &&
                    ConformityAssessmentBody_Id.TryParse(doc["conformityAssessmentBodyId"]!.Value<String>()!, out var dcocBodyId))
                {
                    ids.Add(dcocBodyId);
                }

                if (doc["notifiedBodies"] is JArray notifiedBodies)
                    foreach (var entry in notifiedBodies.OfType<JObject>())
                        if (entry["conformityAssessmentBodyId"]?.Type == JTokenType.String &&
                            ConformityAssessmentBody_Id.TryParse(entry["conformityAssessmentBodyId"]!.Value<String>()!, out var nbId))
                        {
                            ids.Add(nbId);
                        }

            }

            return [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];

        }

        #endregion

        #region (static) RequiredCalibrationLaboratoryIds(Documents)

        /// <summary>
        /// Extract the sorted distinct CalibrationLaboratory identifications referenced across the given QI-Digital JSON
        /// documents, by their calibrationLaboratoryId, for requesting `?calibrationLaboratoryIds=` on charging station
        /// proofs (SPECIFICATION.md, 8.4 &amp; 14.10; concepts/QIDigital.md 4).
        /// </summary>
        public static ImmutableArray<CalibrationLaboratory_Id> RequiredCalibrationLaboratoryIds(IEnumerable<JObject> Documents)

            => RequiredCalibrationLaboratoryIds(Documents, []);

        #endregion

        #region (static) RequiredCalibrationLaboratoryIds(Documents, XMLDocuments)

        /// <summary>
        /// Extract the sorted distinct CalibrationLaboratory identifications referenced across the given QI-Digital JSON
        /// documents, by their calibrationLaboratoryId, and the given XML calibration certificates of the PTB, by their
        /// wwcp_calibrationLaboratoryId (concepts/QIDigital.md 4); a certificate that cannot be read names none.
        /// </summary>
        public static ImmutableArray<CalibrationLaboratory_Id> RequiredCalibrationLaboratoryIds(IEnumerable<JObject>  Documents,
                                                                                               IEnumerable<String>   XMLDocuments)
        {

            var ids = new HashSet<CalibrationLaboratory_Id>();

            foreach (var doc in Documents ?? [])
                if (doc["calibrationLaboratoryId"]?.Type == JTokenType.String &&
                    CalibrationLaboratory_Id.TryParse(doc["calibrationLaboratoryId"]!.Value<String>()!, out var labId))
                {
                    ids.Add(labId);
                }

            foreach (var xml in XMLDocuments ?? [])
                if (PTBCalibrationCertificate.TryParse(xml, out var certificate, out _))
                    ids.Add(certificate.CalibrationLaboratoryId);

            return [.. ids.OrderBy(id => id.ToString(), StringComparer.Ordinal)];

        }

        #endregion

        #region (static) TryParseDocument(JSON, out Kind, out Certificate, out Declaration, out Calibration, out ErrorResponse)

        /// <summary>
        /// Parse one QI-Digital JSON document polymorphically by its `@context`.
        /// </summary>
        public static Boolean TryParseDocument(JObject                                  JSON,
                                               out QIDigitalDocumentKind                Kind,
                                               out DigitalCertificateOfConformity?      Certificate,
                                               out DigitalDeclarationOfConformity?      Declaration,
                                               out DigitalCalibrationCertificate?       Calibration,
                                               [NotNullWhen(false)] out String?         ErrorResponse)
        {

            Kind         = default;
            Certificate  = null;
            Declaration  = null;
            Calibration  = null;

            if (JSON is null)
            {
                ErrorResponse = "A QI-Digital document must be a JSON object!";
                return false;
            }

            var context = JSON["@context"]?.Type == JTokenType.String
                              ? JSON["@context"]!.Value<String>()
                              : null;

            if (context == DigitalCertificateOfConformity.JSONLDContext)
            {
                Kind = QIDigitalDocumentKind.CertificateOfConformity;
                return DigitalCertificateOfConformity.TryParse(JSON, out Certificate, out ErrorResponse);
            }

            if (context == DigitalDeclarationOfConformity.JSONLDContext)
            {
                Kind = QIDigitalDocumentKind.DeclarationOfConformity;
                return DigitalDeclarationOfConformity.TryParse(JSON, out Declaration, out ErrorResponse);
            }

            if (context == DigitalCalibrationCertificate.JSONLDContext)
            {
                Kind = QIDigitalDocumentKind.CalibrationCertificate;
                return DigitalCalibrationCertificate.TryParse(JSON, out Calibration, out ErrorResponse);
            }

            ErrorResponse = $"Unknown or missing QI-Digital JSON-LD context '{context ?? ""}'!";
            return false;

        }

        #endregion


        #region (static) TryVerify(RoamingNetwork, Documents, out Bundle, out ErrorResponse, At = null, ...)

        /// <summary>
        /// Verify a bundle of QI-Digital metrological documents against a full RoamingNetwork.
        /// </summary>
        public static Boolean TryVerify(RoamingNetwork                                      RoamingNetwork,
                                        IEnumerable<JObject>                                Documents,
                                        [NotNullWhen(true)]  out VerifiedQIDigitalBundle?   Bundle,
                                        [NotNullWhen(false)] out String?                    ErrorResponse,
                                        DateTimeOffset?                                     At                          = null,
                                        String?                                             ChargingStationOperatorId   = null,
                                        String?                                             ChargingStationId           = null,
                                        String?                                             EVSEId                      = null,
                                        MeasurementKeySource?                               MeterSource                 = null,
                                        String?                                             MeterId                     = null,
                                        QIDigitalBundlePolicy?                              Policy                      = null,
                                        IEnumerable<String>?                                XMLDocuments                = null)

            => TryVerifyCore(RoamingNetwork,
                             null,
                             Documents,
                             XMLDocuments,
                             out Bundle,
                             out ErrorResponse,
                             At ?? Timestamp.Now,
                             ChargingStationOperatorId,
                             ChargingStationId,
                             EVSEId,
                             MeterSource,
                             MeterId,
                             Policy ?? new QIDigitalBundlePolicy());

        #endregion

        #region (static) TryVerify(Station, Documents, out Bundle, out ErrorResponse, At = null, ...)

        /// <summary>
        /// Verify a bundle of QI-Digital metrological documents against an already-verified ChargingStationProof (`VerifiedChargingStation`).
        /// </summary>
        public static Boolean TryVerify(VerifiedChargingStation                             Station,
                                        IEnumerable<JObject>                                Documents,
                                        [NotNullWhen(true)]  out VerifiedQIDigitalBundle?   Bundle,
                                        [NotNullWhen(false)] out String?                    ErrorResponse,
                                        DateTimeOffset?                                     At                          = null,
                                        String?                                             ChargingStationId           = null,
                                        String?                                             EVSEId                      = null,
                                        MeasurementKeySource?                               MeterSource                 = null,
                                        String?                                             MeterId                     = null,
                                        QIDigitalBundlePolicy?                              Policy                      = null,
                                        IEnumerable<String>?                                XMLDocuments                = null)

            => TryVerifyCore(null,
                             Station,
                             Documents,
                             XMLDocuments,
                             out Bundle,
                             out ErrorResponse,
                             At ?? Station.Verification.VerifiedAt,
                             null,
                             ChargingStationId,
                             EVSEId,
                             MeterSource,
                             MeterId,
                             Policy ?? new QIDigitalBundlePolicy());

        #endregion

        #region (static) TryVerify(TrustAnchor, Proof, Documents, out Bundle, out ErrorResponse, At = null, ...)

        /// <summary>
        /// Verify an RNO-attested ChargingStationProof against a TrustAnchor and then verify a bundle of QI-Digital
        /// metrological documents against it.
        /// </summary>
        public static Boolean TryVerify(RoamingNetworkTrustAnchor                           TrustAnchor,
                                        RoamingNetworkProof                                 Proof,
                                        IEnumerable<JObject>                                Documents,
                                        [NotNullWhen(true)]  out VerifiedQIDigitalBundle?   Bundle,
                                        [NotNullWhen(false)] out String?                    ErrorResponse,
                                        DateTimeOffset?                                     At                          = null,
                                        String?                                             ChargingStationId           = null,
                                        String?                                             EVSEId                      = null,
                                        MeasurementKeySource?                               MeterSource                 = null,
                                        String?                                             MeterId                     = null,
                                        QIDigitalBundlePolicy?                              Policy                      = null,
                                        IEnumerable<String>?                                XMLDocuments                = null)
        {

            Bundle = null;

            var evalAt = At ?? Timestamp.Now;

            if (!VerifiedChargingStation.TryVerify(TrustAnchor, Proof, out var station, out ErrorResponse, ChargingStationId, EVSEId, evalAt))
                return false;

            return TryVerify(station, Documents, out Bundle, out ErrorResponse, evalAt, ChargingStationId, EVSEId, MeterSource, MeterId, Policy, XMLDocuments);

        }

        #endregion

        #region (static) TryVerify(TrustContext, Proof, Documents, out Bundle, out ErrorResponse, ...)

        /// <summary>
        /// Verify an RNO-attested ChargingStationProof against a locally evaluated TrustContext and then verify a bundle of
        /// QI-Digital metrological documents against it.
        /// </summary>
        public static Boolean TryVerify(RoamingNetworkTrustContext                          TrustContext,
                                        RoamingNetworkProof                                 Proof,
                                        IEnumerable<JObject>                                Documents,
                                        [NotNullWhen(true)]  out VerifiedQIDigitalBundle?   Bundle,
                                        [NotNullWhen(false)] out String?                    ErrorResponse,
                                        String?                                             ChargingStationId           = null,
                                        String?                                             EVSEId                      = null,
                                        MeasurementKeySource?                               MeterSource                 = null,
                                        String?                                             MeterId                     = null,
                                        QIDigitalBundlePolicy?                              Policy                      = null,
                                        IEnumerable<String>?                                XMLDocuments                = null)
        {

            Bundle = null;

            if (!VerifiedChargingStation.TryVerify(TrustContext, Proof, out var station, out ErrorResponse, ChargingStationId, EVSEId))
                return false;

            return TryVerify(station, Documents, out Bundle, out ErrorResponse, TrustContext.EvaluatedAt, ChargingStationId, EVSEId, MeterSource, MeterId, Policy, XMLDocuments);

        }

        #endregion


        #region (private static) TryVerifyCore(...)

        private static Boolean TryVerifyCore(RoamingNetwork?                                     Network,
                                             VerifiedChargingStation?                            Station,
                                             IEnumerable<JObject>?                               RawDocuments,
                                             IEnumerable<String>?                                RawXMLDocuments,
                                             [NotNullWhen(true)]  out VerifiedQIDigitalBundle?   Bundle,
                                             [NotNullWhen(false)] out String?                    ErrorResponse,
                                             DateTimeOffset                                      At,
                                             String?                                             ChargingStationOperatorId,
                                             String?                                             ChargingStationId,
                                             String?                                             EVSEId,
                                             MeasurementKeySource?                               MeterSource,
                                             String?                                             MeterId,
                                             QIDigitalBundlePolicy                               Policy)
        {

            Bundle = null;

            var inputList     = (RawDocuments    ?? []).ToArray();
            var xmlInputList  = (RawXMLDocuments ?? []).ToArray();

            if (inputList.Length == 0 && xmlInputList.Length == 0)
            {
                ErrorResponse = "A QI-Digital bundle requires at least one document!";
                return false;
            }

            var roamingNetworkId  = Network?.Id ?? Station!.RoamingNetworkId;
            var trustSource       = Network is not null ? QIDigitalTrustSource.RoamingNetwork : QIDigitalTrustSource.StationProof;
            DateTimeOffset? validUntil = Station is not null ? Station.Verification.ValidUntil : null;

            void CapValidity(DateTimeOffset? Candidate)
            {
                if (!Candidate.HasValue)
                    return;
                validUntil = !validUntil.HasValue || Candidate.Value < validUntil.Value
                                 ? Candidate.Value
                                 : validUntil;
            }

            var seenIds       = new HashSet<String>(StringComparer.OrdinalIgnoreCase);
            var certificates  = new List<DigitalCertificateOfConformity>();
            var declarations  = new List<DigitalDeclarationOfConformity>();
            var calibrations  = new List<DigitalCalibrationCertificate>();
            var ptbCalibrations = new List<PTBCalibrationCertificate>();
            var seenPTBIds    = new HashSet<String>(StringComparer.OrdinalIgnoreCase);
            var entries       = new List<VerifiedQIDigitalDocumentEntry>();

            foreach (var raw in inputList)
            {

                if (!TryParseDocument(raw, out var kind, out var dcoc, out var ddoc, out var dcc, out ErrorResponse))
                    return false;

                switch (kind)
                {

                    case QIDigitalDocumentKind.CertificateOfConformity:
                    {
                        var cert = dcoc!;
                        var uniqueKey = $"{kind}:{cert.Id}";
                        if (!seenIds.Add(uniqueKey))
                        {
                            ErrorResponse = $"Duplicate QI-Digital certificate of conformity '{cert.Id}' in bundle!";
                            return false;
                        }

                        if (!(Network is not null ? cert.TryVerify(Network, out ErrorResponse, At) : cert.TryVerify(Station!, out ErrorResponse, At)))
                            return false;

                        var signingKey = FindBodySigningKey(Network, Station, cert.ConformityAssessmentBodyId, cert.Signature!.KeyId);
                        if (Policy.IsRevoked is not null && (Policy.IsRevoked(cert.Signature.KeyId, cert.Signature.SignedAt) || Policy.IsRevoked(cert.Signature.KeyId, At)))
                        {
                            ErrorResponse = $"The signing key '{cert.Signature.KeyId}' of {cert.IssuerText} has been revoked!";
                            return false;
                        }

                        var docValidUntil = MinTimestamp(cert.ValidUntil, signingKey?.NotAfter);
                        CapValidity(docValidUntil);

                        certificates.Add(cert);
                        entries.Add(new VerifiedQIDigitalDocumentEntry(kind,
                                                                       cert.Id.ToString(),
                                                                       cert.Digest,
                                                                       cert.ConformityAssessmentBodyId.ToString(),
                                                                       cert.Signature.KeyId,
                                                                       cert.Signature.Algorithm,
                                                                       cert.Signature.SignedAt,
                                                                       docValidUntil,
                                                                       [ cert.Signature.KeyId ]));
                        break;
                    }

                    case QIDigitalDocumentKind.DeclarationOfConformity:
                    {
                        var decl = ddoc!;
                        var uniqueKey = $"{kind}:{decl.Id}";
                        if (!seenIds.Add(uniqueKey))
                        {
                            ErrorResponse = $"Duplicate QI-Digital declaration of conformity '{decl.Id}' in bundle!";
                            return false;
                        }

                        if (!(Network is not null ? decl.TryVerify(Network, out ErrorResponse, At) : decl.TryVerify(Station!, out ErrorResponse, At)))
                            return false;

                        var signingKey = FindManufacturerSigningKey(Network, Station, decl.Model.Type == QIDigitalModel.ChargingStationModelType, decl.Model.ManufacturerId, decl.Signature!.KeyId);
                        if (Policy.IsRevoked is not null && (Policy.IsRevoked(decl.Signature.KeyId, decl.Signature.SignedAt) || Policy.IsRevoked(decl.Signature.KeyId, At)))
                        {
                            ErrorResponse = $"The signing key '{decl.Signature.KeyId}' of {decl.IssuerText} has been revoked!";
                            return false;
                        }

                        CapValidity(signingKey?.NotAfter);

                        declarations.Add(decl);
                        entries.Add(new VerifiedQIDigitalDocumentEntry(kind,
                                                                       decl.Id.ToString(),
                                                                       decl.Digest,
                                                                       decl.Model.ManufacturerId,
                                                                       decl.Signature.KeyId,
                                                                       decl.Signature.Algorithm,
                                                                       decl.Signature.SignedAt,
                                                                       signingKey?.NotAfter,
                                                                       [ decl.Signature.KeyId ]));
                        break;
                    }

                    case QIDigitalDocumentKind.CalibrationCertificate:
                    {
                        var cal = dcc!;
                        var uniqueKey = $"{kind}:{cal.Id}";
                        if (!seenIds.Add(uniqueKey))
                        {
                            ErrorResponse = $"Duplicate QI-Digital calibration certificate '{cal.Id}' in bundle!";
                            return false;
                        }

                        if (!(Network is not null ? cal.TryVerify(Network,  out ErrorResponse, At, Policy.RequireAccreditedCalibration)
                                                  : cal.TryVerify(Station!, out ErrorResponse, At, Policy.RequireAccreditedCalibration)))
                            return false;

                        var signingKey = FindLaboratorySigningKey(Network, Station, cal.CalibrationLaboratoryId, cal.Signature!.KeyId);
                        if (Policy.IsRevoked is not null && (Policy.IsRevoked(cal.Signature.KeyId, cal.Signature.SignedAt) || Policy.IsRevoked(cal.Signature.KeyId, At)))
                        {
                            ErrorResponse = $"The signing key '{cal.Signature.KeyId}' of {cal.IssuerText} has been revoked!";
                            return false;
                        }

                        if (Policy.RequirePassingCalibration && !cal.Passes)
                        {
                            ErrorResponse = $"The digital calibration certificate '{cal.Id}' does not pass all stated measurement conformity checks!";
                            return false;
                        }

                        if (Policy.RequireNotDueForRecalibration && cal.IsDueAt(At))
                        {
                            ErrorResponse = $"The digital calibration certificate '{cal.Id}' is due for recalibration at {At.ToISO8601()}!";
                            return false;
                        }

                        var docValidUntil = MinTimestamp(Policy.RequireNotDueForRecalibration ? cal.RecalibrationDue : null, signingKey?.NotAfter);
                        CapValidity(docValidUntil);

                        calibrations.Add(cal);
                        entries.Add(new VerifiedQIDigitalDocumentEntry(kind,
                                                                       cal.Id.ToString(),
                                                                       cal.Digest,
                                                                       cal.CalibrationLaboratoryId.ToString(),
                                                                       cal.Signature.KeyId,
                                                                       cal.Signature.Algorithm,
                                                                       cal.Signature.SignedAt,
                                                                       docValidUntil,
                                                                       [ cal.Signature.KeyId ]));
                        break;
                    }

                }

            }

            // Then the XML calibration certificates of the PTB, in their order (concepts/QIDigital.md 3.4 and 5).
            foreach (var xml in xmlInputList)
            {

                if (!PTBCalibrationCertificate.TryParse(xml, out var ptb, out ErrorResponse))
                    return false;

                if (!seenPTBIds.Add(ptb.Id))
                {
                    ErrorResponse = $"Duplicate QI-Digital XML calibration certificate '{ptb.Id}' in bundle!";
                    return false;
                }

                ImmutableArray<POIPublicKey> signingKeys;

                if (!(Network is not null ? ptb.TryVerify(Network,  out signingKeys, out ErrorResponse, At, Policy.RequireAccreditedCalibration)
                                          : ptb.TryVerify(Station!, out signingKeys, out ErrorResponse, At, Policy.RequireAccreditedCalibration)))
                    return false;

                if (Policy.IsRevoked is not null &&
                    signingKeys.FirstOrDefault(key => Policy.IsRevoked(key.Id, ptb.IssueDateEnd) || Policy.IsRevoked(key.Id, At)) is POIPublicKey revokedKey)
                {
                    ErrorResponse = $"The signing key '{revokedKey.Id}' of {ptb.IssuerText} has been revoked!";
                    return false;
                }

                if (Policy.RequirePassingCalibration && !ptb.Passes)
                {
                    ErrorResponse = $"The XML calibration certificate '{ptb.Id}' does not pass all stated conformity checks!";
                    return false;
                }

                if (Policy.RequireNotDueForRecalibration && ptb.IsDueAt(At))
                {
                    ErrorResponse = $"The XML calibration certificate '{ptb.Id}' is due for recalibration at {At.ToISO8601()}!";
                    return false;
                }

                var docValidUntil = Policy.RequireNotDueForRecalibration ? ptb.RecalibrationDueAt : null;

                foreach (var key in signingKeys)
                    docValidUntil = MinTimestamp(docValidUntil, key.NotAfter);

                CapValidity(docValidUntil);

                ptbCalibrations.Add(ptb);
                entries.Add(new VerifiedQIDigitalDocumentEntry(QIDigitalDocumentKind.PTBCalibrationCertificate,
                                                               ptb.Id,
                                                               ptb.Digest,
                                                               ptb.CalibrationLaboratoryId.ToString(),
                                                               signingKeys[0].Id,
                                                               ptb.Signatures[0].SignatureMethod,
                                                               ptb.SignedAt,
                                                               docValidUntil,
                                                               [ .. signingKeys.Select(key => key.Id) ]));

            }

            // Every calibration certificate of either form, with the item it is for.
            var calibratedItems = calibrations.   Select(cal => (Item: cal.Item, Text: $"The digital calibration certificate '{cal.Id}'", Healthy: cal.Passes && !cal.IsDueAt(At))).
                                  Concat(ptbCalibrations.Select(ptb => (Item: ptb.Item, Text: $"The XML calibration certificate '{ptb.Id}'",    Healthy: ptb.Passes && !ptb.IsDueAt(At)))).
                                  ToArray();

            // Cross-check every declaration against its referenced certificates of conformity.
            foreach (var decl in declarations)
            {
                foreach (var nb in decl.NotifiedBodies)
                {
                    if (!nb.CertificateId.HasValue)
                        continue;

                    var matchedCert = certificates.FirstOrDefault(c => c.Id == nb.CertificateId.Value);
                    if (matchedCert is null)
                    {
                        if (Policy.RequireCompleteDeclarationCertificates)
                        {
                            ErrorResponse = $"The certificate of conformity '{nb.CertificateId.Value}' named by {decl.DocumentText} is missing from the bundle!";
                            return false;
                        }
                        continue;
                    }

                    if (!decl.TryVerify(matchedCert, out ErrorResponse))
                        return false;
                }
            }

            // Resolve optional target equipment item.
            if (!TryResolveTargetItem(Network,
                                      Station,
                                      ChargingStationOperatorId,
                                      ChargingStationId,
                                      EVSEId,
                                      MeterSource,
                                      MeterId,
                                      [ .. calibratedItems.Select(calibrated => calibrated.Item) ],
                                      out var targetItem,
                                      out ErrorResponse))
            {
                return false;
            }

            if (targetItem is not null)
            {

                foreach (var calibrated in calibratedItems)
                {
                    if (!SameQIDigitalItemIdentity(calibrated.Item, targetItem))
                    {
                        ErrorResponse = $"{calibrated.Text} is for the {calibrated.Item.Text}, not for the {targetItem.Text}!";
                        return false;
                    }
                }

                foreach (var cert in certificates)
                    if (!cert.TryCover(targetItem, out ErrorResponse))
                        return false;

                foreach (var decl in declarations)
                    if (!decl.Model.TryCover(targetItem, out ErrorResponse))
                        return false;

            }

            var hasModelDCoC         = certificates.Any(c => c.Model is not null);
            var hasStandaloneModel   = certificates.Any(c => c.Module is DCoCModule.F or DCoCModule.F1 or DCoCModule.G);
            var hasQualitySystemDCoC = certificates.Any(c => c.Manufacturer is not null);
            var hasDDoC              = declarations.Count > 0;
            var hasDCC               = calibratedItems.Length > 0;

            if (Policy.RequireTypeExamination && !hasModelDCoC)
            {
                ErrorResponse = "Policy requires a model type-examination or product-verification certificate of conformity (module B, F, F1 or G)!";
                return false;
            }

            if (Policy.RequireQualitySystemApproval && !hasQualitySystemDCoC)
            {
                ErrorResponse = "Policy requires a manufacturer quality-system certificate of conformity (module D, D1, E, E1, H or H1)!";
                return false;
            }

            if (Policy.RequireDeclarationOfConformity && !hasDDoC)
            {
                ErrorResponse = "Policy requires a digital EU declaration of conformity!";
                return false;
            }

            if (Policy.RequireCalibrationCertificate && !hasDCC)
            {
                ErrorResponse = "Policy requires a digital calibration certificate!";
                return false;
            }

            var fullConformity = hasDDoC && hasModelDCoC && (hasQualitySystemDCoC || hasStandaloneModel);
            var complianceLevel = targetItem is not null && hasDCC && fullConformity && calibratedItems.All(calibrated => calibrated.Healthy)
                                      ? QIDigitalComplianceLevel.FullMetrologicalChain
                                      : hasDDoC && (hasModelDCoC || hasQualitySystemDCoC)
                                            ? QIDigitalComplianceLevel.ConformityAssessed
                                            : hasDCC
                                                  ? QIDigitalComplianceLevel.Calibrated
                                                  : QIDigitalComplianceLevel.Partial;

            Bundle        = new VerifiedQIDigitalBundle(roamingNetworkId,
                                                        trustSource,
                                                        At,
                                                        validUntil,
                                                        targetItem,
                                                        complianceLevel,
                                                        certificates,
                                                        declarations,
                                                        calibrations,
                                                        ptbCalibrations,
                                                        entries);
            ErrorResponse = null;
            return true;

        }

        #endregion

        #region (private static) TryResolveTargetItem(...)

        private static Boolean TryResolveTargetItem(RoamingNetwork?                             Network,
                                                    VerifiedChargingStation?                    Station,
                                                    String?                                     ChargingStationOperatorId,
                                                    String?                                     ChargingStationId,
                                                    String?                                     EVSEId,
                                                    MeasurementKeySource?                       MeterSource,
                                                    String?                                     MeterId,
                                                    IReadOnlyList<QIDigitalItem>                CalibratedItems,
                                                    out QIDigitalItem?                          TargetItem,
                                                    [NotNullWhen(false)] out String?            ErrorResponse)
        {

            TargetItem = null;

            var hasSelector = ChargingStationId is not null ||
                              EVSEId            is not null ||
                              MeterSource       is not null ||
                              MeterId           is not null;

            if (!hasSelector)
            {

                if (CalibratedItems.Count == 0)
                {
                    ErrorResponse = null;
                    return true;
                }

                var first = CalibratedItems[0];
                for (var i = 1; i < CalibratedItems.Count; i++)
                {
                    if (!SameQIDigitalItemIdentity(first, CalibratedItems[i]))
                    {
                        ErrorResponse = "All calibration certificates in a bundle must refer to the same equipment item!";
                        return false;
                    }
                }

                // Resolve canonical runtime spelling of the calibrated item.
                TargetItem    = ResolveCanonicalItem(Network, Station, first) ?? first;
                ErrorResponse = null;
                return true;

            }

            var source = MeterSource
                         ?? (EVSEId is not null
                                 ? MeasurementKeySource.EVSEMeter
                                 : MeterId is not null
                                       ? MeasurementKeySource.StationMeter
                                       : MeasurementKeySource.ChargingStation);

            if (source == MeasurementKeySource.EVSEMeter && String.IsNullOrWhiteSpace(EVSEId))
            {
                ErrorResponse = "Selecting an EVSE meter requires an EVSEId!";
                return false;
            }

            if (source == MeasurementKeySource.ChargingStation && !String.IsNullOrWhiteSpace(MeterId))
            {
                ErrorResponse = "meterId cannot be combined with meterSource 'charging-station'!";
                return false;
            }

            if (Network is not null)
            {

                ChargingStation? effectiveStation = null;
                EVSE?            effectiveEVSE    = null;

                if (!String.IsNullOrWhiteSpace(EVSEId))
                {
                    if (!EVSE_Id.TryParse(EVSEId.Trim(), out var parsedEvseId))
                    {
                        ErrorResponse = $"Invalid EVSE identification '{EVSEId}'!";
                        return false;
                    }

                    var csoId = !String.IsNullOrWhiteSpace(ChargingStationOperatorId) && ChargingStationOperator_Id.TryParse(ChargingStationOperatorId.Trim(), out var explicitCso)
                                    ? explicitCso
                                    : parsedEvseId.OperatorId;

                    if (!Network.TryGetChargingStationOperatorById(csoId, out var cso) ||
                        !cso.TryGetEffectiveEVSE(parsedEvseId, out effectiveEVSE))
                    {
                        ErrorResponse = $"The EVSE '{EVSEId.Trim()}' is unknown in the roaming network '{Network.Id}'!";
                        return false;
                    }

                    effectiveStation = cso.EffectiveChargingPools.
                                           SelectMany(pool => pool.ChargingStations).
                                           First(cs => cs.EVSEs.Contains(parsedEvseId));

                    if (!String.IsNullOrWhiteSpace(ChargingStationId) &&
                        (!ChargingStation_Id.TryParse(ChargingStationId.Trim(), out var parsedCsId) || effectiveStation.Id != parsedCsId))
                    {
                        ErrorResponse = $"The EVSE '{EVSEId.Trim()}' belongs to charging station '{effectiveStation.Id}', not '{ChargingStationId.Trim()}'!";
                        return false;
                    }
                }
                else if (!String.IsNullOrWhiteSpace(ChargingStationId))
                {
                    if (!ChargingStation_Id.TryParse(ChargingStationId.Trim(), out var parsedCsId))
                    {
                        ErrorResponse = $"Invalid charging station identification '{ChargingStationId}'!";
                        return false;
                    }

                    var csoId = !String.IsNullOrWhiteSpace(ChargingStationOperatorId) && ChargingStationOperator_Id.TryParse(ChargingStationOperatorId.Trim(), out var explicitCso)
                                    ? explicitCso
                                    : parsedCsId.OperatorId;

                    if (!Network.TryGetChargingStationOperatorById(csoId, out var cso) ||
                        !cso.TryGetEffectiveChargingStation(parsedCsId, out effectiveStation))
                    {
                        ErrorResponse = $"The charging station '{ChargingStationId.Trim()}' is unknown in the roaming network '{Network.Id}'!";
                        return false;
                    }
                }
                else
                {
                    ErrorResponse = "Selecting a target equipment item requires an EVSEId or a ChargingStationId!";
                    return false;
                }

                switch (source)
                {

                    case MeasurementKeySource.EVSEMeter:
                    {
                        if (effectiveEVSE!.EnergyMeter is not EnergyMeter evseMeter)
                        {
                            ErrorResponse = $"The EVSE '{effectiveEVSE.Id}' has no embedded energy meter!";
                            return false;
                        }

                        if (!String.IsNullOrWhiteSpace(MeterId) &&
                            (!EnergyMeter_Id.TryParse(MeterId.Trim(), out var requestedMeterId) || evseMeter.Id != requestedMeterId))
                        {
                            ErrorResponse = $"The energy meter '{evseMeter.Id}' of the EVSE '{effectiveEVSE.Id}' does not match the requested meter '{MeterId.Trim()}'!";
                            return false;
                        }

                        TargetItem    = QIDigitalItem.Of(evseMeter);
                        ErrorResponse = null;
                        return true;
                    }

                    case MeasurementKeySource.StationMeter:
                    {
                        var stationMeters = effectiveStation!.EnergyMeters;
                        if (stationMeters.IsEmpty)
                        {
                            ErrorResponse = $"The charging station '{effectiveStation.Id}' has no station-level energy meters!";
                            return false;
                        }

                        EnergyMeter selectedMeter;
                        if (!String.IsNullOrWhiteSpace(MeterId))
                        {
                            if (!EnergyMeter_Id.TryParse(MeterId.Trim(), out var requestedMeterId) ||
                                stationMeters.FirstOrDefault(m => m.Id == requestedMeterId) is not EnergyMeter foundMeter)
                            {
                                ErrorResponse = $"The charging station '{effectiveStation.Id}' has no station-level energy meter '{MeterId.Trim()}'!";
                                return false;
                            }
                            selectedMeter = foundMeter;
                        }
                        else
                        {
                            if (stationMeters.Length > 1)
                            {
                                ErrorResponse = $"The charging station '{effectiveStation.Id}' has multiple station-level energy meters; specify meterId!";
                                return false;
                            }
                            selectedMeter = stationMeters[0];
                        }

                        TargetItem    = QIDigitalItem.Of(selectedMeter);
                        ErrorResponse = null;
                        return true;
                    }

                    default:
                        TargetItem    = QIDigitalItem.Of(effectiveStation!);
                        ErrorResponse = null;
                        return true;

                }

            }

            // VerifiedChargingStation branch
            var stationJSON  = Station!.ChargingStation;
            var actualCsText = VerifiedChargingStation.IdOf(stationJSON);

            if (!String.IsNullOrWhiteSpace(ChargingStationId) &&
                (!ChargingStation_Id.TryParse(ChargingStationId.Trim(), out var reqCsId) ||
                 !ChargingStation_Id.TryParse(actualCsText, out var actCsId) ||
                 reqCsId != actCsId))
            {
                ErrorResponse = $"The verified station proof is for '{actualCsText}', not '{ChargingStationId.Trim()}'!";
                return false;
            }

            JObject? matchedEvseJSON = null;
            if (!String.IsNullOrWhiteSpace(EVSEId))
            {
                if (!EVSE_Id.TryParse(EVSEId.Trim(), out var reqEvseId))
                {
                    ErrorResponse = $"Invalid EVSE identification '{EVSEId}'!";
                    return false;
                }

                matchedEvseJSON = Station.EVSEs.FirstOrDefault(evse => EVSE_Id.TryParse(VerifiedChargingStation.IdOf(evse), out var id) && id == reqEvseId);
                if (matchedEvseJSON is null)
                {
                    ErrorResponse = $"The EVSE '{EVSEId.Trim()}' is unknown at the charging station '{actualCsText}'!";
                    return false;
                }
            }

            switch (source)
            {

                case MeasurementKeySource.EVSEMeter:
                {
                    var evseIdText = VerifiedChargingStation.IdOf(matchedEvseJSON!);
                    if (matchedEvseJSON!["energyMeter"] is not JObject evseMeterJSON)
                    {
                        ErrorResponse = $"The EVSE '{evseIdText}' has no embedded energy meter!";
                        return false;
                    }

                    var actualMeterIdText = VerifiedChargingStation.IdOf(evseMeterJSON);
                    if (!String.IsNullOrWhiteSpace(MeterId) &&
                        !String.Equals(actualMeterIdText.Trim(), MeterId.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        ErrorResponse = $"The energy meter '{actualMeterIdText}' of the EVSE '{evseIdText}' does not match the requested meter '{MeterId.Trim()}'!";
                        return false;
                    }

                    TargetItem    = QIDigitalItem.OfEnergyMeterJSON(evseMeterJSON);
                    ErrorResponse = null;
                    return true;
                }

                case MeasurementKeySource.StationMeter:
                {
                    var stationMetersJSON = Station.Proof.GivenBelow(stationJSON, ChargingStation.PropertyKeys.EnergyMeters).ToArray();
                    if (stationMetersJSON.Length == 0)
                    {
                        ErrorResponse = $"The charging station '{actualCsText}' has no station-level energy meters!";
                        return false;
                    }

                    JObject selectedMeterJSON;
                    if (!String.IsNullOrWhiteSpace(MeterId))
                    {
                        var found = stationMetersJSON.FirstOrDefault(m => String.Equals(VerifiedChargingStation.IdOf(m).Trim(), MeterId.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (found is null)
                        {
                            ErrorResponse = $"The charging station '{actualCsText}' has no station-level energy meter '{MeterId.Trim()}'!";
                            return false;
                        }
                        selectedMeterJSON = found;
                    }
                    else
                    {
                        if (stationMetersJSON.Length > 1)
                        {
                            ErrorResponse = $"The charging station '{actualCsText}' has multiple station-level energy meters; specify meterId!";
                            return false;
                        }
                        selectedMeterJSON = stationMetersJSON[0];
                    }

                    TargetItem    = QIDigitalItem.OfEnergyMeterJSON(selectedMeterJSON);
                    ErrorResponse = null;
                    return true;
                }

                default:
                    TargetItem    = QIDigitalItem.OfChargingStationJSON(stationJSON);
                    ErrorResponse = null;
                    return true;

            }

        }

        #endregion

        #region (internal static) Proof Party Lookup Helpers

        internal readonly record struct ProofBodyInfo(String                        Id,
                                                      String?                       NotifiedBodyNumber,
                                                      IReadOnlySet<String>          NotifiedFor,
                                                      ImmutableArray<POIPublicKey>  SigningKeys);

        internal static Boolean TryGetBody(VerifiedChargingStation  Station,
                                           ConformityAssessmentBody_Id  BodyId,
                                           out ProofBodyInfo        Body,
                                           out String?              KeysError)
        {

            Body      = default;
            KeysError = null;

            if (Station.Proof.Given(RoamingNetwork.PropertyKeys.ConformityAssessmentBodies).
                        FirstOrDefault(item => ConformityAssessmentBody_Id.TryParse(VerifiedChargingStation.IdOf(item), out var id) && id == BodyId) is not JObject bodyJSON)
            {
                return false;
            }

            var idText = VerifiedChargingStation.IdOf(bodyJSON).Trim();

            if (!POIPartyKeys.TryParse(bodyJSON, out var signingKeys, out _, out var parseError))
            {
                KeysError = $"The keys of the conformity assessment body '{idText}' in the proof are invalid: {parseError}";
                return false;
            }

            var notifiedBodyNumber = bodyJSON["notifiedBodyNumber"]?.Type == JTokenType.String
                                         ? bodyJSON["notifiedBodyNumber"]!.Value<String>()
                                         : null;

            var notifiedFor = (bodyJSON["notifiedFor"] as JArray ?? []).
                                  Where (t => t.Type == JTokenType.String).
                                  Select(t => t.Value<String>()!).
                                  ToHashSet(StringComparer.Ordinal);

            Body = new ProofBodyInfo(idText, notifiedBodyNumber, notifiedFor, signingKeys);
            return true;

        }

        /// <summary>
        /// The calibration laboratory of the given identification as the given verified station proof gives it: completely,
        /// with its accreditations and keys, when it was asked for (calibrationLaboratoryIds); none otherwise.
        /// </summary>
        /// <param name="Station">A verified charging station proof.</param>
        /// <param name="LaboratoryId">The identification of a calibration laboratory.</param>
        /// <param name="Laboratory">The calibration laboratory.</param>
        /// <param name="ErrorResponse">Why the laboratory the proof gives cannot be read, null when it gives none.</param>
        internal static Boolean TryGetLaboratory(VerifiedChargingStation                          Station,
                                                 CalibrationLaboratory_Id                         LaboratoryId,
                                                 [NotNullWhen(true)] out CalibrationLaboratory?   Laboratory,
                                                 out String?                                      ErrorResponse)
        {

            Laboratory     = null;
            ErrorResponse  = null;

            if (Station.Proof.Given(RoamingNetwork.PropertyKeys.CalibrationLaboratories).
                        FirstOrDefault(item => CalibrationLaboratory_Id.TryParse(VerifiedChargingStation.IdOf(item), out var id) && id == LaboratoryId) is not JObject laboratoryJSON)
            {
                return false;
            }

            if (!CalibrationLaboratory.TryParse(laboratoryJSON, out Laboratory, out var parseError))
            {
                ErrorResponse = $"The calibration laboratory '{VerifiedChargingStation.IdOf(laboratoryJSON).Trim()}' in the proof is invalid: {parseError}";
                return false;
            }

            return true;

        }

        internal static Boolean TryGetManufacturerSigningKeys(VerifiedChargingStation                 Station,
                                                              Boolean                                 IsChargingStation,
                                                              String                                  ManufacturerId,
                                                              out ImmutableArray<POIPublicKey>        SigningKeys,
                                                              [NotNullWhen(false)] out String?        ErrorResponse)
        {

            SigningKeys = [];

            var arrayName = IsChargingStation
                                ? RoamingNetwork.PropertyKeys.ChargingStationManufacturers
                                : RoamingNetwork.PropertyKeys.EnergyMeterManufacturers;

            if (Station.Proof.Given(arrayName).FirstOrDefault(item => QIDigitalModel.SameId(VerifiedChargingStation.IdOf(item), ManufacturerId)) is not JObject manufacturerJSON)
            {
                ErrorResponse = $"The {(IsChargingStation ? "charging station" : "energy meter")} manufacturer '{ManufacturerId}' is none of the roaming network '{Station.RoamingNetworkId}'!";
                return false;
            }

            if (!POIPartyKeys.TryParse(manufacturerJSON, out SigningKeys, out _, out var parseError))
            {
                ErrorResponse = $"The keys of the manufacturer '{ManufacturerId}' in the proof are invalid: {parseError}";
                return false;
            }

            ErrorResponse = null;
            return true;

        }

        private static POIPublicKey? FindBodySigningKey(RoamingNetwork?              Network,
                                                        VerifiedChargingStation?     Station,
                                                        ConformityAssessmentBody_Id  BodyId,
                                                        String                       KeyId)
        {

            if (Network is not null && Network.TryGetConformityAssessmentBodyById(BodyId, out var body))
                return body.SigningKeys.FirstOrDefault(k => k.Id == KeyId);

            if (Station is not null && TryGetBody(Station, BodyId, out var proofBody, out _))
                return proofBody.SigningKeys.FirstOrDefault(k => k.Id == KeyId);

            return null;

        }

        private static POIPublicKey? FindLaboratorySigningKey(RoamingNetwork?            Network,
                                                              VerifiedChargingStation?   Station,
                                                              CalibrationLaboratory_Id   LaboratoryId,
                                                              String                     KeyId)
        {

            if (Network is not null && Network.TryGetCalibrationLaboratoryById(LaboratoryId, out var laboratory))
                return laboratory.SigningKeys.FirstOrDefault(k => k.Id == KeyId);

            if (Station is not null && TryGetLaboratory(Station, LaboratoryId, out var proofLaboratory, out _))
                return proofLaboratory.SigningKeys.FirstOrDefault(k => k.Id == KeyId);

            return null;

        }

        private static POIPublicKey? FindManufacturerSigningKey(RoamingNetwork?           Network,
                                                                VerifiedChargingStation?  Station,
                                                                Boolean                   IsChargingStation,
                                                                String                    ManufacturerId,
                                                                String                    KeyId)
        {

            if (Network is not null)
            {
                if (IsChargingStation &&
                    ChargingStationManufacturer_Id.TryParse(ManufacturerId, out var csMakerId) &&
                    Network.TryGetChargingStationManufacturerById(csMakerId, out var csMaker))
                {
                    return csMaker.SigningKeys.FirstOrDefault(k => k.Id == KeyId);
                }

                if (!IsChargingStation &&
                    EnergyMeterManufacturer_Id.TryParse(ManufacturerId, out var emMakerId) &&
                    Network.TryGetEnergyMeterManufacturerById(emMakerId, out var emMaker))
                {
                    return emMaker.SigningKeys.FirstOrDefault(k => k.Id == KeyId);
                }
            }

            if (Station is not null && TryGetManufacturerSigningKeys(Station, IsChargingStation, ManufacturerId, out var signingKeys, out _))
                return signingKeys.FirstOrDefault(k => k.Id == KeyId);

            return null;

        }

        private static DateTimeOffset? MinTimestamp(DateTimeOffset? Left,
                                                    DateTimeOffset? Right)

            => Left.HasValue && Right.HasValue
                   ? (Left.Value <= Right.Value ? Left.Value : Right.Value)
                   : Left ?? Right;

        private static Boolean SameQIDigitalItemIdentity(QIDigitalItem Left,
                                                         QIDigitalItem Right)
        {

            if (Left.Type != Right.Type)
                return false;

            if (Left.Type == QIDigitalItem.ChargingStationType)
                return ChargingStation_Id.TryParse(Left.Id,  out var leftCs)  &&
                       ChargingStation_Id.TryParse(Right.Id, out var rightCs) &&
                       leftCs == rightCs;

            return String.Equals(Left.Id.Trim(), Right.Id.Trim(), StringComparison.OrdinalIgnoreCase);

        }

        private static QIDigitalItem? ResolveCanonicalItem(RoamingNetwork?          Network,
                                                           VerifiedChargingStation? Station,
                                                           QIDigitalItem            Item)
        {

            if (Network is not null)
            {
                if (Item.Type == QIDigitalItem.ChargingStationType &&
                    ChargingStation_Id.TryParse(Item.Id, out var csId) &&
                    Network.TryGetChargingStationOperatorById(csId.OperatorId, out var cso) &&
                    cso.TryGetEffectiveChargingStation(csId, out var cs))
                {
                    return QIDigitalItem.Of(cs);
                }

                if (Item.Type == QIDigitalItem.EnergyMeterType &&
                    EnergyMeter_Id.TryParse(Item.Id, out var emId) &&
                    RoamingNetwork.AllEffectiveEnergyMeters(Network.ChargingStationOperators, Network.GridOperators).
                                   FirstOrDefault(m => m.Id == emId) is EnergyMeter em)
                {
                    return QIDigitalItem.Of(em);
                }
            }

            if (Station is not null)
            {
                if (Item.Type == QIDigitalItem.ChargingStationType)
                    return QIDigitalItem.OfChargingStationJSON(Station.ChargingStation);

                if (Station.EnergyMeters.FirstOrDefault(m => String.Equals(VerifiedChargingStation.IdOf(m).Trim(), Item.Id.Trim(), StringComparison.OrdinalIgnoreCase)) is JObject meterJSON)
                    return QIDigitalItem.OfEnergyMeterJSON(meterJSON);
            }

            return null;

        }

        #endregion

    }

}
